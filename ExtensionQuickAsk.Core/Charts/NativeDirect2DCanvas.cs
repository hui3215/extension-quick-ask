using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.Graphics.Imaging;
using Windows.Win32.System.Com;

namespace ExtensionQuickAsk.Core.Charts;

/// <summary>
/// Drawing Foundation v2 off-screen canvas powered by Direct2D + DirectWrite + WIC via AOT-safe
/// CsWin32 COM pointers (Spec §4, §11.3 #15–#19).
/// Supports 16 MP memory cap, grayscale AA + color Emoji on transparent targets, DirectWrite CJK
/// font fallback, TextLayout reuse, vector paths, transforms, and Segoe Fluent Icons glyphs.
/// </summary>
public sealed unsafe class NativeDirect2DCanvas : IDiagramCanvas
{
    /// <summary>Hard pixel cap (16 MP ≈ 64 MB RGBA) to bound memory on oversized diagrams (Spec §11.3 #15).</summary>
    public const long MaxPixelCount = 16_000_000;

    private const int MaxCachedTextLayouts = 128;

    private static readonly object SharedFactoryLock = new();
    private static ID2D1Factory* s_d2dFactory;
    private static IDWriteFactory* s_dwriteFactory;
    private static string? s_resolvedUiFontFamily;
    private static string? s_resolvedIconFontFamily;

    private readonly string? _fontFamilyOverride;
    private readonly Stack<SavedCanvasState> _savedStates = new();
    private readonly List<IntPtr> _activeLayers = [];
    private readonly Dictionary<uint, IntPtr> _solidBrushes = [];
    private readonly Dictionary<(string Family, int SizeKey, bool Bold, bool Italic), IntPtr> _textFormats = [];
    private readonly Dictionary<TextLayoutCacheKey, IntPtr> _textLayouts = [];

    private IWICImagingFactory* _wicFactory;
    private IWICBitmap* _wicBitmap;
    private ID2D1RenderTarget* _renderTarget;
    private D2D_MATRIX_3X2_F _currentTransform = IdentityMatrix();
    private bool _drawingActive;
    private bool _disposed;

    public NativeDirect2DCanvas(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 2.0f,
        string? fontFamilyOverride = null)
    {
        LogicalWidth = Math.Max(16f, logicalWidth);
        LogicalHeight = Math.Max(16f, logicalHeight);
        _fontFamilyOverride = string.IsNullOrWhiteSpace(fontFamilyOverride) ? null : fontFamilyOverride.Trim();

        var requestedDpi = Math.Clamp(dpiScale, 1.0f, 3.0f);
        var requestedPixels = (double)LogicalWidth * LogicalHeight * requestedDpi * requestedDpi;
        if (requestedPixels > MaxPixelCount)
        {
            var clampedDpi = MathF.Sqrt((float)(MaxPixelCount / ((double)LogicalWidth * LogicalHeight)));
            DpiScale = Math.Clamp(clampedDpi, 0.5f, requestedDpi);
        }
        else
        {
            DpiScale = requestedDpi;
        }

        PixelWidth = Math.Max(1, (int)Math.Ceiling(LogicalWidth * DpiScale));
        PixelHeight = Math.Max(1, (int)Math.Ceiling(LogicalHeight * DpiScale));

        EnsureSharedFactories();

        // Initialize COM on current thread (tolerate RPC_E_CHANGED_MODE if already STA)
        var hrCom = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
        if (hrCom.Failed && hrCom.Value != unchecked((int)0x80010106))
        {
            Marshal.ThrowExceptionForHR(hrCom.Value);
        }

        IWICImagingFactory* wicFactory = null;
        var hrWic = PInvoke.CoCreateInstance(
            in PInvoke.CLSID_WICImagingFactory,
            null,
            CLSCTX.CLSCTX_INPROC_SERVER,
            out wicFactory);
        if (hrWic.Failed || wicFactory is null)
        {
            Marshal.ThrowExceptionForHR(hrWic.Value);
        }

        _wicFactory = wicFactory;

        try
        {
            IWICBitmap* bitmap = null;
            var pixelFormatGuid = PInvoke.GUID_WICPixelFormat32bppPBGRA;
            _wicFactory->CreateBitmap(
                (uint)PixelWidth,
                (uint)PixelHeight,
                &pixelFormatGuid,
                WICBitmapCreateCacheOption.WICBitmapCacheOnLoad,
                &bitmap);
            _wicBitmap = bitmap;

            var rtProps = new D2D1_RENDER_TARGET_PROPERTIES
            {
                type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
                pixelFormat = new D2D1_PIXEL_FORMAT
                {
                    format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                    alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED,
                },
                dpiX = 96f * DpiScale,
                dpiY = 96f * DpiScale,
                usage = D2D1_RENDER_TARGET_USAGE.D2D1_RENDER_TARGET_USAGE_NONE,
                minLevel = D2D1_FEATURE_LEVEL.D2D1_FEATURE_LEVEL_DEFAULT,
            };

            ID2D1RenderTarget* rt = null;
            s_d2dFactory->CreateWicBitmapRenderTarget(_wicBitmap, &rtProps, &rt);
            _renderTarget = rt;

            _renderTarget->BeginDraw();
            _drawingActive = true;
            _renderTarget->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
            // Spec §11.3 #18: grayscale AA is required for crisp text on transparent PBGRA bitmaps
            _renderTarget->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            Clear(ChartColor.Transparent);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public float LogicalWidth { get; }

    public float LogicalHeight { get; }

    public float DpiScale { get; }

    public int PixelWidth { get; }

    public int PixelHeight { get; }

    public static string ResolvedUiFontFamily
    {
        get
        {
            EnsureSharedFactories();
            return s_resolvedUiFontFamily ?? "Segoe UI";
        }
    }

    public static string ResolvedIconFontFamily
    {
        get
        {
            EnsureSharedFactories();
            return s_resolvedIconFontFamily ?? "Segoe MDL2 Assets";
        }
    }

    public void Clear(ChartColor color)
    {
        ThrowIfDisposed();
        EnsureDrawingActive();
        var c = ToD2DColor(color);
        _renderTarget->Clear(&c);
    }

    public void Save()
    {
        ThrowIfDisposed();
        _savedStates.Push(new SavedCanvasState(_currentTransform, _activeLayers.Count));
    }

    public void Restore()
    {
        ThrowIfDisposed();
        if (_savedStates.Count == 0)
        {
            return;
        }

        EnsureDrawingActive();
        var state = _savedStates.Pop();
        while (_activeLayers.Count > state.LayerDepth)
        {
            var lastIdx = _activeLayers.Count - 1;
            var layerPtr = (ID2D1Layer*)_activeLayers[lastIdx];
            _activeLayers.RemoveAt(lastIdx);
            _renderTarget->PopLayer();
            if (layerPtr is not null)
            {
                layerPtr->Release();
            }
        }

        _currentTransform = state.Transform;
        var m = _currentTransform;
        _renderTarget->SetTransform(&m);
    }

    public void Translate(float dx, float dy)
    {
        ThrowIfDisposed();
        EnsureDrawingActive();
        ApplyLocalTransform(MakeMatrix(1f, 0f, 0f, 1f, dx, dy));
    }

    public void Scale(float sx, float sy)
    {
        ThrowIfDisposed();
        EnsureDrawingActive();
        ApplyLocalTransform(MakeMatrix(sx, 0f, 0f, sy, 0f, 0f));
    }

    public void Rotate(float angleDegrees)
    {
        ThrowIfDisposed();
        EnsureDrawingActive();
        var rad = angleDegrees * (MathF.PI / 180f);
        var cos = MathF.Cos(rad);
        var sin = MathF.Sin(rad);
        ApplyLocalTransform(MakeMatrix(cos, sin, -sin, cos, 0f, 0f));
    }

    public void SetClipRoundedRect(ChartRect rect, ChartCornerRadius radius)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        EnsureDrawingActive();
        ID2D1PathGeometry* path = CreateRoundedRectGeometry(rect, radius);
        ID2D1Layer* layer = null;
        try
        {
            _renderTarget->CreateLayer(null, &layer);
            var layerParams = new D2D1_LAYER_PARAMETERS
            {
                contentBounds = new D2D_RECT_F
                {
                    left = rect.X,
                    top = rect.Y,
                    right = rect.Right,
                    bottom = rect.Bottom,
                },
                geometricMask = (ID2D1Geometry*)path,
                maskAntialiasMode = D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE,
                maskTransform = IdentityMatrix(),
                opacity = 1.0f,
                opacityBrush = null,
                layerOptions = D2D1_LAYER_OPTIONS.D2D1_LAYER_OPTIONS_NONE,
            };
            _renderTarget->PushLayer(&layerParams, layer);
            _activeLayers.Add((IntPtr)layer);
            layer = null; // Ownership transferred to _activeLayers
        }
        finally
        {
            if (layer is not null)
            {
                layer->Release();
            }

            if (path is not null)
            {
                path->Release();
            }
        }
    }

    public void FillRoundedRect(ChartRect rect, ChartCornerRadius radius, ChartColor color)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f || color.A == 0)
        {
            return;
        }

