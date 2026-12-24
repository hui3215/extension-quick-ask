using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;

namespace ExtensionQuickAsk.Core.Rendering.CodeBlocks;

public sealed record VitePressAssetPalette(
    bool IsDark,
    string TransparentUri,
    string BorderUri,
    string BodyFillUri,
    string BodyFillUnderEmphasisUri,
    string HeaderFillUri,
    string HeaderFillUnderEmphasisUri,
    string HighlightBandUri,
    string DiffAddBandUri,
    string DiffRemoveBandUri,
    string WarningBandUri,
    string ErrorBandUri,
    string BrandGreenUri,
    string AccentBarHighlightUri,
    string AccentBarAddUri,
    string AccentBarRemoveUri,
    string AccentBarWarningUri,
    string AccentBarErrorUri,
    string TopLeftBodyCornerUri,
    string TopRightBodyCornerUri,
    string TopLeftHeaderCornerUri,
    string TopRightHeaderCornerUri,
    string BottomLeftBodyCornerUri,
    string BottomRightBodyCornerUri,
    string Shadow1Uri,
    string Shadow2Uri,
    string Shadow3Uri,
    string Shadow4Uri,
    string CopyButtonUri);

/// <summary>
/// Pure-managed (.NET <see cref="ZLibStream"/>) zero-Direct2D, zero-WIC micro-PNG asset generator
/// for 1:1 native Adaptive Card VitePress Mac chrome: 1x1 theme color swatches, 8px anti-aliased
/// 9-slice rounded corners, VitePress copy button badge, and 16x16 colorful tool/filetype icons.
/// Assets are materialized once to local disk (~6 KB total) and served via synchronous <c>file:///</c>
/// URIs so WinUI 3 <c>AdaptiveCards</c> <c>TileControl</c> and <c>Image</c> render immediately on all
/// Command Palette versions without async data-URI bugs.
/// </summary>
public sealed class VitePressNativeAssetStore
{
    private const string AssetVersion = "vp_native_v3";

