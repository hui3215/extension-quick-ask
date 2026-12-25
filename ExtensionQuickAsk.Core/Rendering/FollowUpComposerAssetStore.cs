using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record FollowUpComposerPalette(
    bool IsDark,
    string FillUri,
    string BorderUri,
    string TopLeftCornerUri,
    string TopRightCornerUri,
    string BottomLeftCornerUri,
    string BottomRightCornerUri,
    string SendButtonUri,
    string ThinkingOffPillUri,
    string ThinkingOnPillUri,
    string ThinkingAlwaysOnPillUri,
    int ThinkingPillWidthDip);

/// <summary>
/// Generates and disk-caches crisp HiDPI micro-PNG chrome assets for the capsule inline follow-up
/// composer: 12px 9-slice rounded corners, 1px border &amp; surface swatches, circular orange ↑ send
/// button, and Direct2D-rendered "思考 / Think" toggle pill buttons across Light/Dark themes and
/// Zh/En locales. Served via synchronous <c>file:///</c> URIs for zero-flicker WinUI 3 rendering.
/// </summary>
public sealed class FollowUpComposerAssetStore
{
    public const int CornerSizeDip = 12;
    public const int SendButtonSizeDip = 32;
    public const int ThinkingPillHeightDip = 32;

    private const string AssetVersion = "composer_v2";

    private static readonly Lazy<FollowUpComposerAssetStore> SharedDefault = new(
        () => new FollowUpComposerAssetStore(Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_ComposerAssets")));

    private static readonly uint[] CrcTable = BuildCrcTable();

    private readonly string _rootDirectory;
    private readonly ConcurrentDictionary<string, string> _uriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _writeLock = new();

    public FollowUpComposerAssetStore(string cacheDirectory)
    {
        var baseDir = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_ComposerAssets")
            : cacheDirectory;
        _rootDirectory = Path.Combine(baseDir, AssetVersion);
        Directory.CreateDirectory(_rootDirectory);
    }

    public static FollowUpComposerAssetStore Default => SharedDefault.Value;

    public FollowUpComposerPalette GetPalette(bool isDark, bool isZh)
    {
        var themeTag = isDark ? "d" : "l";
        var langTag = isZh ? "zh" : "en";
        var pillWidth = isZh ? 68 : 74;

        var fillArgb = isDark ? 0xFF1E1E21u : 0xFFF6F6F8u;
        var borderArgb = isDark ? 0xFF34343Au : 0xFFD6D6DEu;

        return new FollowUpComposerPalette(
            IsDark: isDark,
            FillUri: GetOrCreateAsset($"fill_{themeTag}", () => RenderSolidSwatch(fillArgb)),
            BorderUri: GetOrCreateAsset($"bdr_{themeTag}", () => RenderSolidSwatch(borderArgb)),
            TopLeftCornerUri: GetOrCreateAsset($"tl_{themeTag}", () => RenderCornerCap(CornerPosition.TopLeft, fillArgb, borderArgb)),
            TopRightCornerUri: GetOrCreateAsset($"tr_{themeTag}", () => RenderCornerCap(CornerPosition.TopRight, fillArgb, borderArgb)),
            BottomLeftCornerUri: GetOrCreateAsset($"bl_{themeTag}", () => RenderCornerCap(CornerPosition.BottomLeft, fillArgb, borderArgb)),
            BottomRightCornerUri: GetOrCreateAsset($"br_{themeTag}", () => RenderCornerCap(CornerPosition.BottomRight, fillArgb, borderArgb)),
            SendButtonUri: GetOrCreateAsset($"send_{themeTag}", () => RenderSendCircleButton(isDark)),
            ThinkingOffPillUri: GetOrCreateAsset($"think_off_{themeTag}_{langTag}", () => RenderThinkingPill(isDark, isZh, pillWidth, SessionThinkingMode.Off)),
            ThinkingOnPillUri: GetOrCreateAsset($"think_on_{themeTag}_{langTag}", () => RenderThinkingPill(isDark, isZh, pillWidth, SessionThinkingMode.On)),
            ThinkingAlwaysOnPillUri: GetOrCreateAsset($"think_always_{themeTag}_{langTag}", () => RenderThinkingPill(isDark, isZh, pillWidth, SessionThinkingMode.AlwaysOn)),
            ThinkingPillWidthDip: pillWidth);
    }

    private string GetOrCreateAsset(string name, Func<byte[]> generator)
    {
        if (_uriCache.TryGetValue(name, out var cached))
        {
            var localPath = new Uri(cached).LocalPath;
            if (File.Exists(localPath))
            {
                return cached;
            }
        }

        var filePath = Path.Combine(_rootDirectory, $"{name}.png");
        if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
        {
            lock (_writeLock)
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
                {
                    Directory.CreateDirectory(_rootDirectory);
                    var bytes = generator();
                    var tmp = $"{filePath}.{Guid.NewGuid():N}.tmp";
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, filePath, overwrite: true);
                }
            }
        }

        var uri = new Uri(filePath, UriKind.Absolute).AbsoluteUri;
        _uriCache[name] = uri;
        return uri;
    }

