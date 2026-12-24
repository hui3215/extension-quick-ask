using System.Globalization;
using ExtensionQuickAsk.Core.Charts;
using Microsoft.Win32;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

/// <summary>
/// Fluent 2 Design System theme for the native Mermaid rendering engine (Spec §5.5).
/// Reads the user's Windows accent color (with Fluent blue fallback) and harmonizes
/// categorical colors with <see cref="EChartTheme"/>. Explicit <c>themeVariables</c>
/// and node <c>style</c>/<c>classDef</c> overrides win over defaults, while coarse
/// <c>theme</c> presets (<c>dark</c>/<c>forest</c>/<c>neutral</c>) are ignored.
/// </summary>
public sealed record MermaidFluentTheme(
    bool IsDark,
    ChartColor CanvasBackground,
    ChartColor SurfaceFill,
    ChartColor NodeFill,
    ChartColor NodeStroke,
    ChartColor PrimaryAccent,
    ChartColor PrimaryFill,
    ChartColor PrimaryStroke,
    ChartColor PrimaryText,
    ChartColor SecondaryFill,
    ChartColor TertiaryFill,
    ChartColor TextPrimary,
    ChartColor TextSecondary,
    ChartColor TextMuted,
    ChartColor EdgeStroke,
    ChartColor EdgeLabelFill,
    ChartColor SubgraphFill,
    ChartColor SubgraphStroke,
    ChartColor NoteFill,
    ChartColor NoteStroke,
    ChartColor ErrorFill,
    ChartColor ErrorStroke,
    ChartColor ErrorText,
    float BaseFontSize,
    float NodeCornerRadius,
    float GroupCornerRadius,
    IReadOnlyList<ChartColor> CategoricalPalette)
{
    public static ChartColor ReadSystemAccentColor(bool isDark)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            var rawObj = key?.GetValue("AccentColor");
            if (rawObj is int rawInt)
            {
                // Registry DWM AccentColor is stored as ABGR (0xAABBGGRR)
                var u = unchecked((uint)rawInt);
                var r = (byte)(u & 0xFF);
                var g = (byte)((u >> 8) & 0xFF);
                var b = (byte)((u >> 16) & 0xFF);
                if (r + g + b > 20)
                {
                    return isDark ? LightenForDarkTheme(new ChartColor(255, r, g, b)) : new ChartColor(255, r, g, b);
                }
            }
        }
        catch
        {
        }

        return isDark ? ChartColor.FromHex("#60CDFF") : ChartColor.FromHex("#0078D4");
    }

    public static MermaidFluentTheme Resolve(
        bool isDark,
        ChartColor? accentOverride = null,
        IReadOnlyDictionary<string, string>? themeVariables = null)
    {
        var accent = accentOverride ?? ReadSystemAccentColor(isDark);
        var baseTheme = isDark ? CreateDark(accent) : CreateLight(accent);
        return themeVariables is { Count: > 0 }
            ? baseTheme.WithThemeVariables(themeVariables)
            : baseTheme;
    }

    public string ComputeThemeSignature() => string.Create(
        CultureInfo.InvariantCulture,
        $"{(IsDark ? "dark" : "light")}_{PrimaryAccent.ToArgb():X8}");

    public MermaidFluentTheme WithThemeVariables(IReadOnlyDictionary<string, string> vars)
    {
        var t = this;
        if (TryParseColor(vars, "primaryColor", out var pc))
        {
            t = t with { PrimaryFill = pc, NodeFill = pc };
        }

        if (TryParseColor(vars, "primaryBorderColor", out var pb))
        {
            t = t with { PrimaryStroke = pb, NodeStroke = pb };
        }

        if (TryParseColor(vars, "primaryTextColor", out var pt))
        {
            t = t with { PrimaryText = pt, TextPrimary = pt };
        }

        if (TryParseColor(vars, "secondaryColor", out var sc))
        {
            t = t with { SecondaryFill = sc };
        }

        if (TryParseColor(vars, "tertiaryColor", out var tc))
        {
            t = t with { TertiaryFill = tc };
        }

        if (TryParseColor(vars, "lineColor", out var lc) || TryParseColor(vars, "defaultLinkColor", out lc))
        {
            t = t with { EdgeStroke = lc };
        }

        if (TryParseColor(vars, "textColor", out var txt))
        {
            t = t with { TextPrimary = txt };
        }

        if (TryParseColor(vars, "mainBkg", out var bkg))
        {
            t = t with { NodeFill = bkg };
        }

        if (TryParseColor(vars, "nodeBorder", out var nb))
        {
            t = t with { NodeStroke = nb };
        }

        if (TryParseColor(vars, "clusterBkg", out var cb))
        {
            t = t with { SubgraphFill = cb };
        }

        if (TryParseColor(vars, "clusterBorder", out var cbr))
        {
            t = t with { SubgraphStroke = cbr };
        }

        if (TryParseColor(vars, "noteBkgColor", out var noteBg))
        {
            t = t with { NoteFill = noteBg };
        }

        if (TryParseColor(vars, "noteBorderColor", out var noteBd))
        {
            t = t with { NoteStroke = noteBd };
        }

        if (vars.TryGetValue("fontSize", out var fsRaw))
        {
            var trimmed = fsRaw.Trim();
            if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[..^2].Trim();
            }

            if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var fs))
            {
                t = t with { BaseFontSize = Math.Clamp(fs, 10f, 24f) };
            }
        }

        return t;
    }

    public static bool TryParseCssColor(string? raw, out ChartColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var s = raw.Trim();
        if (s.StartsWith('#'))
        {
            var hex = s[1..];
            try
            {
                if (hex.Length == 3)
                {
                    var r = Convert.ToByte($"{hex[0]}{hex[0]}", 16);
                    var g = Convert.ToByte($"{hex[1]}{hex[1]}", 16);
                    var b = Convert.ToByte($"{hex[2]}{hex[2]}", 16);
                    color = new ChartColor(255, r, g, b);
                    return true;
                }

                if (hex.Length == 6 || hex.Length == 8)
                {
                    color = ChartColor.FromHex(s);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        if (s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && s.EndsWith(')'))
        {
            var parts = s[4..^1].Split(',');
            if (parts.Length == 3 &&
                byte.TryParse(parts[0].Trim(), out var r) &&
                byte.TryParse(parts[1].Trim(), out var g) &&
                byte.TryParse(parts[2].Trim(), out var b))
            {
                color = new ChartColor(255, r, g, b);
                return true;
            }
        }

        if (s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) && s.EndsWith(')'))
        {
            var parts = s[5..^1].Split(',');
            if (parts.Length == 4 &&
                byte.TryParse(parts[0].Trim(), out var r) &&
                byte.TryParse(parts[1].Trim(), out var g) &&
                byte.TryParse(parts[2].Trim(), out var b) &&
                float.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a))
            {
                color = new ChartColor((byte)Math.Clamp((int)Math.Round(a * 255f), 0, 255), r, g, b);
                return true;
            }
        }

        if (NamedColors.TryGetValue(s, out var namedHex))
        {
            color = ChartColor.FromHex(namedHex);
            return true;
        }

        return false;
    }

    private static bool TryParseColor(IReadOnlyDictionary<string, string> vars, string key, out ChartColor color)
    {
        color = default;
        return vars.TryGetValue(key, out var raw) && TryParseCssColor(raw, out color);
    }

    private static MermaidFluentTheme CreateDark(ChartColor accent) => new(
        IsDark: true,
        CanvasBackground: ChartColor.FromHex("#202020"),
        SurfaceFill: ChartColor.FromHex("#272727"),
        NodeFill: ChartColor.FromHex("#2D2F36"),
        NodeStroke: ChartColor.FromHex("#4B5160"),
        PrimaryAccent: accent,
        PrimaryFill: Blend(ChartColor.FromHex("#2B2F3A"), accent, 0.28f),
        PrimaryStroke: accent,
        PrimaryText: ChartColor.FromHex("#F5F7FA"),
        SecondaryFill: ChartColor.FromHex("#2A323D"),
        TertiaryFill: ChartColor.FromHex("#312C3B"),
        TextPrimary: ChartColor.FromHex("#F3F3F3"),
        TextSecondary: ChartColor.FromHex("#B3BAC4"),
        TextMuted: ChartColor.FromHex("#88909D"),
        EdgeStroke: ChartColor.FromHex("#8E96A4"),
        EdgeLabelFill: ChartColor.FromHex("#26282E"),
        SubgraphFill: new ChartColor(46, 255, 255, 255),
        SubgraphStroke: ChartColor.FromHex("#555D6E"),
        NoteFill: ChartColor.FromHex("#3A3422"),
        NoteStroke: ChartColor.FromHex("#C8A24A"),
        ErrorFill: ChartColor.FromHex("#382326"),
        ErrorStroke: ChartColor.FromHex("#F1707A"),
        ErrorText: ChartColor.FromHex("#FF99A4"),
        BaseFontSize: 12.5f,
        NodeCornerRadius: 4f,
        GroupCornerRadius: 8f,
        CategoricalPalette:
        [
            accent,
            ChartColor.FromHex("#3DD598"),
            ChartColor.FromHex("#FFB74D"),
            ChartColor.FromHex("#B388FF"),
            ChartColor.FromHex("#4DD0E1"),
            ChartColor.FromHex("#FF7597"),
            ChartColor.FromHex("#AED581"),
            ChartColor.FromHex("#FFD54F"),
            ChartColor.FromHex("#7986CB"),
            ChartColor.FromHex("#4DB6AC"),
            ChartColor.FromHex("#F06292"),
            ChartColor.FromHex("#90A4AE"),
        ]);

    private static MermaidFluentTheme CreateLight(ChartColor accent) => new(
        IsDark: false,
        CanvasBackground: ChartColor.FromHex("#FAFAFA"),
        SurfaceFill: ChartColor.FromHex("#FFFFFF"),
        NodeFill: ChartColor.FromHex("#FFFFFF"),
        NodeStroke: ChartColor.FromHex("#D0D5DD"),
        PrimaryAccent: accent,
        PrimaryFill: Blend(ChartColor.FromHex("#FFFFFF"), accent, 0.14f),
        PrimaryStroke: accent,
        PrimaryText: ChartColor.FromHex("#1A1A1A"),
        SecondaryFill: ChartColor.FromHex("#F2F6FC"),
        TertiaryFill: ChartColor.FromHex("#F5F0FA"),
        TextPrimary: ChartColor.FromHex("#1A1A1A"),
        TextSecondary: ChartColor.FromHex("#5A606A"),
        TextMuted: ChartColor.FromHex("#7C8490"),
        EdgeStroke: ChartColor.FromHex("#646D7A"),
        EdgeLabelFill: ChartColor.FromHex("#F5F6F8"),
        SubgraphFill: new ChartColor(18, 0, 0, 0),
        SubgraphStroke: ChartColor.FromHex("#B8C0CC"),
        NoteFill: ChartColor.FromHex("#FFF9E6"),
        NoteStroke: ChartColor.FromHex("#D4A72C"),
        ErrorFill: ChartColor.FromHex("#FFF5F5"),
        ErrorStroke: ChartColor.FromHex("#C42B1C"),
        ErrorText: ChartColor.FromHex("#B42318"),
        BaseFontSize: 12.5f,
        NodeCornerRadius: 4f,
        GroupCornerRadius: 8f,
        CategoricalPalette:
        [
            accent,
            ChartColor.FromHex("#10893E"),
            ChartColor.FromHex("#D97706"),
            ChartColor.FromHex("#7C3AED"),
            ChartColor.FromHex("#0284C7"),
            ChartColor.FromHex("#E11D48"),
            ChartColor.FromHex("#4D7C0F"),
            ChartColor.FromHex("#CA8A04"),
            ChartColor.FromHex("#4F46E5"),
            ChartColor.FromHex("#0D9488"),
            ChartColor.FromHex("#DB2777"),
            ChartColor.FromHex("#475569"),
        ]);

    private static ChartColor LightenForDarkTheme(ChartColor c)
    {
        var lum = (0.299f * c.R) + (0.587f * c.G) + (0.114f * c.B);
        return lum < 120f ? Blend(c, ChartColor.White, 0.35f) : c;
    }

    public static ChartColor Blend(ChartColor a, ChartColor b, float t)
    {
        var k = Math.Clamp(t, 0f, 1f);
        return new ChartColor(
            (byte)Math.Round(a.A + ((b.A - a.A) * k)),
            (byte)Math.Round(a.R + ((b.R - a.R) * k)),
            (byte)Math.Round(a.G + ((b.G - a.G) * k)),
            (byte)Math.Round(a.B + ((b.B - a.B) * k)));
    }

    private static readonly Dictionary<string, string> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["white"] = "#FFFFFF", ["black"] = "#000000", ["red"] = "#E53935", ["green"] = "#2E7D32",
        ["blue"] = "#1E88E5", ["yellow"] = "#FDD835", ["orange"] = "#FB8C00", ["purple"] = "#8E24AA",
        ["pink"] = "#EC407A", ["gray"] = "#757575", ["grey"] = "#757575", ["cyan"] = "#00ACC1",
        ["teal"] = "#00897B", ["navy"] = "#1A237E", ["gold"] = "#FFD54F", ["silver"] = "#BDBDBD",
        ["lightblue"] = "#81D4FA", ["lightgreen"] = "#A5D6A7", ["lightgray"] = "#E0E0E0",
        ["lightgrey"] = "#E0E0E0", ["darkgray"] = "#424242", ["darkgrey"] = "#424242",
        ["coral"] = "#FF7043", ["crimson"] = "#D32F2F", ["indigo"] = "#3949AB", ["violet"] = "#AB47BC",
        ["brown"] = "#6D4C41", ["olive"] = "#827717", ["lime"] = "#9CCC65", ["magenta"] = "#D81B60",
        ["transparent"] = "#00000000",
    };
}
