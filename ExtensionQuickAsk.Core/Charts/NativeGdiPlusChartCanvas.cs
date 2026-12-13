using System.Runtime.InteropServices;

namespace ExtensionQuickAsk.Core.Charts;

public sealed class NativeGdiPlusChartCanvas : IChartCanvas
{
    private const int PixelFormat32bppArgb = 0x0026200A;
    private const int SmoothingModeAntiAlias = 4;
    private const int PixelOffsetModeHighQuality = 2;
    private const int CompositingQualityHighQuality = 2;
    private const int TextRenderingHintAntiAlias = 4;
    private const int MatrixOrderPrepend = 0;
    private const int UnitPixel = 2;
    private const int FillModeWinding = 1;
    private const int CombineModeIntersect = 1;
    private const int WrapModeTileFlipXY = 3;
    private const int LineCapRound = 2;
    private const int LineJoinRound = 2;
    private const int StringFormatFlagsMeasureTrailingSpaces = 0x00000800;
    private const int StringFormatFlagsNoWrap = 0x00001000;
    private const int FontStyleRegular = 0;
    private const int FontStyleBold = 1;
    private const int FontStyleItalic = 2;

    private static readonly Guid PngEncoderClsid = new("557CF406-1A04-11D3-9A73-0000F81EF32E");
    private static readonly byte[] PngIendTrailer = [0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82];
    private static readonly Lazy<IntPtr> GdiPlusToken = new(InitializeGdiPlus, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly Stack<uint> _savedStates = new();
    private readonly Dictionary<string, IntPtr> _fontFamilies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Family, int SizeKey, bool Bold, bool Italic), IntPtr> _fonts = [];

    private IntPtr _bitmap;
    private IntPtr _graphics;
    private IntPtr _stringFormat;
    private bool _disposed;

    public NativeGdiPlusChartCanvas(float logicalWidth, float logicalHeight, float dpiScale = 2.0f)
    {
        LogicalWidth = Math.Max(64f, logicalWidth);
        LogicalHeight = Math.Max(48f, logicalHeight);
        DpiScale = Math.Clamp(dpiScale, 1.0f, 3.0f);

        _ = GdiPlusToken.Value;

        var pixelWidth = Math.Max(1, (int)Math.Ceiling(LogicalWidth * DpiScale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(LogicalHeight * DpiScale));

        CheckStatus(
            GdipCreateBitmapFromScan0(pixelWidth, pixelHeight, 0, PixelFormat32bppArgb, IntPtr.Zero, out _bitmap),
            "GdipCreateBitmapFromScan0");
        CheckStatus(
            GdipGetImageGraphicsContext(_bitmap, out _graphics),
            "GdipGetImageGraphicsContext");

        _ = GdipSetSmoothingMode(_graphics, SmoothingModeAntiAlias);
        _ = GdipSetPixelOffsetMode(_graphics, PixelOffsetModeHighQuality);
        _ = GdipSetCompositingQuality(_graphics, CompositingQualityHighQuality);
        _ = GdipSetTextRenderingHint(_graphics, TextRenderingHintAntiAlias);

        if (Math.Abs(DpiScale - 1.0f) > 0.001f)
        {
            _ = GdipScaleWorldTransform(_graphics, DpiScale, DpiScale, MatrixOrderPrepend);
        }

        if (GdipStringFormatGetGenericTypographic(out var genericTypo) == 0 && genericTypo != IntPtr.Zero)
        {
            if (GdipCloneStringFormat(genericTypo, out _stringFormat) == 0 && _stringFormat != IntPtr.Zero)
            {
                _ = GdipSetStringFormatFlags(_stringFormat, StringFormatFlagsMeasureTrailingSpaces | StringFormatFlagsNoWrap);
            }

            _ = GdipDeleteStringFormat(genericTypo);
        }

        if (_stringFormat == IntPtr.Zero)
        {
            _ = GdipCreateStringFormat(StringFormatFlagsMeasureTrailingSpaces | StringFormatFlagsNoWrap, 0, out _stringFormat);
        }

        Clear(ChartColor.Transparent);
    }

    public float LogicalWidth { get; }

    public float LogicalHeight { get; }

    public float DpiScale { get; }

    public void Clear(ChartColor color)
    {
        ThrowIfDisposed();
        _ = GdipGraphicsClear(_graphics, color.ToArgb());
    }

    public void Save()
    {
        ThrowIfDisposed();
        if (GdipSaveGraphics(_graphics, out var state) == 0)
        {
            _savedStates.Push(state);
        }
    }

    public void Restore()
    {
        ThrowIfDisposed();
        if (_savedStates.Count > 0)
        {
            var state = _savedStates.Pop();
            _ = GdipRestoreGraphics(_graphics, state);
        }
    }

    public void SetClipRoundedRect(ChartRect rect, ChartCornerRadius radius)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        var path = CreateRoundedRectPath(rect, radius);
        if (path == IntPtr.Zero)
        {
            return;
        }

        try
        {
            _ = GdipSetClipPath(_graphics, path, CombineModeIntersect);
        }
        finally
        {
            _ = GdipDeletePath(path);
        }
    }