        EnsureDrawingActive();
        var brush = GetOrCreateSolidBrush(color);
        if (IsUniformRadius(radius))
        {
            var r = Math.Min(radius.TopLeft, Math.Min(rect.Width, rect.Height) * 0.5f);
            var rr = new D2D1_ROUNDED_RECT
            {
                rect = ToD2DRect(rect),
                radiusX = r,
                radiusY = r,
            };
            _renderTarget->FillRoundedRectangle(&rr, (ID2D1Brush*)brush);
            return;
        }

        var geom = CreateRoundedRectGeometry(rect, radius);
        try
        {
            _renderTarget->FillGeometry((ID2D1Geometry*)geom, (ID2D1Brush*)brush, null);
        }
        finally
        {
            if (geom is not null)
            {
                geom->Release();
            }
        }
    }

    public void FillRoundedRectGradient(ChartRect rect, ChartCornerRadius radius, ChartLinearGradient gradient)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f)
        {
            return;
        }

        EnsureDrawingActive();
        var brush = CreateLinearGradientBrush(gradient);
        try
        {
            if (IsUniformRadius(radius))
            {
                var r = Math.Min(radius.TopLeft, Math.Min(rect.Width, rect.Height) * 0.5f);
                var rr = new D2D1_ROUNDED_RECT
                {
                    rect = ToD2DRect(rect),
                    radiusX = r,
                    radiusY = r,
                };
                _renderTarget->FillRoundedRectangle(&rr, (ID2D1Brush*)brush);
            }
            else
            {
                var geom = CreateRoundedRectGeometry(rect, radius);
                try
                {
                    _renderTarget->FillGeometry((ID2D1Geometry*)geom, (ID2D1Brush*)brush, null);
                }
                finally
                {
                    if (geom is not null)
                    {
                        geom->Release();
                    }
                }
            }
        }
        finally
        {
            if (brush is not null)
            {
                brush->Release();
            }
        }
    }

    public void StrokeRoundedRect(ChartRect rect, ChartCornerRadius radius, ChartStrokeStyle stroke)
    {
        ThrowIfDisposed();
        if (rect.Width <= 0f || rect.Height <= 0f || stroke.Width <= 0f || stroke.Color.A == 0)
        {
            return;
        }

        EnsureDrawingActive();
        var brush = GetOrCreateSolidBrush(stroke.Color);
        var strokeStyle = CreateStrokeStyle(stroke.DashPattern, DiagramLineCap.Round, DiagramLineCap.Round, DiagramLineCap.Flat, DiagramLineJoin.Round);
        try
        {
            if (IsUniformRadius(radius))
            {
                var r = Math.Min(radius.TopLeft, Math.Min(rect.Width, rect.Height) * 0.5f);
                var rr = new D2D1_ROUNDED_RECT
                {
                    rect = ToD2DRect(rect),
                    radiusX = r,
                    radiusY = r,
                };
                _renderTarget->DrawRoundedRectangle(&rr, (ID2D1Brush*)brush, stroke.Width, strokeStyle);
            }
            else
            {
                var geom = CreateRoundedRectGeometry(rect, radius);
                try
                {
                    _renderTarget->DrawGeometry((ID2D1Geometry*)geom, (ID2D1Brush*)brush, stroke.Width, strokeStyle);
                }
                finally
                {
                    if (geom is not null)
                    {
                        geom->Release();
                    }
                }
            }
        }
        finally
        {
            if (strokeStyle is not null)
            {
                strokeStyle->Release();
            }
        }
    }

    public void DrawLine(ChartPoint start, ChartPoint target, ChartStrokeStyle stroke)
    {
        ThrowIfDisposed();
        if (stroke.Width <= 0f || stroke.Color.A == 0)
        {
            return;
        }

        EnsureDrawingActive();
        var brush = GetOrCreateSolidBrush(stroke.Color);
        var strokeStyle = CreateStrokeStyle(stroke.DashPattern, DiagramLineCap.Round, DiagramLineCap.Round, DiagramLineCap.Flat, DiagramLineJoin.Round);
        try
        {
            _renderTarget->DrawLine(ToD2DPoint(start), ToD2DPoint(target), (ID2D1Brush*)brush, stroke.Width, strokeStyle);
        }
        finally
        {
            if (strokeStyle is not null)
            {
                strokeStyle->Release();
            }
        }
    }

    public void DrawPolyline(IReadOnlyList<ChartPoint> points, ChartStrokeStyle stroke, bool smooth = false)
    {
        ThrowIfDisposed();
        if (points is null || points.Count < 2 || stroke.Width <= 0f || stroke.Color.A == 0)
        {
            return;
        }

        var path = BuildPolylinePath(points, smooth, closeToBaseline: false, baselineY: 0f);
        StrokePath(path, new DiagramStrokeStyle(stroke.Color, stroke.Width, stroke.DashPattern));
    }

    public void FillAreaGradient(
        IReadOnlyList<ChartPoint> points,
        float baselineY,
        ChartLinearGradient gradient,
        bool smooth = false)
    {
        ThrowIfDisposed();
        if (points is null || points.Count < 2)
        {
            return;
        }

        EnsureDrawingActive();
        var path = BuildPolylinePath(points, smooth, closeToBaseline: true, baselineY: baselineY);
        var geom = CreatePathGeometry(path, D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED);
        var brush = CreateLinearGradientBrush(gradient);
        try
        {
            if (geom is not null)
            {
                _renderTarget->FillGeometry((ID2D1Geometry*)geom, (ID2D1Brush*)brush, null);
            }
        }
        finally
        {
            if (brush is not null)
            {
                brush->Release();
            }

            if (geom is not null)
            {
                geom->Release();
            }
        }
    }

    public void DrawCircle(ChartPoint center, float radius, ChartColor? fill, ChartStrokeStyle? stroke = null)
    {
        var diagramStroke = stroke is not null
            ? new DiagramStrokeStyle(stroke.Color, stroke.Width, stroke.DashPattern)
            : null;
        DrawEllipse(center, radius, radius, fill, diagramStroke);
    }

    public void DrawEllipse(
        ChartPoint center,
        float radiusX,
        float radiusY,
        ChartColor? fill,
        DiagramStrokeStyle? stroke = null)
    {
        ThrowIfDisposed();
        if (radiusX <= 0f || radiusY <= 0f)
        {
            return;
        }

        EnsureDrawingActive();
        var ellipse = new D2D1_ELLIPSE
        {
            point = ToD2DPoint(center),
            radiusX = radiusX,
            radiusY = radiusY,
        };

        if (fill.HasValue && fill.Value.A > 0)
        {
            var fillBrush = GetOrCreateSolidBrush(fill.Value);
            _renderTarget->FillEllipse(&ellipse, (ID2D1Brush*)fillBrush);
        }

        if (stroke is not null && stroke.Width > 0f && stroke.Color.A > 0)
        {
            var strokeBrush = GetOrCreateSolidBrush(stroke.Color);
            var strokeStyle = CreateStrokeStyle(stroke.DashPattern, stroke.StartCap, stroke.EndCap, stroke.DashCap, stroke.LineJoin);
            try
            {
                _renderTarget->DrawEllipse(&ellipse, (ID2D1Brush*)strokeBrush, stroke.Width, strokeStyle);
            }
            finally
            {
                if (strokeStyle is not null)
                {
                    strokeStyle->Release();
                }
            }
        }
    }

    public void DrawArc(ChartPoint center, float radius, float startAngleDeg, float sweepAngleDeg, ChartStrokeStyle stroke)
    {
        ThrowIfDisposed();
        if (radius <= 0f || Math.Abs(sweepAngleDeg) < 0.05f || stroke.Width <= 0f || stroke.Color.A == 0)
        {
            return;
        }

        if (Math.Abs(sweepAngleDeg) >= 359.95f)
        {
            DrawCircle(center, radius, fill: null, stroke: stroke);
            return;
        }

        var startRad = startAngleDeg * (MathF.PI / 180f);
        var endRad = (startAngleDeg + sweepAngleDeg) * (MathF.PI / 180f);
        var sx = center.X + (MathF.Cos(startRad) * radius);
        var sy = center.Y + (MathF.Sin(startRad) * radius);
        var ex = center.X + (MathF.Cos(endRad) * radius);
        var ey = center.Y + (MathF.Sin(endRad) * radius);

        var path = new DiagramPath()
            .MoveTo(sx, sy)
            .ArcTo(
                ex,
                ey,
                radius,
                radius,
                rotationDeg: 0f,
                isLargeArc: Math.Abs(sweepAngleDeg) > 180f,
                sweepClockwise: sweepAngleDeg > 0f);

        StrokePath(
            path,
            new DiagramStrokeStyle(
                stroke.Color,
                stroke.Width,
                stroke.DashPattern,
                StartCap: DiagramLineCap.Flat,
                EndCap: DiagramLineCap.Flat));
    }

    public void DrawCheckmark(ChartRect box, ChartColor color, float strokeWidth = 1.8f)
    {
        ThrowIfDisposed();
        if (box.Width <= 0f || box.Height <= 0f || color.A == 0)
        {
            return;
        }

        var path = new DiagramPath()
            .MoveTo(box.X + (box.Width * 0.22f), box.Y + (box.Height * 0.53f))
            .LineTo(box.X + (box.Width * 0.43f), box.Y + (box.Height * 0.74f))
            .LineTo(box.X + (box.Width * 0.79f), box.Y + (box.Height * 0.28f));

        StrokePath(path, new DiagramStrokeStyle(color, strokeWidth));
    }

    public void FillPath(DiagramPath path, ChartColor color)
    {
        ThrowIfDisposed();
        if (path is null || path.IsEmpty || color.A == 0)
        {
            return;
        }

        EnsureDrawingActive();
        var geom = CreatePathGeometry(path, D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED);
        if (geom is null)
        {
            return;
        }

        try
        {
            var brush = GetOrCreateSolidBrush(color);
            _renderTarget->FillGeometry((ID2D1Geometry*)geom, (ID2D1Brush*)brush, null);
        }
        finally
        {
            geom->Release();
        }
    }

    public void StrokePath(DiagramPath path, DiagramStrokeStyle stroke)
    {
        ThrowIfDisposed();
        if (path is null || path.IsEmpty || stroke.Width <= 0f || stroke.Color.A == 0)
        {
            return;
        }

        EnsureDrawingActive();
        var geom = CreatePathGeometry(path, D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_HOLLOW);
        if (geom is null)
        {
            return;
        }

        var strokeStyle = CreateStrokeStyle(stroke.DashPattern, stroke.StartCap, stroke.EndCap, stroke.DashCap, stroke.LineJoin);
        try
        {
            var brush = GetOrCreateSolidBrush(stroke.Color);
            _renderTarget->DrawGeometry((ID2D1Geometry*)geom, (ID2D1Brush*)brush, stroke.Width, strokeStyle);
        }
        finally
        {
            if (strokeStyle is not null)
            {
                strokeStyle->Release();
            }

            geom->Release();
        }
    }

    public void FillPolygon(IReadOnlyList<ChartPoint> points, ChartColor color)
    {
        if (points is null || points.Count < 3 || color.A == 0)
        {
            return;
        }

        var path = new DiagramPath().MoveTo(points[0].X, points[0].Y);
        for (var i = 1; i < points.Count; i++)
        {
            path.LineTo(points[i].X, points[i].Y);
        }

        path.Close();
        FillPath(path, color);
    }

    public void StrokePolygon(IReadOnlyList<ChartPoint> points, DiagramStrokeStyle stroke)
    {
        if (points is null || points.Count < 3 || stroke.Width <= 0f || stroke.Color.A == 0)
        {
            return;
        }

        var path = new DiagramPath().MoveTo(points[0].X, points[0].Y);
        for (var i = 1; i < points.Count; i++)
        {
            path.LineTo(points[i].X, points[i].Y);
        }

        path.Close();
        StrokePath(path, stroke);
    }

    public ChartSize MeasureText(string text, ChartFont font) =>
        MeasureTextLayout(text, font, DiagramTextLayoutOptions.SingleLineLeft);

    public ChartSize MeasureTextLayout(string text, ChartFont font, DiagramTextLayoutOptions options)
    {
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(text))
        {
            return new ChartSize(0f, font.Size * 1.35f);
        }

        var layout = GetOrCreateTextLayout(text, font, options, maxHeight: 10_000f, out var isCached);
        try
        {
            DWRITE_TEXT_METRICS metrics;
            layout->GetMetrics(&metrics);
            return new ChartSize(
                Math.Max(metrics.width, metrics.widthIncludingTrailingWhitespace),
                Math.Max(metrics.height, font.Size * 1.15f));
        }
        finally
        {
            if (!isCached && layout is not null)
            {
                layout->Release();
            }
        }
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

        EnsureDrawingActive();
        var layout = GetOrCreateTextLayout(text, font, DiagramTextLayoutOptions.SingleLineLeft, maxHeight: 4096f, out var isCached);
        try
        {
            DWRITE_TEXT_METRICS metrics;
            layout->GetMetrics(&metrics);

            var width = Math.Max(metrics.width, metrics.widthIncludingTrailingWhitespace);
            var height = metrics.height;

            var drawX = horizontalAlign switch
            {
                ChartTextAlign.Center => x - (width * 0.5f),
                ChartTextAlign.Right => x - width,
                _ => x,
            };

            var drawY = verticalAlign switch
            {
                ChartVerticalAlign.Middle => y - (height * 0.5f),
                ChartVerticalAlign.Bottom => y - height,
                _ => y,
            };

            var brush = GetOrCreateSolidBrush(color);
            _renderTarget->DrawTextLayout(
                new D2D_POINT_2F { x = drawX, y = drawY },
                layout,
                (ID2D1Brush*)brush,
                D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT);
        }
        finally
        {
            if (!isCached && layout is not null)
            {
                layout->Release();
            }
        }
    }

    public void DrawTextLayout(
        string text,
        ChartRect bounds,
        ChartFont font,
        ChartColor defaultColor,
        DiagramTextLayoutOptions options)
    {
        ThrowIfDisposed();
        if (string.IsNullOrEmpty(text) || defaultColor.A == 0 || bounds.Width <= 0f || bounds.Height <= 0f)
        {
            return;
        }

        EnsureDrawingActive();
        var effOpts = options with { MaxWidth = Math.Min(options.MaxWidth, bounds.Width) };
        var layout = GetOrCreateTextLayout(text, font, effOpts, maxHeight: bounds.Height, out var isCached);
        try
        {
            var brush = GetOrCreateSolidBrush(defaultColor);
            _renderTarget->DrawTextLayout(
                new D2D_POINT_2F { x = bounds.X, y = bounds.Y },
                layout,
                (ID2D1Brush*)brush,
                D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT | D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP);
        }
        finally
        {
            if (!isCached && layout is not null)
            {
                layout->Release();
            }
        }
    }

    public void DrawIconGlyph(
        char glyph,
        ChartRect bounds,
        ChartColor color,
        float fontSize = 16f)
    {
        ThrowIfDisposed();
        if (color.A == 0 || bounds.Width <= 0f || bounds.Height <= 0f)
        {
            return;
        }

        EnsureDrawingActive();
        var iconFont = new ChartFont(ResolvedIconFontFamily, fontSize, Bold: false, Italic: false);
        var text = glyph.ToString();
        var opts = new DiagramTextLayoutOptions(
            MaxWidth: bounds.Width,
            WordWrap: false,
            HorizontalAlign: ChartTextAlign.Center,
            VerticalAlign: ChartVerticalAlign.Middle);

        // Bypass UI font override for icon glyphs so Segoe Fluent Icons / MDL2 always renders
        var format = GetOrCreateTextFormatRaw(iconFont.Family, iconFont.Size, bold: false, italic: false);
        IDWriteTextLayout* layout = null;
        try
        {
            s_dwriteFactory->CreateTextLayout(text, (uint)text.Length, format, bounds.Width, bounds.Height, &layout);
            layout->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER);
            layout->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
            layout->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);

            var brush = GetOrCreateSolidBrush(color);
            _renderTarget->DrawTextLayout(
                new D2D_POINT_2F { x = bounds.X, y = bounds.Y },
                layout,
                (ID2D1Brush*)brush,
                D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
        }
        finally
        {
            if (layout is not null)
            {
                layout->Release();
            }
        }
    }

    public byte[] EncodePng()
    {
        ThrowIfDisposed();

        // Unwind any remaining clip layers cleanly before EndDraw
        while (_activeLayers.Count > 0)
        {
            var idx = _activeLayers.Count - 1;
            var layerPtr = (ID2D1Layer*)_activeLayers[idx];
            _activeLayers.RemoveAt(idx);
            _renderTarget->PopLayer();
            if (layerPtr is not null)
            {
                layerPtr->Release();
            }
        }

        if (_drawingActive)
        {
            var hrEnd = _renderTarget->EndDraw(null, null);
            _drawingActive = false;
            if (hrEnd.Failed)
            {
                Marshal.ThrowExceptionForHR(hrEnd.Value);
            }
        }

        IStream* stream = null;
        IWICBitmapEncoder* encoder = null;
        IWICBitmapFrameEncode* frame = null;

        try
        {
            var hrStream = PInvoke.CreateStreamOnHGlobal(HGLOBAL.Null, true, &stream);
            if (hrStream.Failed || stream is null)
            {
                Marshal.ThrowExceptionForHR(hrStream.Value);
            }

            var pngFormat = PInvoke.GUID_ContainerFormatPng;
            encoder = _wicFactory->CreateEncoder(&pngFormat, null);
            encoder->Initialize(stream, WICBitmapEncoderCacheOption.WICBitmapEncoderNoCache);
            encoder->CreateNewFrame(&frame, null);
            frame->Initialize(null);
            frame->SetSize((uint)PixelWidth, (uint)PixelHeight);
            var pixelFormat = PInvoke.GUID_WICPixelFormat32bppPBGRA;
            frame->SetPixelFormat(&pixelFormat);
            frame->WriteSource((IWICBitmapSource*)_wicBitmap, null);
            frame->Commit();
            encoder->Commit();

            HGLOBAL hGlobal;
            var hrGlobal = PInvoke.GetHGlobalFromStream(stream, &hGlobal);
            if (hrGlobal.Failed)
            {
                Marshal.ThrowExceptionForHR(hrGlobal.Value);
            }

            var size = (int)PInvoke.GlobalSize(hGlobal);
            if (size <= 0)
            {
                throw new InvalidOperationException("WIC PNG encoder returned an empty stream.");
            }

            var ptr = PInvoke.GlobalLock(hGlobal);
            if (ptr is null)
            {
                throw new InvalidOperationException("GlobalLock failed while reading encoded PNG stream.");
            }

            try
            {
                var bytes = new byte[size];
                Marshal.Copy((IntPtr)ptr, bytes, 0, size);
                return bytes;
            }
            finally
            {
                _ = PInvoke.GlobalUnlock(hGlobal);
            }
        }
        finally
        {
            if (frame is not null)
            {
                frame->Release();
            }

            if (encoder is not null)
            {
                encoder->Release();
            }

            if (stream is not null)
            {
                stream->Release();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (var ptr in _textLayouts.Values)
        {
            if (ptr != IntPtr.Zero)
            {
                ((IDWriteTextLayout*)ptr)->Release();
            }
        }

        _textLayouts.Clear();

        foreach (var ptr in _textFormats.Values)
        {
            if (ptr != IntPtr.Zero)
            {
                ((IDWriteTextFormat*)ptr)->Release();
            }
        }

        _textFormats.Clear();

        foreach (var ptr in _solidBrushes.Values)
        {
            if (ptr != IntPtr.Zero)
            {
                ((ID2D1SolidColorBrush*)ptr)->Release();
            }
        }

        _solidBrushes.Clear();

        while (_activeLayers.Count > 0)
        {
            var idx = _activeLayers.Count - 1;
            var layerPtr = (ID2D1Layer*)_activeLayers[idx];
            _activeLayers.RemoveAt(idx);
            if (_drawingActive && _renderTarget is not null)
            {
                _renderTarget->PopLayer();
            }

            if (layerPtr is not null)
            {
                layerPtr->Release();
            }
        }

        if (_drawingActive && _renderTarget is not null)
        {
            _ = _renderTarget->EndDraw(null, null);
            _drawingActive = false;
        }

        if (_renderTarget is not null)
        {
            _renderTarget->Release();
            _renderTarget = null;
        }

        if (_wicBitmap is not null)
        {
            _wicBitmap->Release();
            _wicBitmap = null;
        }

        if (_wicFactory is not null)
        {
            _wicFactory->Release();
            _wicFactory = null;
        }
    }

    private static void EnsureSharedFactories()
    {
        if (s_d2dFactory is not null && s_dwriteFactory is not null)
        {
            return;
        }

        lock (SharedFactoryLock)
        {
            if (s_d2dFactory is null)
            {
                var d2dGuid = typeof(ID2D1Factory).GUID;
                var hrD2d = PInvoke.D2D1CreateFactory(
                    D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_MULTI_THREADED,
                    in d2dGuid,
                    null,
                    out var rawD2d);
                if (hrD2d.Failed || rawD2d is null)
                {
                    Marshal.ThrowExceptionForHR(hrD2d.Value);
                }

                s_d2dFactory = (ID2D1Factory*)rawD2d;
            }

            if (s_dwriteFactory is null)
            {
                var dwGuid = typeof(IDWriteFactory).GUID;
                var hrDw = PInvoke.DWriteCreateFactory(
                    DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED,
                    in dwGuid,
                    out var rawDw);
                if (hrDw.Failed || rawDw is null)
                {
                    Marshal.ThrowExceptionForHR(hrDw.Value);
                }

                s_dwriteFactory = (IDWriteFactory*)rawDw;
                ResolveSystemFontsLocked();
            }
        }
    }

    private static void ResolveSystemFontsLocked()
    {
        IDWriteFontCollection* sysFonts = null;
        try
        {
            s_dwriteFactory->GetSystemFontCollection(&sysFonts, false);
            if (sysFonts is not null)
            {
                s_resolvedUiFontFamily = HasFontFamily(sysFonts, "Segoe UI Variable Text")
                    ? "Segoe UI Variable Text"
                    : "Segoe UI";
                s_resolvedIconFontFamily = HasFontFamily(sysFonts, "Segoe Fluent Icons")
                    ? "Segoe Fluent Icons"
                    : "Segoe MDL2 Assets";
            }
        }
        catch
        {
            s_resolvedUiFontFamily ??= "Segoe UI";
            s_resolvedIconFontFamily ??= "Segoe MDL2 Assets";
        }
        finally
        {
            if (sysFonts is not null)
            {
                sysFonts->Release();
            }
        }
    }

    private static bool HasFontFamily(IDWriteFontCollection* collection, string familyName)
    {
        uint index;
        BOOL exists;
        fixed (char* pName = familyName)
        {
            collection->FindFamilyName(pName, &index, &exists);
        }

        return exists;
    }

    private void EnsureDrawingActive()
    {
        if (!_drawingActive)
        {
            _renderTarget->BeginDraw();
            _drawingActive = true;
            var m = _currentTransform;
            _renderTarget->SetTransform(&m);
        }
    }

    private void ApplyLocalTransform(D2D_MATRIX_3X2_F local)
    {
        _currentTransform = MultiplyMatrix(local, _currentTransform);
        var m = _currentTransform;
        _renderTarget->SetTransform(&m);
    }

    private ID2D1SolidColorBrush* GetOrCreateSolidBrush(ChartColor color)
    {
        var key = color.ToArgb();
        if (_solidBrushes.TryGetValue(key, out var existing) && existing != IntPtr.Zero)
        {
            return (ID2D1SolidColorBrush*)existing;
        }

        var d2dColor = ToD2DColor(color);
        ID2D1SolidColorBrush* brush = null;
        _renderTarget->CreateSolidColorBrush(&d2dColor, null, &brush);
        _solidBrushes[key] = (IntPtr)brush;
        return brush;
    }

    private ID2D1LinearGradientBrush* CreateLinearGradientBrush(ChartLinearGradient gradient)
    {
        var stops = stackalloc D2D1_GRADIENT_STOP[2];
        stops[0] = new D2D1_GRADIENT_STOP { position = 0f, color = ToD2DColor(gradient.StartColor) };
        stops[1] = new D2D1_GRADIENT_STOP { position = 1f, color = ToD2DColor(gradient.EndColor) };

        ID2D1GradientStopCollection* stopCollection = null;
        _renderTarget->CreateGradientStopCollection(
            stops,
            2,
            D2D1_GAMMA.D2D1_GAMMA_2_2,
            D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            &stopCollection);

        try
        {
            var props = new D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES
            {
                startPoint = ToD2DPoint(gradient.Start),
                endPoint = ToD2DPoint(gradient.End),
            };
            ID2D1LinearGradientBrush* brush = null;
            _renderTarget->CreateLinearGradientBrush(&props, null, stopCollection, &brush);
            return brush;
        }
        finally
        {
            if (stopCollection is not null)
            {
                stopCollection->Release();
            }
        }
    }

    private ID2D1StrokeStyle* CreateStrokeStyle(
        float[]? dashPattern,
        DiagramLineCap startCap,
        DiagramLineCap endCap,
        DiagramLineCap dashCap,
        DiagramLineJoin lineJoin)
    {
        var hasDashes = dashPattern is { Length: > 0 };
        var props = new D2D1_STROKE_STYLE_PROPERTIES
        {
            startCap = MapCap(startCap),
            endCap = MapCap(endCap),
            dashCap = MapCap(dashCap),
            lineJoin = MapJoin(lineJoin),
            miterLimit = 10f,
            dashStyle = hasDashes ? D2D1_DASH_STYLE.D2D1_DASH_STYLE_CUSTOM : D2D1_DASH_STYLE.D2D1_DASH_STYLE_SOLID,
            dashOffset = 0f,
        };

        ID2D1StrokeStyle* style = null;
        if (hasDashes)
        {
            fixed (float* pDashes = dashPattern)
            {
                s_d2dFactory->CreateStrokeStyle(&props, pDashes, (uint)dashPattern!.Length, &style);
            }
        }
        else
        {
            s_d2dFactory->CreateStrokeStyle(&props, null, 0, &style);
        }

        return style;
    }

    private IDWriteTextFormat* GetOrCreateTextFormat(ChartFont font)
    {
        var family = ResolveEffectiveFontFamily(font.Family);
        return GetOrCreateTextFormatRaw(family, font.Size, font.Bold, font.Italic);
    }

    private IDWriteTextFormat* GetOrCreateTextFormatRaw(string family, float size, bool bold, bool italic)
    {
        var sizeKey = (int)Math.Round(Math.Clamp(size, 6f, 128f) * 10f);
        var key = (family, sizeKey, bold, italic);
        if (_textFormats.TryGetValue(key, out var existing) && existing != IntPtr.Zero)
        {
            return (IDWriteTextFormat*)existing;
        }

        IDWriteTextFormat* format = null;
        s_dwriteFactory->CreateTextFormat(
            family,
            null,
            bold ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_REGULAR,
            italic ? DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_ITALIC : DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
            DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL,
            sizeKey / 10f,
            "en-US",
            &format);
        _textFormats[key] = (IntPtr)format;
        return format;
    }

    private IDWriteTextLayout* GetOrCreateTextLayout(
        string text,
        ChartFont font,
        DiagramTextLayoutOptions options,
        float maxHeight,
        out bool isCached)
    {
        var hasSpans = options.Spans is { Count: > 0 };
        var maxW = Math.Max(1f, options.MaxWidth);
        var maxH = Math.Max(1f, maxHeight);
        var family = ResolveEffectiveFontFamily(font.Family);
        var sizeKey = (int)Math.Round(Math.Clamp(font.Size, 6f, 128f) * 10f);

        var cacheKey = new TextLayoutCacheKey(
            text,
            family,
            sizeKey,
            font.Bold,
            font.Italic,
            (int)Math.Round(maxW * 2f),
            (int)Math.Round(maxH * 2f),
            options.WordWrap,
            options.HorizontalAlign,
            options.VerticalAlign);

        if (!hasSpans && _textLayouts.TryGetValue(cacheKey, out var cached) && cached != IntPtr.Zero)
        {
            isCached = true;
            return (IDWriteTextLayout*)cached;
        }

        var format = GetOrCreateTextFormat(font);
        IDWriteTextLayout* layout = null;
        s_dwriteFactory->CreateTextLayout(text, (uint)text.Length, format, maxW, maxH, &layout);

        layout->SetWordWrapping(options.WordWrap
            ? DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_WRAP
            : DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);

        layout->SetTextAlignment(options.HorizontalAlign switch
        {
            ChartTextAlign.Center => DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER,
            ChartTextAlign.Right => DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_TRAILING,
            _ => DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING,
        });

        layout->SetParagraphAlignment(options.VerticalAlign switch
        {
            ChartVerticalAlign.Middle => DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER,
            ChartVerticalAlign.Bottom => DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_FAR,
            _ => DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_NEAR,
        });

        if (hasSpans)
        {
            foreach (var span in options.Spans!)
            {
                if (span.StartIndex < 0 || span.Length <= 0 || span.StartIndex >= text.Length)
                {
                    continue;
                }

                var safeLen = Math.Min(span.Length, text.Length - span.StartIndex);
                var range = new DWRITE_TEXT_RANGE
                {
                    startPosition = (uint)span.StartIndex,
                    length = (uint)safeLen,
                };
                if (span.Bold)
                {
                    layout->SetFontWeight(DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_BOLD, range);
                }

                if (span.Italic)
                {
                    layout->SetFontStyle(DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_ITALIC, range);
                }

                if (span.Color is ChartColor spanColor)
                {
                    var spanBrush = GetOrCreateSolidBrush(spanColor);
                    layout->SetDrawingEffect((IUnknown*)spanBrush, range);
                }
            }
        }

        if (!hasSpans)
        {
            if (_textLayouts.Count >= MaxCachedTextLayouts)
            {
                // Bounded eviction to prevent unbounded COM object growth on large diagrams
                foreach (var ptr in _textLayouts.Values)
                {
                    if (ptr != IntPtr.Zero)
                    {
                        ((IDWriteTextLayout*)ptr)->Release();
                    }
                }

                _textLayouts.Clear();
            }

            _textLayouts[cacheKey] = (IntPtr)layout;
            isCached = true;
            return layout;
        }

        isCached = false;
        return layout;
    }

    private string ResolveEffectiveFontFamily(string requested)
    {
        if (_fontFamilyOverride is not null)
        {
            return _fontFamilyOverride;
        }

        if (string.IsNullOrWhiteSpace(requested) ||
            string.Equals(requested, "Segoe UI", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(requested, "Segoe UI Variable", StringComparison.OrdinalIgnoreCase))
        {
            return ResolvedUiFontFamily;
        }

        return requested;
    }

    private static ID2D1PathGeometry* CreatePathGeometry(DiagramPath path, D2D1_FIGURE_BEGIN figureBegin)
    {
        ID2D1PathGeometry* geom = null;
        s_d2dFactory->CreatePathGeometry(&geom);

        ID2D1GeometrySink* sink = null;
        try
        {
            geom->Open(&sink);
            sink->SetFillMode(D2D1_FILL_MODE.D2D1_FILL_MODE_WINDING);

            var figureOpen = false;
            foreach (var cmd in path.Commands)
            {
                switch (cmd.Kind)
                {
                    case DiagramPathCommandKind.MoveTo:
                        if (figureOpen)
                        {
                            sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
                        }

                        sink->BeginFigure(new D2D_POINT_2F { x = cmd.X1, y = cmd.Y1 }, figureBegin);
                        figureOpen = true;
                        break;

                    case DiagramPathCommandKind.LineTo:
                        if (!figureOpen)
                        {
                            sink->BeginFigure(new D2D_POINT_2F { x = cmd.X1, y = cmd.Y1 }, figureBegin);
                            figureOpen = true;
                        }
                        else
                        {
                            sink->AddLine(new D2D_POINT_2F { x = cmd.X1, y = cmd.Y1 });
                        }

                        break;

                    case DiagramPathCommandKind.CubicTo:
                        if (figureOpen)
                        {
                            var bez = new D2D1_BEZIER_SEGMENT
                            {
                                point1 = new D2D_POINT_2F { x = cmd.X1, y = cmd.Y1 },
                                point2 = new D2D_POINT_2F { x = cmd.X2, y = cmd.Y2 },
                                point3 = new D2D_POINT_2F { x = cmd.X3, y = cmd.Y3 },
                            };
                            sink->AddBezier(&bez);
                        }

                        break;

                    case DiagramPathCommandKind.QuadTo:
                        if (figureOpen)
                        {
                            var q = new D2D1_QUADRATIC_BEZIER_SEGMENT
                            {
                                point1 = new D2D_POINT_2F { x = cmd.X1, y = cmd.Y1 },
                                point2 = new D2D_POINT_2F { x = cmd.X2, y = cmd.Y2 },
                            };
                            sink->AddQuadraticBezier(&q);
                        }

                        break;

                    case DiagramPathCommandKind.ArcTo:
                        if (figureOpen)
                        {
                            var arc = new D2D1_ARC_SEGMENT
                            {
                                point = new D2D_POINT_2F { x = cmd.X1, y = cmd.Y1 },
                                size = new D2D_SIZE_F { width = cmd.X2, height = cmd.Y2 },
                                rotationAngle = cmd.RotationDeg,
                                sweepDirection = cmd.SweepClockwise
                                    ? D2D1_SWEEP_DIRECTION.D2D1_SWEEP_DIRECTION_CLOCKWISE
                                    : D2D1_SWEEP_DIRECTION.D2D1_SWEEP_DIRECTION_COUNTER_CLOCKWISE,
                                arcSize = cmd.IsLargeArc
                                    ? D2D1_ARC_SIZE.D2D1_ARC_SIZE_LARGE
                                    : D2D1_ARC_SIZE.D2D1_ARC_SIZE_SMALL,
                            };
                            sink->AddArc(&arc);
                        }

                        break;

                    case DiagramPathCommandKind.Close:
                        if (figureOpen)
                        {
                            sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_CLOSED);
                            figureOpen = false;
                        }

                        break;
                }
            }

            if (figureOpen)
            {
                sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
            }

            sink->Close();
            return geom;
        }
        catch
        {
            if (geom is not null)
            {
                geom->Release();
            }

            throw;
        }
        finally
        {
            if (sink is not null)
            {
                sink->Release();
            }
        }
    }

    private static ID2D1PathGeometry* CreateRoundedRectGeometry(ChartRect rect, ChartCornerRadius radius)
    {
        var maxR = Math.Min(rect.Width, rect.Height) * 0.5f;
        var tl = Math.Clamp(radius.TopLeft, 0f, maxR);
        var tr = Math.Clamp(radius.TopRight, 0f, maxR);
        var br = Math.Clamp(radius.BottomRight, 0f, maxR);
        var bl = Math.Clamp(radius.BottomLeft, 0f, maxR);

        var path = new DiagramPath().MoveTo(rect.X + tl, rect.Y);
        path.LineTo(rect.Right - tr, rect.Y);
        if (tr > 0.01f)
        {
            path.ArcTo(rect.Right, rect.Y + tr, tr, tr, sweepClockwise: true);
        }

        path.LineTo(rect.Right, rect.Bottom - br);
        if (br > 0.01f)
        {
            path.ArcTo(rect.Right - br, rect.Bottom, br, br, sweepClockwise: true);
        }

        path.LineTo(rect.X + bl, rect.Bottom);
        if (bl > 0.01f)
        {
            path.ArcTo(rect.X, rect.Bottom - bl, bl, bl, sweepClockwise: true);
        }

        path.LineTo(rect.X, rect.Y + tl);
        if (tl > 0.01f)
        {
            path.ArcTo(rect.X + tl, rect.Y, tl, tl, sweepClockwise: true);
        }

        path.Close();
        return CreatePathGeometry(path, D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED);
    }

    private static DiagramPath BuildPolylinePath(
        IReadOnlyList<ChartPoint> points,
        bool smooth,
        bool closeToBaseline,
        float baselineY)
    {
        var path = new DiagramPath().MoveTo(points[0].X, points[0].Y);
        if (smooth && points.Count >= 3)
        {
            // Catmull-Rom to cubic Bézier smooth curve
            const float tension = 0.25f;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var p0 = points[Math.Max(0, i - 1)];
                var p1 = points[i];
                var p2 = points[i + 1];
                var p3 = points[Math.Min(points.Count - 1, i + 2)];

                var c1x = p1.X + ((p2.X - p0.X) * tension);
                var c1y = p1.Y + ((p2.Y - p0.Y) * tension);
                var c2x = p2.X - ((p3.X - p1.X) * tension);
                var c2y = p2.Y - ((p3.Y - p1.Y) * tension);
                path.CubicTo(c1x, c1y, c2x, c2y, p2.X, p2.Y);
            }
        }
        else
        {
            for (var i = 1; i < points.Count; i++)
            {
                path.LineTo(points[i].X, points[i].Y);
            }
        }

        if (closeToBaseline)
        {
            path.LineTo(points[^1].X, baselineY);
            path.LineTo(points[0].X, baselineY);
            path.Close();
        }

        return path;
    }

    private static bool IsUniformRadius(ChartCornerRadius r) =>
        Math.Abs(r.TopLeft - r.TopRight) < 0.01f &&
        Math.Abs(r.TopLeft - r.BottomRight) < 0.01f &&
        Math.Abs(r.TopLeft - r.BottomLeft) < 0.01f;

    private static D2D1_COLOR_F ToD2DColor(ChartColor c) => new()
    {
        r = c.R / 255f,
        g = c.G / 255f,
        b = c.B / 255f,
        a = c.A / 255f,
    };

    private static D2D_POINT_2F ToD2DPoint(ChartPoint p) => new() { x = p.X, y = p.Y };

    private static D2D_RECT_F ToD2DRect(ChartRect r) => new()
    {
        left = r.X,
        top = r.Y,
        right = r.Right,
        bottom = r.Bottom,
    };

    private static D2D1_CAP_STYLE MapCap(DiagramLineCap cap) => cap switch
    {
        DiagramLineCap.Flat => D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT,
        DiagramLineCap.Square => D2D1_CAP_STYLE.D2D1_CAP_STYLE_SQUARE,
        DiagramLineCap.Triangle => D2D1_CAP_STYLE.D2D1_CAP_STYLE_TRIANGLE,
        _ => D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND,
    };

    private static D2D1_LINE_JOIN MapJoin(DiagramLineJoin join) => join switch
    {
        DiagramLineJoin.Miter => D2D1_LINE_JOIN.D2D1_LINE_JOIN_MITER,
        DiagramLineJoin.Bevel => D2D1_LINE_JOIN.D2D1_LINE_JOIN_BEVEL,
        _ => D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND,
    };

    private static D2D_MATRIX_3X2_F MakeMatrix(float m11, float m12, float m21, float m22, float dx, float dy)
    {
        var m = default(D2D_MATRIX_3X2_F);
        m.Anonymous.Anonymous1.m11 = m11;
        m.Anonymous.Anonymous1.m12 = m12;
        m.Anonymous.Anonymous1.m21 = m21;
        m.Anonymous.Anonymous1.m22 = m22;
        m.Anonymous.Anonymous1.dx = dx;
        m.Anonymous.Anonymous1.dy = dy;
        return m;
    }

    private static D2D_MATRIX_3X2_F IdentityMatrix() => MakeMatrix(1f, 0f, 0f, 1f, 0f, 0f);

    private static D2D_MATRIX_3X2_F MultiplyMatrix(D2D_MATRIX_3X2_F a, D2D_MATRIX_3X2_F b)
    {
        ref readonly var ma = ref a.Anonymous.Anonymous1;
        ref readonly var mb = ref b.Anonymous.Anonymous1;
        return MakeMatrix(
            (ma.m11 * mb.m11) + (ma.m12 * mb.m21),
            (ma.m11 * mb.m12) + (ma.m12 * mb.m22),
            (ma.m21 * mb.m11) + (ma.m22 * mb.m21),
            (ma.m21 * mb.m12) + (ma.m22 * mb.m22),
            (ma.dx * mb.m11) + (ma.dy * mb.m21) + mb.dx,
            (ma.dx * mb.m12) + (ma.dy * mb.m22) + mb.dy);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private readonly record struct SavedCanvasState(D2D_MATRIX_3X2_F Transform, int LayerDepth);

    private readonly record struct TextLayoutCacheKey(
        string Text,
        string Family,
        int SizeKey,
        bool Bold,
        bool Italic,
        int MaxWidthKey,
        int MaxHeightKey,
        bool WordWrap,
        ChartTextAlign HorizontalAlign,
        ChartVerticalAlign VerticalAlign);
}