    private static readonly Lazy<VitePressNativeAssetStore> SharedDefault = new(
        () => new VitePressNativeAssetStore(Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_VpNativeAssets")));

    private static readonly uint[] CrcTable = BuildCrcTable();

    private readonly string _rootDirectory;
    private readonly ConcurrentDictionary<string, string> _uriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _writeLock = new();

    public VitePressNativeAssetStore(string cacheDirectory)
    {
        var baseDir = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_VpNativeAssets")
            : cacheDirectory;
        _rootDirectory = Path.Combine(baseDir, AssetVersion);
        Directory.CreateDirectory(_rootDirectory);
    }

    public static VitePressNativeAssetStore Default => SharedDefault.Value;

    public string RootDirectory => _rootDirectory;

    public VitePressAssetPalette GetPalette(bool isDark)
    {
        if (isDark)
        {
            const uint border = 0xFF2E2E32;
            const uint body = 0xFF161618;
            // Under emphasis (#09FFFFFF on CmdPal 0.13 / #0DFFFFFF on main), #0E0E10 composites to ~#161618
            const uint bodyUnderEmp = 0xFF0E0E10;
            const uint header = 0xFF1E1E22;
            const uint headerUnderEmp = 0xFF16161A;

            return new VitePressAssetPalette(
                IsDark: true,
                TransparentUri: GetOrCreateSolidSwatch("transparent", 0x00000000),
                BorderUri: GetOrCreateSolidSwatch("bdr_d", border),
                BodyFillUri: GetOrCreateSolidSwatch("body_d", body),
                BodyFillUnderEmphasisUri: GetOrCreateSolidSwatch("body_emp_d", bodyUnderEmp),
                HeaderFillUri: GetOrCreateSolidSwatch("hdr_d", header),
                HeaderFillUnderEmphasisUri: GetOrCreateSolidSwatch("hdr_emp_d", headerUnderEmp),
                HighlightBandUri: GetOrCreateSolidSwatch("hl_d", 0xFF23252C),
                DiffAddBandUri: GetOrCreateSolidSwatch("add_d", 0xFF132C24),
                DiffRemoveBandUri: GetOrCreateSolidSwatch("rem_d", 0xFF321920),
                WarningBandUri: GetOrCreateSolidSwatch("warn_d", 0xFF302715),
                ErrorBandUri: GetOrCreateSolidSwatch("err_d", 0xFF38181F),
                BrandGreenUri: GetOrCreateSolidSwatch("brand_green", 0xFF10B981),
                AccentBarHighlightUri: GetOrCreateSolidSwatch("bar_hl_d", 0xFF64748B),
                AccentBarAddUri: GetOrCreateSolidSwatch("bar_add_d", 0xFF3DD68C),
                AccentBarRemoveUri: GetOrCreateSolidSwatch("bar_rem_d", 0xFFF97583),
                AccentBarWarningUri: GetOrCreateSolidSwatch("bar_warn_d", 0xFFF59E0B),
                AccentBarErrorUri: GetOrCreateSolidSwatch("bar_err_d", 0xFFF87171),
                TopLeftBodyCornerUri: GetOrCreateCornerCap("tl_body_d", CornerPosition.TopLeft, body, border),
                TopRightBodyCornerUri: GetOrCreateCornerCap("tr_body_d", CornerPosition.TopRight, body, border),
                TopLeftHeaderCornerUri: GetOrCreateCornerCap("tl_hdr_d", CornerPosition.TopLeft, header, border),
                TopRightHeaderCornerUri: GetOrCreateCornerCap("tr_hdr_d", CornerPosition.TopRight, header, border),
                BottomLeftBodyCornerUri: GetOrCreateCornerCap("bl_body_d", CornerPosition.BottomLeft, body, border),
                BottomRightBodyCornerUri: GetOrCreateCornerCap("br_body_d", CornerPosition.BottomRight, body, border),
                Shadow1Uri: GetOrCreateSolidSwatch("sh1_d", 0x48000000),
                Shadow2Uri: GetOrCreateSolidSwatch("sh2_d", 0x2A000000),
                Shadow3Uri: GetOrCreateSolidSwatch("sh3_d", 0x16000000),
                Shadow4Uri: GetOrCreateSolidSwatch("sh4_d", 0x08000000),
                CopyButtonUri: GetOrCreateCopyButtonIcon("copy_btn_d", isDark: true));
        }

        {
            const uint border = 0xFFE2E2E3;
            const uint body = 0xFFF6F6F7;
            // Under Light emphasis (#80F6F6F6 on CmdPal 0.13), #F6F6F7 composites seamlessly to #F6F6F7
            const uint bodyUnderEmp = 0xFFF6F6F7;
            const uint header = 0xFFEFEFF1;
            const uint headerUnderEmp = 0xFFEFEFF1;

            return new VitePressAssetPalette(
                IsDark: false,
                TransparentUri: GetOrCreateSolidSwatch("transparent", 0x00000000),
                BorderUri: GetOrCreateSolidSwatch("bdr_l", border),
                BodyFillUri: GetOrCreateSolidSwatch("body_l", body),
                BodyFillUnderEmphasisUri: GetOrCreateSolidSwatch("body_emp_l", bodyUnderEmp),
                HeaderFillUri: GetOrCreateSolidSwatch("hdr_l", header),
                HeaderFillUnderEmphasisUri: GetOrCreateSolidSwatch("hdr_emp_l", headerUnderEmp),
                HighlightBandUri: GetOrCreateSolidSwatch("hl_l", 0xFFE6E9F0),
                DiffAddBandUri: GetOrCreateSolidSwatch("add_l", 0xFFDBF4E6),
                DiffRemoveBandUri: GetOrCreateSolidSwatch("rem_l", 0xFFFCE4E8),
                WarningBandUri: GetOrCreateSolidSwatch("warn_l", 0xFFFEF3D1),
                ErrorBandUri: GetOrCreateSolidSwatch("err_l", 0xFFFDE2E4),
                BrandGreenUri: GetOrCreateSolidSwatch("brand_green", 0xFF10B981),
                AccentBarHighlightUri: GetOrCreateSolidSwatch("bar_hl_l", 0xFF64748B),
                AccentBarAddUri: GetOrCreateSolidSwatch("bar_add_l", 0xFF18794E),
                AccentBarRemoveUri: GetOrCreateSolidSwatch("bar_rem_l", 0xFFB34E52),
                AccentBarWarningUri: GetOrCreateSolidSwatch("bar_warn_l", 0xFFB45309),
                AccentBarErrorUri: GetOrCreateSolidSwatch("bar_err_l", 0xFFDC2626),
                TopLeftBodyCornerUri: GetOrCreateCornerCap("tl_body_l", CornerPosition.TopLeft, body, border),
                TopRightBodyCornerUri: GetOrCreateCornerCap("tr_body_l", CornerPosition.TopRight, body, border),
                TopLeftHeaderCornerUri: GetOrCreateCornerCap("tl_hdr_l", CornerPosition.TopLeft, header, border),
                TopRightHeaderCornerUri: GetOrCreateCornerCap("tr_hdr_l", CornerPosition.TopRight, header, border),
                BottomLeftBodyCornerUri: GetOrCreateCornerCap("bl_body_l", CornerPosition.BottomLeft, body, border),
                BottomRightBodyCornerUri: GetOrCreateCornerCap("br_body_l", CornerPosition.BottomRight, body, border),
                Shadow1Uri: GetOrCreateSolidSwatch("sh1_l", 0x1E000000),
                Shadow2Uri: GetOrCreateSolidSwatch("sh2_l", 0x12000000),
                Shadow3Uri: GetOrCreateSolidSwatch("sh3_l", 0x0A000000),
                Shadow4Uri: GetOrCreateSolidSwatch("sh4_l", 0x04000000),
                CopyButtonUri: GetOrCreateCopyButtonIcon("copy_btn_l", isDark: false));
        }
    }

    public string GetFileIconUri(string? iconKey)
    {
        var normalized = NormalizeIconKey(iconKey);
        return GetOrCreateAsset($"ico_{normalized}", () => RenderFileTypeIcon(normalized));
    }

    private string GetOrCreateSolidSwatch(string name, uint argb) =>
        GetOrCreateAsset(name, () =>
        {
            var buf = new PixelBuffer(1, 1);
            buf.SetPixel(0, 0, argb);
            return EncodeRgbaPng(buf);
        });

    private string GetOrCreateCornerCap(string name, CornerPosition pos, uint fillArgb, uint borderArgb) =>
        GetOrCreateAsset(name, () => RenderCornerCap(pos, fillArgb, borderArgb));

    private string GetOrCreateCopyButtonIcon(string name, bool isDark) =>
        GetOrCreateAsset(name, () => RenderCopyButton(isDark));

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

    private enum CornerPosition
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    /// <summary>
    /// Renders a 4x HiDPI (40x40px = 10x10 DIP) anti-aliased 8px-radius rounded corner cap
    /// with a 1 DIP (4px) border stroke so 9-slice frames stay optically vector-sharp on 100%-300% DPI displays.
    /// </summary>
    private static byte[] RenderCornerCap(CornerPosition pos, uint fillArgb, uint borderArgb)
    {
        const int size = 40; // 10 DIP @ 4x
        const float outerRadius = 32.0f; // 8 DIP @ 4x
        const float borderThickness = 4.0f; // 1 DIP @ 4x

        // Circle center for each corner
        var cx = pos is CornerPosition.TopLeft or CornerPosition.BottomLeft ? outerRadius : (size - outerRadius);
        var cy = pos is CornerPosition.TopLeft or CornerPosition.TopRight ? outerRadius : (size - outerRadius);

        var buf = new PixelBuffer(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;

                var inArcX = pos is CornerPosition.TopLeft or CornerPosition.BottomLeft ? px < cx : px > cx;
                var inArcY = pos is CornerPosition.TopLeft or CornerPosition.TopRight ? py < cy : py > cy;

                float distFromOuterEdge;
                if (inArcX && inArcY)
                {
                    var dx = px - cx;
                    var dy = py - cy;
                    distFromOuterEdge = outerRadius - MathF.Sqrt((dx * dx) + (dy * dy));
                }
                else if (inArcX)
                {
                    distFromOuterEdge = pos is CornerPosition.TopLeft or CornerPosition.BottomLeft ? px : (size - px);
                }
                else if (inArcY)
                {
                    distFromOuterEdge = pos is CornerPosition.TopLeft or CornerPosition.TopRight ? py : (size - py);
                }
                else
                {
                    distFromOuterEdge = 100f;
                }

                if (distFromOuterEdge <= -0.5f)
                {
                    continue; // transparent exterior
                }

                var outerCov = Math.Clamp(distFromOuterEdge + 0.5f, 0f, 1f);
                var innerCov = Math.Clamp(distFromOuterEdge - borderThickness + 0.5f, 0f, 1f);

                // Blend interior fill over border stroke, then modulate by outer anti-alias coverage
                var rgb = LerpArgb(borderArgb, fillArgb, innerCov);
                var finalAlpha = (byte)Math.Clamp((int)Math.Round(outerCov * 255f), 0, 255);
                buf.SetPixel(x, y, ((uint)finalAlpha << 24) | (rgb & 0x00FFFFFF));
            }
        }

        return EncodeRgbaPng(buf);
    }

    /// <summary>
    /// Renders a 2x HiDPI (56x56px = 28x28 DIP) VitePress-style subtle rounded copy icon button.
    /// </summary>
    private static byte[] RenderCopyButton(bool isDark)
    {
        const int size = 56;
        var buf = new PixelBuffer(size, size);
        var bg = isDark ? 0xFF202127u : 0xFFFFFFFFu;
        var bdr = isDark ? 0xFF3C3F44u : 0xFFD8D8DCu;
        var fg = isDark ? 0xFFA1A1AAu : 0xFF6B7280u;

        buf.FillRoundedRect(2f, 2f, size - 4f, size - 4f, 10f, bg);
        buf.StrokeRoundedRect(2f, 2f, size - 4f, size - 4f, 10f, 2f, bdr);

        // Back clipboard sheet (top-left offset)
        buf.StrokeRoundedRect(16f, 14f, 18f, 22f, 3.5f, 2.5f, fg);
        // Front clipboard sheet (opaque fill mask + crisp outline)
        buf.FillRoundedRect(22f, 20f, 18f, 22f, 3.5f, bg);
        buf.StrokeRoundedRect(22f, 20f, 18f, 22f, 3.5f, 2.5f, fg);

        return EncodeRgbaPng(buf);
    }

    private static string NormalizeIconKey(string? raw) => (raw ?? "file").Trim().ToLowerInvariant() switch
    {
        "pnpm" => "pnpm",
        "yarn" => "yarn",
        "npm" => "npm",
        "bun" => "bun",
        "ts" => "ts",
        "js" => "js",
        "css" => "css",
        "html" => "html",
        "vue" => "vue",
        "cs" => "cs",
        "py" => "py",
        "rs" => "rs",
        "go" => "go",
        "java" => "java",
        "json" => "json",
        "yaml" => "yaml",
        "md" => "md",
        "sql" => "sql",
        "docker" => "docker",
        "cmd" => "cmd",
        _ => "file",
    };

    /// <summary>
    /// Renders crisp 2x HiDPI (32x32px = 16x16 DIP) VitePress tool/filetype vector-style icons
    /// purely in managed code with zero Direct2D dependency.
    /// </summary>
    private static byte[] RenderFileTypeIcon(string key)
    {
        const int s = 32;
        var buf = new PixelBuffer(s, s);

        switch (key)
        {
            case "pnpm":
                // Iconic pnpm 3x3 grid blocks (4 amber + 3 slate)
                buf.FillRoundedRect(2f, 2f, 8f, 8f, 1.5f, 0xFFF9AD00);
                buf.FillRoundedRect(12f, 2f, 8f, 8f, 1.5f, 0xFFF9AD00);
                buf.FillRoundedRect(22f, 2f, 8f, 8f, 1.5f, 0xFFF9AD00);
                buf.FillRoundedRect(22f, 12f, 8f, 8f, 1.5f, 0xFFF9AD00);
                buf.FillRoundedRect(12f, 12f, 8f, 8f, 1.5f, 0xFF6B7280);
                buf.FillRoundedRect(2f, 22f, 8f, 8f, 1.5f, 0xFF6B7280);
                buf.FillRoundedRect(12f, 22f, 8f, 8f, 1.5f, 0xFF6B7280);
                buf.FillRoundedRect(22f, 22f, 8f, 8f, 1.5f, 0xFF6B7280);
                break;

            case "yarn":
                buf.FillCircle(16f, 16f, 14f, 0xFF2C8EBB);
                buf.DrawGlyphText("Y", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "npm":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 4f, 0xFFCB3837);
                buf.DrawGlyphText("N", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "bun":
                buf.FillCircle(16f, 17f, 13f, 0xFFFBF0DF);
                buf.FillCircle(11.5f, 16f, 2f, 0xFF1F2937);
                buf.FillCircle(20.5f, 16f, 2f, 0xFF1F2937);
                buf.FillCircle(16f, 19.5f, 1.6f, 0xFFF472B6);
                break;

            case "ts":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF3178C6);
                buf.DrawGlyphText("TS", 16f, 17f, 2, 0xFFFFFFFF);
                break;

            case "js":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFFF7DF1E);
                buf.DrawGlyphText("JS", 16f, 17f, 2, 0xFF1F2328);
                break;

            case "css":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF663399);
                buf.DrawGlyphText("CSS", 16f, 16f, 1, 0xFFFFFFFF);
                break;

            case "html":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFFE34F26);
                buf.DrawGlyphText("<>", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "vue":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF35495E);
                buf.DrawGlyphText("V", 16f, 16f, 2, 0xFF41B883);
                break;