    private static byte[] RenderSolidSwatch(uint argb)
    {
        var rgba = new byte[4];
        rgba[0] = (byte)((argb >> 16) & 0xFF);
        rgba[1] = (byte)((argb >> 8) & 0xFF);
        rgba[2] = (byte)(argb & 0xFF);
        rgba[3] = (byte)((argb >> 24) & 0xFF);
        return EncodeRgbaPng(rgba, 1, 1);
    }

    private enum CornerPosition
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    /// <summary>
    /// Renders a 4x HiDPI (48x48px = 12x12 DIP) seamless quarter-circle rounded corner cap
    /// with a 1 DIP (4px) anti-aliased border stroke matching the horizontal/vertical 1px strips.
    /// </summary>
    private static byte[] RenderCornerCap(CornerPosition pos, uint fillArgb, uint borderArgb)
    {
        const int size = CornerSizeDip * 4; // 48px = 12 DIP @ 4x
        const float outerRadius = size; // Full tangent quarter-circle
        const float borderThickness = 4.0f; // 1 DIP @ 4x

        var cx = pos is CornerPosition.TopLeft or CornerPosition.BottomLeft ? outerRadius : 0f;
        var cy = pos is CornerPosition.TopLeft or CornerPosition.TopRight ? outerRadius : 0f;

        var rgba = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;
                var dx = px - cx;
                var dy = py - cy;
                var distFromOuterEdge = outerRadius - MathF.Sqrt((dx * dx) + (dy * dy));
                if (distFromOuterEdge <= -0.5f)
                {
                    continue;
                }

                var outerCov = Math.Clamp(distFromOuterEdge + 0.5f, 0f, 1f);
                var innerCov = Math.Clamp(distFromOuterEdge - borderThickness + 0.5f, 0f, 1f);
                var rgb = LerpArgb(borderArgb, fillArgb, innerCov);
                var alpha = (byte)Math.Clamp((int)Math.Round(outerCov * 255f), 0, 255);

                var idx = ((y * size) + x) * 4;
                rgba[idx] = (byte)((rgb >> 16) & 0xFF);
                rgba[idx + 1] = (byte)((rgb >> 8) & 0xFF);
                rgba[idx + 2] = (byte)(rgb & 0xFF);
                rgba[idx + 3] = alpha;
            }
        }

        return EncodeRgbaPng(rgba, size, size);
    }

    private static ChartColor GetCapsuleFillColor(bool isDark) =>
        ChartColor.FromHex(isDark ? "#1E1E21" : "#F6F6F8");

    /// <summary>
    /// Renders a crisp 3x HiDPI (96x96px = 32x32 DIP) circular warm-orange send button with centered ↑ arrow.
    /// Fills exterior corners with the exact opaque capsule surface color so WinUI's underlying
    /// Button PointerOver square background is completely occluded on hover.
    /// </summary>
    private static byte[] RenderSendCircleButton(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(SendButtonSizeDip, SendButtonSizeDip, dpiScale: 3.0f);
        canvas.Clear(GetCapsuleFillColor(isDark));

        var circleFill = ChartColor.FromHex(isDark ? "#D95D2B" : "#D45322");
        canvas.DrawCircle(new ChartPoint(16f, 16f), 15.0f, circleFill, stroke: null);

        var arrowStroke = new DiagramStrokeStyle(
            ChartColor.White,
            Width: 2.0f,
            StartCap: DiagramLineCap.Round,
            EndCap: DiagramLineCap.Round,
            LineJoin: DiagramLineJoin.Round);

        var stem = new DiagramPath()
            .MoveTo(16f, 22.0f)
            .LineTo(16f, 10.6f);
        var chevron = new DiagramPath()
            .MoveTo(11.3f, 15.0f)
            .LineTo(16f, 10.2f)
            .LineTo(20.7f, 15.0f);

        canvas.StrokePath(stem, arrowStroke);
        canvas.StrokePath(chevron, arrowStroke);
        return canvas.EncodePng();
    }

    /// <summary>
    /// Renders a crisp 3x HiDPI rounded capsule toggle pill with a minimalist vector brain glyph
    /// and localized "思考" / "Think" label.
    /// </summary>
    private static byte[] RenderThinkingPill(bool isDark, bool isZh, int widthDip, SessionThinkingMode mode)
    {
        var isActive = mode is SessionThinkingMode.On or SessionThinkingMode.AlwaysOn;
        var label = CoreStrings.ComposerThinkingLabelForLocale(isZh);

        ChartColor fill;
        ChartColor border;
        ChartColor fg;

        if (isActive)
        {
            fill = ChartColor.FromHex(isDark ? "#3B241A" : "#FFF0E8");
            border = ChartColor.FromHex(isDark ? "#E06B38" : "#D95D2B");
            fg = ChartColor.FromHex(isDark ? "#FF9B6A" : "#B84517");
        }
        else
        {
            fill = ChartColor.FromHex(isDark ? "#26262A" : "#ECECF1");
            border = ChartColor.FromHex(isDark ? "#3A3A42" : "#D3D3DC");
            fg = ChartColor.FromHex(isDark ? "#C4C4CC" : "#4A4A54");
        }

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(widthDip, ThinkingPillHeightDip, dpiScale: 3.0f);
        canvas.Clear(GetCapsuleFillColor(isDark));

        var pillRect = new ChartRect(1.0f, 1.0f, widthDip - 2.0f, ThinkingPillHeightDip - 2.0f);
        var radius = ChartCornerRadius.Uniform(15.0f);
        canvas.FillRoundedRect(pillRect, radius, fill);
        canvas.StrokeRoundedRect(pillRect, radius, new ChartStrokeStyle(border, isActive ? 1.2f : 1.0f));

        // Draw minimalist 2-lobe brain outline icon on the left side (centered around x=18, y=16)
        DrawBrainGlyph(canvas, centerX: 18.0f, centerY: 16.0f, fg);

        // Draw localized label next to the icon
        var font = new ChartFont(
            NativeDirect2DCanvas.ResolvedUiFontFamily,
            Size: isZh ? 12.8f : 12.2f,
            Bold: isActive);
        canvas.DrawText(
            label,
            x: 29.0f,
            y: 16.0f,
            font,
            fg,
            ChartTextAlign.Left,
            ChartVerticalAlign.Middle);

        return canvas.EncodePng();
    }

    private static void DrawBrainGlyph(IDiagramCanvas canvas, float centerX, float centerY, ChartColor color)
    {
        var stroke = new DiagramStrokeStyle(
            color,
            Width: 1.35f,
            StartCap: DiagramLineCap.Round,
            EndCap: DiagramLineCap.Round,
            LineJoin: DiagramLineJoin.Round);

        // Left cerebral hemisphere outline
        var leftLobe = new DiagramPath()
            .MoveTo(centerX - 0.5f, centerY - 5.4f)
            .CubicTo(centerX - 3.6f, centerY - 5.8f, centerX - 5.4f, centerY - 3.8f, centerX - 4.8f, centerY - 1.6f)
            .CubicTo(centerX - 6.6f, centerY - 0.6f, centerX - 6.6f, centerY + 2.4f, centerX - 4.6f, centerY + 3.2f)
            .CubicTo(centerX - 4.6f, centerY + 5.2f, centerX - 2.2f, centerY + 5.8f, centerX - 0.5f, centerY + 4.8f)
            .LineTo(centerX - 0.5f, centerY - 5.4f);

        // Right cerebral hemisphere outline (mirrored)
        var rightLobe = new DiagramPath()
            .MoveTo(centerX + 0.5f, centerY - 5.4f)
            .CubicTo(centerX + 3.6f, centerY - 5.8f, centerX + 5.4f, centerY - 3.8f, centerX + 4.8f, centerY - 1.6f)
            .CubicTo(centerX + 6.6f, centerY - 0.6f, centerX + 6.6f, centerY + 2.4f, centerX + 4.6f, centerY + 3.2f)
            .CubicTo(centerX + 4.6f, centerY + 5.2f, centerX + 2.2f, centerY + 5.8f, centerX + 0.5f, centerY + 4.8f)
            .LineTo(centerX + 0.5f, centerY - 5.4f);

        // Subtle inner folds on each lobe
        var leftFold = new DiagramPath()
            .MoveTo(centerX - 3.4f, centerY - 1.4f)
            .QuadTo(centerX - 2.0f, centerY - 0.4f, centerX - 2.8f, centerY + 1.4f);

        var rightFold = new DiagramPath()
            .MoveTo(centerX + 3.4f, centerY - 1.4f)
            .QuadTo(centerX + 2.0f, centerY - 0.4f, centerX + 2.8f, centerY + 1.4f);

        canvas.StrokePath(leftLobe, stroke);
        canvas.StrokePath(rightLobe, stroke);
        canvas.StrokePath(leftFold, stroke);
        canvas.StrokePath(rightFold, stroke);
    }

    private static uint LerpArgb(uint a, uint b, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        var aa = (int)((a >> 24) & 0xFF);
        var ar = (int)((a >> 16) & 0xFF);
        var ag = (int)((a >> 8) & 0xFF);
        var ab = (int)(a & 0xFF);

        var ba = (int)((b >> 24) & 0xFF);
        var br = (int)((b >> 16) & 0xFF);
        var bg = (int)((b >> 8) & 0xFF);
        var bb = (int)(b & 0xFF);

        var oa = (uint)Math.Clamp((int)Math.Round(aa + ((ba - aa) * clamped)), 0, 255);
        var or = (uint)Math.Clamp((int)Math.Round(ar + ((br - ar) * clamped)), 0, 255);
        var og = (uint)Math.Clamp((int)Math.Round(ag + ((bg - ag) * clamped)), 0, 255);
        var ob = (uint)Math.Clamp((int)Math.Round(ab + ((bb - ab) * clamped)), 0, 255);
        return (oa << 24) | (or << 16) | (og << 8) | ob;
    }

    private static byte[] EncodeRgbaPng(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream(256);
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        WriteBigEndianUInt32(ihdr[0..4], (uint)width);
        WriteBigEndianUInt32(ihdr[4..8], (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WritePngChunk(ms, "IHDR", ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Optimal, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WritePngChunk(ms, "IDAT", idatMs.ToArray());
        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        WriteBigEndianUInt32(lenBytes, (uint)data.Length);
        stream.Write(lenBytes);

        Span<byte> typeBytes = stackalloc byte[4];
        Encoding.ASCII.GetBytes(type, typeBytes);
        stream.Write(typeBytes);
        if (!data.IsEmpty)
        {
            stream.Write(data);
        }

        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        WriteBigEndianUInt32(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            crc = CrcTable[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }

            table[n] = c;
        }

        return table;
    }

    private static void WriteBigEndianUInt32(Span<byte> dst, uint value)
    {
        dst[0] = (byte)((value >> 24) & 0xFF);
        dst[1] = (byte)((value >> 16) & 0xFF);
        dst[2] = (byte)((value >> 8) & 0xFF);
        dst[3] = (byte)(value & 0xFF);
    }
}