    public void FillRoundedRect(ChartRect rect, ChartCornerRadius radius, ChartColor color)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f || color.A == 0)
        {
            return;
        }

        if (GdipCreateSolidFill(color.ToArgb(), out var brush) != 0 || brush == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (radius.IsZero)
            {
                _ = GdipFillRectangle(_graphics, brush, rect.X, rect.Y, rect.Width, rect.Height);
                return;
            }

            var path = CreateRoundedRectPath(rect, radius);
            if (path != IntPtr.Zero)
            {
                try
                {
                    _ = GdipFillPath(_graphics, brush, path);
                }
                finally
                {
                    _ = GdipDeletePath(path);
                }
            }
        }
        finally
        {
            _ = GdipDeleteBrush(brush);
        }
    }

    public void FillRoundedRectGradient(ChartRect rect, ChartCornerRadius radius, ChartLinearGradient gradient)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        var brush = CreateLinearGradientBrush(gradient);
        if (brush == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (radius.IsZero)
            {
                _ = GdipFillRectangle(_graphics, brush, rect.X, rect.Y, rect.Width, rect.Height);
                return;
            }

            var path = CreateRoundedRectPath(rect, radius);
            if (path != IntPtr.Zero)
            {
                try
                {
                    _ = GdipFillPath(_graphics, brush, path);
                }
                finally
                {
                    _ = GdipDeletePath(path);
                }
            }
        }
        finally
        {
            _ = GdipDeleteBrush(brush);
        }
    }

    public void StrokeRoundedRect(ChartRect rect, ChartCornerRadius radius, ChartStrokeStyle stroke)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(stroke);
        if (rect.Width <= 0f || rect.Height <= 0f || stroke.Color.A == 0 || stroke.Width <= 0f)
        {
            return;
        }

        var pen = CreatePen(stroke);
        if (pen == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (radius.IsZero)
            {
                _ = GdipDrawRectangle(_graphics, pen, rect.X, rect.Y, rect.Width, rect.Height);
                return;
            }

            var path = CreateRoundedRectPath(rect, radius);
            if (path != IntPtr.Zero)
            {
                try
                {
                    _ = GdipDrawPath(_graphics, pen, path);
                }
                finally
                {
                    _ = GdipDeletePath(path);
                }
            }
        }
        finally
        {
            _ = GdipDeletePen(pen);
        }
    }

    public void DrawLine(ChartPoint start, ChartPoint target, ChartStrokeStyle stroke)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(stroke);
        if (stroke.Color.A == 0 || stroke.Width <= 0f)
        {
            return;
        }

        var pen = CreatePen(stroke);
        if (pen == IntPtr.Zero)
        {
            return;
        }

        try
        {
            _ = GdipDrawLine(_graphics, pen, start.X, start.Y, target.X, target.Y);
        }
        finally
        {
            _ = GdipDeletePen(pen);
        }
    }

    public void DrawPolyline(IReadOnlyList<ChartPoint> points, ChartStrokeStyle stroke, bool smooth = false)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(stroke);
        if (points.Count < 2 || stroke.Color.A == 0 || stroke.Width <= 0f)
        {
            return;
        }

        var pen = CreatePen(stroke);
        if (pen == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (!smooth || points.Count < 3)
            {
                var nativePts = ToNativePoints(points);
                _ = GdipDrawLines(_graphics, pen, nativePts, nativePts.Length);
                return;
            }

            var path = CreateSmoothCurvePath(points, closeToBaseline: false, baselineY: 0f);
            if (path != IntPtr.Zero)
            {
                try
                {
                    _ = GdipDrawPath(_graphics, pen, path);
                }
                finally
                {
                    _ = GdipDeletePath(path);
                }
            }
        }
        finally
        {
            _ = GdipDeletePen(pen);
        }
    }

    public void FillAreaGradient(
        IReadOnlyList<ChartPoint> points,
        float baselineY,
        ChartLinearGradient gradient,
        bool smooth = false)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 2)
        {
            return;
        }

        var brush = CreateLinearGradientBrush(gradient);
        if (brush == IntPtr.Zero)
        {
            return;
        }

        try
        {
            IntPtr path;
            if (smooth && points.Count >= 3)
            {
                path = CreateSmoothCurvePath(points, closeToBaseline: true, baselineY);
            }
            else
            {
                if (GdipCreatePath(FillModeWinding, out path) == 0 && path != IntPtr.Zero)
                {
                    var poly = new NativePointF[points.Count + 2];
                    for (var i = 0; i < points.Count; i++)
                    {
                        poly[i] = new NativePointF(points[i].X, points[i].Y);
                    }

                    poly[points.Count] = new NativePointF(points[^1].X, baselineY);
                    poly[points.Count + 1] = new NativePointF(points[0].X, baselineY);
                    _ = GdipAddPathPolygon(path, poly, poly.Length);
                    _ = GdipClosePathFigure(path);
                }
            }

            if (path != IntPtr.Zero)
            {
                try
                {
                    _ = GdipFillPath(_graphics, brush, path);
                }
                finally
                {
                    _ = GdipDeletePath(path);
                }
            }
        }
        finally
        {
            _ = GdipDeleteBrush(brush);
        }
    }

    public void DrawCircle(ChartPoint center, float radius, ChartColor? fill, ChartStrokeStyle? stroke = null)
    {
        ThrowIfDisposed();
        if (radius <= 0f)
        {
            return;
        }

        var x = center.X - radius;
        var y = center.Y - radius;
        var diameter = radius * 2f;

        if (fill.HasValue && fill.Value.A > 0 && GdipCreateSolidFill(fill.Value.ToArgb(), out var brush) == 0 && brush != IntPtr.Zero)
        {
            try
            {
                _ = GdipFillEllipse(_graphics, brush, x, y, diameter, diameter);
            }
            finally
            {
                _ = GdipDeleteBrush(brush);
            }
        }

        if (stroke is not null && stroke.Color.A > 0 && stroke.Width > 0f)
        {
            var pen = CreatePen(stroke);
            if (pen != IntPtr.Zero)
            {
                try
                {
                    _ = GdipDrawEllipse(_graphics, pen, x, y, diameter, diameter);
                }
                finally
                {
                    _ = GdipDeletePen(pen);
                }
            }
        }
    }

    public void DrawArc(ChartPoint center, float radius, float startAngleDeg, float sweepAngleDeg, ChartStrokeStyle stroke)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(stroke);
        if (radius <= 0f || Math.Abs(sweepAngleDeg) < 0.01f || stroke.Color.A == 0 || stroke.Width <= 0f)
        {
            return;
        }

        var pen = CreatePen(stroke);
        if (pen == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var diameter = radius * 2f;
            _ = GdipDrawArc(_graphics, pen, center.X - radius, center.Y - radius, diameter, diameter, startAngleDeg, sweepAngleDeg);
        }
        finally
        {
            _ = GdipDeletePen(pen);
        }
    }

    public void DrawCheckmark(ChartRect box, ChartColor color, float strokeWidth = 1.8f)
    {
        ThrowIfDisposed();
        if (box.Width <= 0f || box.Height <= 0f || color.A == 0)
        {
            return;
        }

        var pts = new[]
        {
            new ChartPoint(box.X + (box.Width * 0.23f), box.Y + (box.Height * 0.52f)),
            new ChartPoint(box.X + (box.Width * 0.42f), box.Y + (box.Height * 0.71f)),
            new ChartPoint(box.X + (box.Width * 0.77f), box.Y + (box.Height * 0.30f)),
        };
        DrawPolyline(pts, new ChartStrokeStyle(color, strokeWidth, RoundCaps: true), smooth: false);
    }

    public ChartSize MeasureText(string text, ChartFont font)
    {
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(text))
        {
            return new ChartSize(0f, font.Size * 1.25f);
        }

        var fontPtr = GetOrCreateFont(font);
        if (fontPtr == IntPtr.Zero)
        {
            return new ChartSize(text.Length * font.Size * 0.6f, font.Size * 1.25f);
        }

        var layout = new NativeRectF(0f, 0f, 10000f, 1000f);
        if (GdipMeasureString(_graphics, text, text.Length, fontPtr, ref layout, _stringFormat, out var bounds, out _, out _) == 0)
        {
            return new ChartSize(bounds.Width, bounds.Height);
        }

        return new ChartSize(text.Length * font.Size * 0.6f, font.Size * 1.25f);
    }

    public void DrawText(
        string text,
        float x,
        float y,
        ChartFont font,
        ChartColor color,
        ChartTextAlign horizontalAlign = ChartTextAlign.Left,
        ChartVerticalAlign verticalAlign = ChartVerticalAlign.Top)
    {
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(text) || color.A == 0)
        {
            return;
        }

        var fontPtr = GetOrCreateFont(font);
        if (fontPtr == IntPtr.Zero)
        {
            return;
        }

        var size = MeasureText(text, font);
        var drawX = horizontalAlign switch
        {
            ChartTextAlign.Center => x - (size.Width / 2f),
            ChartTextAlign.Right => x - size.Width,
            _ => x,
        };
        var drawY = verticalAlign switch
        {
            ChartVerticalAlign.Middle => y - (size.Height / 2f),
            ChartVerticalAlign.Bottom => y - size.Height,
            _ => y,
        };

        if (GdipCreateSolidFill(color.ToArgb(), out var brush) != 0 || brush == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var layout = new NativeRectF(drawX, drawY, size.Width + 8f, size.Height + 6f);
            _ = GdipDrawString(_graphics, text, text.Length, fontPtr, ref layout, _stringFormat, brush);
        }
        finally
        {
            _ = GdipDeleteBrush(brush);
        }
    }

    public byte[] EncodePng()
    {
        ThrowIfDisposed();
        var hr = CreateStreamOnHGlobal(IntPtr.Zero, fDeleteOnRelease: true, out var streamPtr);
        if (hr != 0 || streamPtr == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateStreamOnHGlobal failed with HRESULT 0x{hr:X8}.");
        }

        try
        {
            var clsid = PngEncoderClsid;
            CheckStatus(GdipSaveImageToStream(_bitmap, streamPtr, ref clsid, IntPtr.Zero), "GdipSaveImageToStream");

            var ghHr = GetHGlobalFromStream(streamPtr, out var hGlobal);
            if (ghHr != 0 || hGlobal == IntPtr.Zero)
            {
                throw new InvalidOperationException($"GetHGlobalFromStream failed with HRESULT 0x{ghHr:X8}.");
            }

            var rawLen = (int)GlobalSize(hGlobal);
            if (rawLen <= 0)
            {
                return [];
            }

            var memPtr = GlobalLock(hGlobal);
            if (memPtr == IntPtr.Zero)
            {
                throw new InvalidOperationException("GlobalLock returned null pointer.");
            }

            try
            {
                var buffer = new byte[rawLen];
                Marshal.Copy(memPtr, buffer, 0, rawLen);
                return TrimPngToIend(buffer);
            }
            finally
            {
                _ = GlobalUnlock(hGlobal);
            }
        }
        finally
        {
            _ = Marshal.Release(streamPtr);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var font in _fonts.Values)
        {
            if (font != IntPtr.Zero)
            {
                _ = GdipDeleteFont(font);
            }
        }

        _fonts.Clear();

        foreach (var fam in _fontFamilies.Values)
        {
            if (fam != IntPtr.Zero)
            {
                _ = GdipDeleteFontFamily(fam);
            }
        }

        _fontFamilies.Clear();

        if (_stringFormat != IntPtr.Zero)
        {
            _ = GdipDeleteStringFormat(_stringFormat);
            _stringFormat = IntPtr.Zero;
        }

        if (_graphics != IntPtr.Zero)
        {
            _ = GdipDeleteGraphics(_graphics);
            _graphics = IntPtr.Zero;
        }

        if (_bitmap != IntPtr.Zero)
        {
            _ = GdipDisposeImage(_bitmap);
            _bitmap = IntPtr.Zero;
        }
    }

    private IntPtr GetOrCreateFont(ChartFont font)
    {
        var familyName = string.IsNullOrWhiteSpace(font.Family) ? ChartFont.DefaultUiFamily : font.Family;
        var sizeKey = (int)Math.Round(font.Size * 10f);
        var key = (familyName, sizeKey, font.Bold, font.Italic);
        if (_fonts.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var familyPtr = GetOrCreateFontFamily(familyName);
        if (familyPtr == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var style = FontStyleRegular;
        if (font.Bold)
        {
            style |= FontStyleBold;
        }

        if (font.Italic)
        {
            style |= FontStyleItalic;
        }

        if (GdipCreateFont(familyPtr, Math.Max(6f, font.Size), style, UnitPixel, out var created) != 0)
        {
            if (GdipCreateFont(familyPtr, Math.Max(6f, font.Size), FontStyleRegular, UnitPixel, out created) != 0)
            {
                return IntPtr.Zero;
            }
        }

        _fonts[key] = created;
        return created;
    }

    private IntPtr GetOrCreateFontFamily(string familyName)
    {
        if (_fontFamilies.TryGetValue(familyName, out var cached))
        {
            return cached;
        }

        if (GdipCreateFontFamilyFromName(familyName, IntPtr.Zero, out var family) != 0 || family == IntPtr.Zero)
        {
            if (GdipCreateFontFamilyFromName("Segoe UI", IntPtr.Zero, out family) != 0 || family == IntPtr.Zero)
            {
                _ = GdipGetGenericFontFamilySansSerif(out family);
            }
        }

        _fontFamilies[familyName] = family;
        return family;
    }

    private static IntPtr CreatePen(ChartStrokeStyle stroke)
    {
        if (GdipCreatePen1(stroke.Color.ToArgb(), stroke.Width, UnitPixel, out var pen) != 0 || pen == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        if (stroke.RoundCaps)
        {
            _ = GdipSetPenLineCap197819(pen, LineCapRound, LineCapRound, LineCapRound);
            _ = GdipSetPenLineJoin(pen, LineJoinRound);
        }

        if (stroke.DashPattern is { Length: > 0 } dashes)
        {
            _ = GdipSetPenDashArray(pen, dashes, dashes.Length);
        }

        return pen;
    }

    private static IntPtr CreateLinearGradientBrush(ChartLinearGradient gradient)
    {
        var p1 = new NativePointF(gradient.Start.X, gradient.Start.Y);
        var p2 = new NativePointF(gradient.End.X, gradient.End.Y);
        if (Math.Abs(p1.X - p2.X) < 0.01f && Math.Abs(p1.Y - p2.Y) < 0.01f)
        {
            p2 = new NativePointF(p1.X, p1.Y + 1f);
        }

        return GdipCreateLineBrush(
            ref p1,
            ref p2,
            gradient.StartColor.ToArgb(),
            gradient.EndColor.ToArgb(),
            WrapModeTileFlipXY,
            out var brush) == 0
            ? brush
            : IntPtr.Zero;
    }

    private static IntPtr CreateRoundedRectPath(ChartRect rect, ChartCornerRadius radius)
    {
        if (GdipCreatePath(FillModeWinding, out var path) != 0 || path == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var maxR = Math.Min(rect.Width / 2f, rect.Height / 2f);
        var tl = Math.Clamp(radius.TopLeft, 0f, maxR);
        var tr = Math.Clamp(radius.TopRight, 0f, maxR);
        var br = Math.Clamp(radius.BottomRight, 0f, maxR);
        var bl = Math.Clamp(radius.BottomLeft, 0f, maxR);

        // Top-left corner
        if (tl > 0.05f)
        {
            _ = GdipAddPathArc(path, rect.Left, rect.Top, tl * 2f, tl * 2f, 180f, 90f);
        }
        else
        {
            _ = GdipAddPathLine(path, rect.Left, rect.Top, rect.Left, rect.Top);
        }

        // Top edge & top-right corner
        if (tr > 0.05f)
        {
            _ = GdipAddPathArc(path, rect.Right - (tr * 2f), rect.Top, tr * 2f, tr * 2f, 270f, 90f);
        }
        else
        {
            _ = GdipAddPathLine(path, rect.Left + tl, rect.Top, rect.Right, rect.Top);
        }

        // Right edge & bottom-right corner
        if (br > 0.05f)
        {
            _ = GdipAddPathArc(path, rect.Right - (br * 2f), rect.Bottom - (br * 2f), br * 2f, br * 2f, 0f, 90f);
        }
        else
        {
            _ = GdipAddPathLine(path, rect.Right, rect.Top + tr, rect.Right, rect.Bottom);
        }

        // Bottom edge & bottom-left corner
        if (bl > 0.05f)
        {
            _ = GdipAddPathArc(path, rect.Left, rect.Bottom - (bl * 2f), bl * 2f, bl * 2f, 90f, 90f);
        }
        else
        {
            _ = GdipAddPathLine(path, rect.Right - br, rect.Bottom, rect.Left, rect.Bottom);
        }

        _ = GdipClosePathFigure(path);
        return path;
    }

    /// <summary>
    /// Builds a Fritsch-Carlson monotone cubic Hermite spline (matching ECharts `smooth: true`
    /// without overshooting flat plateaus or dipping below baseline).
    /// </summary>
    private static IntPtr CreateSmoothCurvePath(IReadOnlyList<ChartPoint> points, bool closeToBaseline, float baselineY)
    {
        if (GdipCreatePath(FillModeWinding, out var path) != 0 || path == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var n = points.Count;
        var dx = new float[n - 1];
        var dy = new float[n - 1];
        var slopes = new float[n - 1];

        for (var i = 0; i < n - 1; i++)
        {
            dx[i] = Math.Max(0.001f, points[i + 1].X - points[i].X);
            dy[i] = points[i + 1].Y - points[i].Y;
            slopes[i] = dy[i] / dx[i];
        }

        var tangents = new float[n];
        tangents[0] = slopes[0];
        tangents[n - 1] = slopes[n - 2];

        for (var i = 1; i < n - 1; i++)
        {
            if (slopes[i - 1] * slopes[i] <= 0f)
            {
                tangents[i] = 0f;
            }
            else
            {
                var w1 = (2f * dx[i]) + dx[i - 1];
                var w2 = dx[i] + (2f * dx[i - 1]);
                tangents[i] = (w1 + w2) / ((w1 / slopes[i - 1]) + (w2 / slopes[i]));
            }
        }

        var beziers = new NativePointF[((n - 1) * 3) + 1];
        beziers[0] = new NativePointF(points[0].X, points[0].Y);
        for (var i = 0; i < n - 1; i++)
        {
            var step = dx[i] / 3f;
            var c1x = points[i].X + step;
            var c1y = points[i].Y + (tangents[i] * step);
            var c2x = points[i + 1].X - step;
            var c2y = points[i + 1].Y - (tangents[i + 1] * step);

            if (closeToBaseline)
            {
                c1y = Math.Min(c1y, baselineY);
                c2y = Math.Min(c2y, baselineY);
            }

            beziers[(i * 3) + 1] = new NativePointF(c1x, c1y);
            beziers[(i * 3) + 2] = new NativePointF(c2x, c2y);
            beziers[(i * 3) + 3] = new NativePointF(points[i + 1].X, points[i + 1].Y);
        }

        _ = GdipAddPathBeziers(path, beziers, beziers.Length);

        if (closeToBaseline)
        {
            _ = GdipAddPathLine(path, points[^1].X, points[^1].Y, points[^1].X, baselineY);
            _ = GdipAddPathLine(path, points[^1].X, baselineY, points[0].X, baselineY);
            _ = GdipClosePathFigure(path);
        }

        return path;
    }

    private static NativePointF[] ToNativePoints(IReadOnlyList<ChartPoint> points)
    {
        var arr = new NativePointF[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            arr[i] = new NativePointF(points[i].X, points[i].Y);
        }

        return arr;
    }

    private static byte[] TrimPngToIend(byte[] buffer)
    {
        var idx = buffer.AsSpan().LastIndexOf(PngIendTrailer);
        if (idx >= 0)
        {
            var exactLen = idx + PngIendTrailer.Length;
            if (exactLen > 0 && exactLen < buffer.Length)
            {
                var trimmed = new byte[exactLen];
                Buffer.BlockCopy(buffer, 0, trimmed, 0, exactLen);
                return trimmed;
            }
        }

        return buffer;
    }

    private static IntPtr InitializeGdiPlus()
    {
        var input = new GdiplusStartupInput { GdiplusVersion = 1 };
        CheckStatus(GdiplusStartup(out var token, ref input, IntPtr.Zero), "GdiplusStartup");
        return token;
    }

    private static void CheckStatus(int status, string operation)
    {
        if (status != 0)
        {
            throw new InvalidOperationException($"{operation} failed with GDI+ status code {status}.");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public IntPtr DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePointF(float x, float y)
    {
        public float X = x;
        public float Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectF(float x, float y, float width, float height)
    {
        public float X = x;
        public float Y = y;
        public float Width = width;
        public float Height = height;
    }

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput input, IntPtr output);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, IntPtr scan0, out IntPtr bitmap);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDisposeImage(IntPtr image);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipGetImageGraphicsContext(IntPtr image, out IntPtr graphics);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeleteGraphics(IntPtr graphics);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipGraphicsClear(IntPtr graphics, uint color);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetSmoothingMode(IntPtr graphics, int smoothingMode);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetPixelOffsetMode(IntPtr graphics, int pixelOffsetMode);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetCompositingQuality(IntPtr graphics, int compositingQuality);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetTextRenderingHint(IntPtr graphics, int hint);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipScaleWorldTransform(IntPtr graphics, float sx, float sy, int order);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSaveGraphics(IntPtr graphics, out uint state);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipRestoreGraphics(IntPtr graphics, uint state);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetClipPath(IntPtr graphics, IntPtr path, int combineMode);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreateSolidFill(uint color, out IntPtr brush);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreateLineBrush(
        ref NativePointF point1,
        ref NativePointF point2,
        uint color1,
        uint color2,
        int wrapMode,
        out IntPtr lineGradient);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeleteBrush(IntPtr brush);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreatePen1(uint color, float width, int unit, out IntPtr pen);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetPenDashArray(IntPtr pen, float[] dash, int count);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetPenLineCap197819(IntPtr pen, int startCap, int endCap, int dashCap);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetPenLineJoin(IntPtr pen, int lineJoin);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeletePen(IntPtr pen);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreatePath(int fillMode, out IntPtr path);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeletePath(IntPtr path);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipAddPathArc(IntPtr path, float x, float y, float width, float height, float startAngle, float sweepAngle);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipAddPathLine(IntPtr path, float x1, float y1, float x2, float y2);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipAddPathBeziers(IntPtr path, NativePointF[] points, int count);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipAddPathPolygon(IntPtr path, NativePointF[] points, int count);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipClosePathFigure(IntPtr path);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipFillRectangle(IntPtr graphics, IntPtr brush, float x, float y, float width, float height);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawRectangle(IntPtr graphics, IntPtr pen, float x, float y, float width, float height);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipFillPath(IntPtr graphics, IntPtr brush, IntPtr path);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawPath(IntPtr graphics, IntPtr pen, IntPtr path);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawLine(IntPtr graphics, IntPtr pen, float x1, float y1, float x2, float y2);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawLines(IntPtr graphics, IntPtr pen, NativePointF[] points, int count);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipFillEllipse(IntPtr graphics, IntPtr brush, float x, float y, float width, float height);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawEllipse(IntPtr graphics, IntPtr pen, float x, float y, float width, float height);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawArc(IntPtr graphics, IntPtr pen, float x, float y, float width, float height, float startAngle, float sweepAngle);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreateFontFamilyFromName(string name, IntPtr fontCollection, out IntPtr fontFamily);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipGetGenericFontFamilySansSerif(out IntPtr nativeFamily);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeleteFontFamily(IntPtr fontFamily);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreateFont(IntPtr fontFamily, float emSize, int style, int unit, out IntPtr font);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeleteFont(IntPtr font);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipStringFormatGetGenericTypographic(out IntPtr format);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCloneStringFormat(IntPtr format, out IntPtr newFormat);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipCreateStringFormat(int formatAttributes, int language, out IntPtr format);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSetStringFormatFlags(IntPtr format, int flags);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDeleteStringFormat(IntPtr format);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipMeasureString(
        IntPtr graphics,
        string str,
        int length,
        IntPtr font,
        ref NativeRectF layoutRect,
        IntPtr stringFormat,
        out NativeRectF boundingBox,
        out int codepointsFitted,
        out int linesFilled);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipDrawString(
        IntPtr graphics,
        string str,
        int length,
        IntPtr font,
        ref NativeRectF layoutRect,
        IntPtr stringFormat,
        IntPtr brush);

    [DllImport("gdiplus.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GdipSaveImageToStream(IntPtr image, IntPtr stream, ref Guid clsidEncoder, IntPtr encoderParams);

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateStreamOnHGlobal(IntPtr hGlobal, [MarshalAs(UnmanagedType.Bool)] bool fDeleteOnRelease, out IntPtr ppstm);

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetHGlobalFromStream(IntPtr pstm, out IntPtr phglobal);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern UIntPtr GlobalSize(IntPtr hMem);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr hMem);
}