            case "cs":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF512BD4);
                buf.DrawGlyphText("C#", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "java":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFFE76F00);
                buf.DrawGlyphText("J", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "py":
                buf.FillRoundedRect(2f, 2f, 28f, 14f, 5f, 0xFF3776AB);
                buf.FillRoundedRect(2f, 16f, 28f, 14f, 5f, 0xFFFFD43B);
                buf.DrawGlyphText("PY", 16f, 16f, 2, 0xFF111827);
                break;

            case "rs":
                buf.FillCircle(16f, 16f, 14f, 0xFFDEA584);
                buf.DrawGlyphText("RS", 16f, 16f, 2, 0xFF1F2328);
                break;

            case "go":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF00ADD8);
                buf.DrawGlyphText("GO", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "json":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFFF59E0B);
                buf.DrawGlyphText("{}", 16f, 16f, 2, 0xFF1F2328);
                break;

            case "yaml":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFFCB171E);
                buf.DrawGlyphText("Y", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "md":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF3B82F6);
                buf.DrawGlyphText("MD", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "sql":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF0EA5E9);
                buf.DrawGlyphText("DB", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "docker":
                buf.FillRoundedRect(2f, 2f, 28f, 28f, 5f, 0xFF2496ED);
                buf.DrawGlyphText("DK", 16f, 16f, 2, 0xFFFFFFFF);
                break;

            case "cmd":
                buf.FillRoundedRect(2f, 3f, 28f, 26f, 5f, 0xFF1E293B);
                buf.StrokeRoundedRect(2f, 3f, 28f, 26f, 5f, 2f, 0xFF475569);
                buf.DrawGlyphText(">_", 16f, 16f, 2, 0xFF3DD68C);
                break;

            default:
                buf.FillRoundedRect(5f, 2f, 22f, 28f, 4f, 0xFF64748B);
                buf.FillRoundedRect(9f, 10f, 14f, 2.5f, 1f, 0xFFE2E8F0);
                buf.FillRoundedRect(9f, 16f, 14f, 2.5f, 1f, 0xFFE2E8F0);
                buf.FillRoundedRect(9f, 22f, 9f, 2.5f, 1f, 0xFFE2E8F0);
                break;
        }

        return EncodeRgbaPng(buf);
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

    private sealed class PixelBuffer
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgba { get; }

        public PixelBuffer(int width, int height)
        {
            Width = width;
            Height = height;
            Rgba = new byte[width * height * 4];
        }

        public void SetPixel(int x, int y, uint argb)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            {
                return;
            }

            var idx = ((y * Width) + x) * 4;
            Rgba[idx] = (byte)((argb >> 16) & 0xFF);
            Rgba[idx + 1] = (byte)((argb >> 8) & 0xFF);
            Rgba[idx + 2] = (byte)(argb & 0xFF);
            Rgba[idx + 3] = (byte)((argb >> 24) & 0xFF);
        }

        public void BlendPixel(int x, int y, uint argb, float coverage = 1f)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || coverage <= 0f)
            {
                return;
            }

            var sa = (((argb >> 24) & 0xFF) / 255f) * Math.Clamp(coverage, 0f, 1f);
            if (sa <= 0f)
            {
                return;
            }

            var sr = (byte)((argb >> 16) & 0xFF);
            var sg = (byte)((argb >> 8) & 0xFF);
            var sb = (byte)(argb & 0xFF);

            var idx = ((y * Width) + x) * 4;
            var da = Rgba[idx + 3] / 255f;
            var outA = sa + (da * (1f - sa));
            if (outA <= 0f)
            {
                return;
            }

            Rgba[idx] = (byte)Math.Clamp((int)Math.Round(((sr * sa) + (Rgba[idx] * da * (1f - sa))) / outA), 0, 255);
            Rgba[idx + 1] = (byte)Math.Clamp((int)Math.Round(((sg * sa) + (Rgba[idx + 1] * da * (1f - sa))) / outA), 0, 255);
            Rgba[idx + 2] = (byte)Math.Clamp((int)Math.Round(((sb * sa) + (Rgba[idx + 2] * da * (1f - sa))) / outA), 0, 255);
            Rgba[idx + 3] = (byte)Math.Clamp((int)Math.Round(outA * 255f), 0, 255);
        }

        public void FillCircle(float cx, float cy, float radius, uint argb)
        {
            var x0 = Math.Max(0, (int)MathF.Floor(cx - radius - 1f));
            var x1 = Math.Min(Width - 1, (int)MathF.Ceiling(cx + radius + 1f));
            var y0 = Math.Max(0, (int)MathF.Floor(cy - radius - 1f));
            var y1 = Math.Min(Height - 1, (int)MathF.Ceiling(cy + radius + 1f));

            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var dx = (x + 0.5f) - cx;
                    var dy = (y + 0.5f) - cy;
                    var sdf = radius - MathF.Sqrt((dx * dx) + (dy * dy));
                    if (sdf > -0.5f)
                    {
                        BlendPixel(x, y, argb, Math.Clamp(sdf + 0.5f, 0f, 1f));
                    }
                }
            }
        }

        public void FillRoundedRect(float rx, float ry, float rw, float rh, float radius, uint argb)
        {
            var halfW = rw * 0.5f;
            var halfH = rh * 0.5f;
            var cx = rx + halfW;
            var cy = ry + halfH;
            var r = Math.Min(radius, Math.Min(halfW, halfH));
            var x0 = Math.Max(0, (int)MathF.Floor(rx - 1f));
            var x1 = Math.Min(Width - 1, (int)MathF.Ceiling(rx + rw + 1f));
            var y0 = Math.Max(0, (int)MathF.Floor(ry - 1f));
            var y1 = Math.Min(Height - 1, (int)MathF.Ceiling(ry + rh + 1f));

            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var sdf = -RoundedBoxSdf((x + 0.5f) - cx, (y + 0.5f) - cy, halfW, halfH, r);
                    if (sdf > -0.5f)
                    {
                        BlendPixel(x, y, argb, Math.Clamp(sdf + 0.5f, 0f, 1f));
                    }
                }
            }
        }

        public void StrokeRoundedRect(float rx, float ry, float rw, float rh, float radius, float thickness, uint argb)
        {
            var halfW = rw * 0.5f;
            var halfH = rh * 0.5f;
            var cx = rx + halfW;
            var cy = ry + halfH;
            var r = Math.Min(radius, Math.Min(halfW, halfH));
            var x0 = Math.Max(0, (int)MathF.Floor(rx - thickness - 1f));
            var x1 = Math.Min(Width - 1, (int)MathF.Ceiling(rx + rw + thickness + 1f));
            var y0 = Math.Max(0, (int)MathF.Floor(ry - thickness - 1f));
            var y1 = Math.Min(Height - 1, (int)MathF.Ceiling(ry + rh + thickness + 1f));

            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var d = RoundedBoxSdf((x + 0.5f) - cx, (y + 0.5f) - cy, halfW, halfH, r);
                    // Ring band from d in [-thickness, 0]
                    var distFromRing = Math.Max(d, -(d + thickness));
                    var cov = Math.Clamp(0.5f - distFromRing, 0f, 1f);
                    if (cov > 0f)
                    {
                        BlendPixel(x, y, argb, cov);
                    }
                }
            }
        }

        public void DrawGlyphText(string text, float centerX, float centerY, int scale, uint argb)
        {
            const int glyphW = 5;
            const int glyphH = 7;
            var spacing = scale;
            var totalW = (text.Length * glyphW * scale) + (Math.Max(0, text.Length - 1) * spacing);
            var startX = (int)Math.Round(centerX - (totalW * 0.5f));
            var startY = (int)Math.Round(centerY - (glyphH * scale * 0.5f));

            for (var i = 0; i < text.Length; i++)
            {
                var rows = Get5x7Glyph(text[i]);
                var gx = startX + (i * ((glyphW * scale) + spacing));
                for (var r = 0; r < glyphH; r++)
                {
                    var mask = rows[r];
                    for (var c = 0; c < glyphW; c++)
                    {
                        if ((mask & (1 << (glyphW - 1 - c))) == 0)
                        {
                            continue;
                        }

                        for (var sy = 0; sy < scale; sy++)
                        {
                            for (var sx = 0; sx < scale; sx++)
                            {
                                BlendPixel(gx + (c * scale) + sx, startY + (r * scale) + sy, argb);
                            }
                        }
                    }
                }
            }
        }

        private static float RoundedBoxSdf(float px, float py, float bx, float by, float r)
        {
            var qx = MathF.Abs(px) - bx + r;
            var qy = MathF.Abs(py) - by + r;
            var outside = MathF.Sqrt((MathF.Max(qx, 0f) * MathF.Max(qx, 0f)) + (MathF.Max(qy, 0f) * MathF.Max(qy, 0f)));
            var inside = MathF.Min(MathF.Max(qx, qy), 0f);
            return outside + inside - r;
        }
    }

    private static byte[] Get5x7Glyph(char ch) => char.ToUpperInvariant(ch) switch
    {
        'B' => [0b11110, 0b10001, 0b10001, 0b11110, 0b10001, 0b10001, 0b11110],
        'C' => [0b01110, 0b10001, 0b10000, 0b10000, 0b10000, 0b10001, 0b01110],
        'D' => [0b11100, 0b10010, 0b10001, 0b10001, 0b10001, 0b10010, 0b11100],
        'G' => [0b01110, 0b10001, 0b10000, 0b10111, 0b10001, 0b10001, 0b01110],
        'J' => [0b00111, 0b00010, 0b00010, 0b00010, 0b10010, 0b10010, 0b01100],
        'K' => [0b10001, 0b10010, 0b10100, 0b11000, 0b10100, 0b10010, 0b10001],
        'M' => [0b10001, 0b11011, 0b10101, 0b10101, 0b10001, 0b10001, 0b10001],
        'N' => [0b10001, 0b11001, 0b10101, 0b10011, 0b10001, 0b10001, 0b10001],
        'O' => [0b01110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110],
        'P' => [0b11110, 0b10001, 0b10001, 0b11110, 0b10000, 0b10000, 0b10000],
        'R' => [0b11110, 0b10001, 0b10001, 0b11110, 0b10100, 0b10010, 0b10001],
        'S' => [0b01111, 0b10000, 0b10000, 0b01110, 0b00001, 0b00001, 0b11110],
        'T' => [0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100],
        'V' => [0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01010, 0b00100],
        'Y' => [0b10001, 0b10001, 0b01010, 0b00100, 0b00100, 0b00100, 0b00100],
        '#' => [0b01010, 0b01010, 0b11111, 0b01010, 0b11111, 0b01010, 0b01010],
        '<' => [0b00010, 0b00100, 0b01000, 0b10000, 0b01000, 0b00100, 0b00010],
        '>' => [0b01000, 0b00100, 0b00010, 0b00001, 0b00010, 0b00100, 0b01000],
        '_' => [0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b11111],
        '{' => [0b00110, 0b01000, 0b01000, 0b10000, 0b01000, 0b01000, 0b00110],
        '}' => [0b01100, 0b00010, 0b00010, 0b00001, 0b00010, 0b00010, 0b01100],
        _ => [0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000, 0b00000],
    };

    private static byte[] EncodeRgbaPng(PixelBuffer buf)
    {
        using var ms = new MemoryStream(256);
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR: width, height, 8-bit depth, RGBA (6), deflate (0), filter (0), non-interlaced (0)
        Span<byte> ihdr = stackalloc byte[13];
        WriteBigEndianInt32(ihdr[0..4], buf.Width);
        WriteBigEndianInt32(ihdr[4..8], buf.Height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WritePngChunk(ms, "IHDR", ihdr);

        // IDAT: ZLib-compressed scanlines (filter byte 0 per row)
        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Optimal, leaveOpen: true))
        {
            var stride = buf.Width * 4;
            for (var y = 0; y < buf.Height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(buf.Rgba, y * stride, stride);
            }
        }

        WritePngChunk(ms, "IDAT", idatMs.ToArray());
        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        WriteBigEndianInt32(lenBytes, data.Length);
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

    private static void WriteBigEndianInt32(Span<byte> dst, int value) =>
        WriteBigEndianUInt32(dst, unchecked((uint)value));

    private static void WriteBigEndianUInt32(Span<byte> dst, uint value)
    {
        dst[0] = (byte)((value >> 24) & 0xFF);
        dst[1] = (byte)((value >> 16) & 0xFF);
        dst[2] = (byte)((value >> 8) & 0xFF);
        dst[3] = (byte)(value & 0xFF);
    }
}
