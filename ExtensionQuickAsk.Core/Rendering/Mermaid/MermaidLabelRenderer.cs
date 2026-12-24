using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public sealed record PreparedMermaidLabel(
    string PlainText,
    IReadOnlyList<DiagramTextSpan> Spans,
    float Width,
    float Height);

/// <summary>
/// Parses and measures Mermaid labels supporting <c>&lt;br/&gt;</c>, Markdown bold/italic,
/// HTML subset (<c>&lt;b&gt;</c>, <c>&lt;i&gt;</c>, <c>&lt;span&gt;</c>), <c>fa:fa-*</c> icon mapping,
/// inline <c>$$formula$$</c> Unicode conversion, and official <c>wrappingWidth</c> (200px default)
/// (Spec §5.2 &amp; §11.4 #22–#23).
/// </summary>
public static partial class MermaidLabelRenderer
{
    public const float DefaultWrappingWidth = 200f;

    private static readonly Dictionary<string, string> FontAwesomeIconMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fa-user"] = "👤", ["fa-users"] = "👥", ["fa-database"] = "🗄", ["fa-cloud"] = "☁",
        ["fa-server"] = "🖥", ["fa-check"] = "✓", ["fa-times"] = "✕", ["fa-lock"] = "🔒",
        ["fa-unlock"] = "🔓", ["fa-cog"] = "⚙", ["fa-cogs"] = "⚙", ["fa-home"] = "⌂",
        ["fa-search"] = "🔍", ["fa-file"] = "📄", ["fa-folder"] = "📁", ["fa-code"] = "</>",
        ["fa-globe"] = "🌐", ["fa-envelope"] = "✉", ["fa-warning"] = "⚠", ["fa-exclamation-triangle"] = "⚠",
        ["fa-info"] = "ℹ", ["fa-info-circle"] = "ℹ", ["fa-star"] = "★", ["fa-heart"] = "♥",
        ["fa-bolt"] = "⚡", ["fa-play"] = "▶", ["fa-stop"] = "■", ["fa-link"] = "🔗",
        ["fa-shield"] = "🛡", ["fa-car"] = "🚗", ["fa-spinner"] = "⟳", ["fa-ban"] = "⊘",
        ["fa-twitter"] = "🐦", ["fa-github"] = "🐙", ["fa-book"] = "📖", ["fa-laptop"] = "💻",
    };

    public static PreparedMermaidLabel Prepare(
        IDiagramCanvas measureCanvas,
        string? rawLabel,
        ChartFont font,
        float wrappingWidth = DefaultWrappingWidth)
    {
        var (text, spans) = ParseLabelText(rawLabel);
        if (string.IsNullOrEmpty(text))
        {
            return new PreparedMermaidLabel(string.Empty, [], 0f, font.Size * 1.25f);
        }

        var opts = new DiagramTextLayoutOptions(
            MaxWidth: Math.Max(40f, wrappingWidth),
            WordWrap: true,
            HorizontalAlign: ChartTextAlign.Center,
            VerticalAlign: ChartVerticalAlign.Middle,
            Spans: spans);

        var measured = measureCanvas.MeasureTextLayout(text, font, opts);
        return new PreparedMermaidLabel(text, spans, measured.Width, measured.Height);
    }

    public static void Draw(
        IDiagramCanvas canvas,
        PreparedMermaidLabel label,
        ChartRect bounds,
        ChartFont font,
        ChartColor color,
        ChartTextAlign horizontalAlign = ChartTextAlign.Center,
        ChartVerticalAlign verticalAlign = ChartVerticalAlign.Middle)
    {
        if (string.IsNullOrEmpty(label.PlainText))
        {
            return;
        }

        var opts = new DiagramTextLayoutOptions(
            MaxWidth: Math.Max(20f, bounds.Width),
            WordWrap: true,
            HorizontalAlign: horizontalAlign,
            VerticalAlign: verticalAlign,
            Spans: label.Spans);
        canvas.DrawTextLayout(label.PlainText, bounds, font, color, opts);
    }

    public static (string PlainText, IReadOnlyList<DiagramTextSpan> Spans) ParseLabelText(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return (string.Empty, []);
        }

        var s = raw.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
        {
            s = s[1..^1];
        }

        // Mermaid Markdown string syntax `"`...`"`
        if (s.Length >= 2 && s[0] == '`' && s[^1] == '`')
        {
            s = s[1..^1];
        }

        s = s.Replace("\\n", "\n", StringComparison.Ordinal);
        s = BrRegex().Replace(s, "\n");

        // Replace fa:fa-xxx icon tokens
        s = FaIconRegex().Replace(s, m =>
        {
            var iconName = m.Groups[1].Value;
            return FontAwesomeIconMap.TryGetValue(iconName, out var sym) ? sym : string.Empty;
        });

        // Replace inline $$formula$$ inside labels via Unicode converter
        if (s.Contains("$$", StringComparison.Ordinal))
        {
            s = LabelMathRegex().Replace(s, m =>
            {
                var expr = m.Groups[1].Value.Trim();
                return MarkdownNormalizer.TryConvertLatexToUnicode(expr, out var u) ? u : expr;
            });
        }

        s = WebUtility.HtmlDecode(s);

        // Parse bold/italic subset (<b>, <strong>, <i>, <em>, **...**, *...*) into DiagramTextSpans
        var sb = new StringBuilder(s.Length);
        var spans = new List<DiagramTextSpan>();
        var boldDepth = 0;
        var italicDepth = 0;
        var i = 0;

        while (i < s.Length)
        {
            if (s[i] == '<')
            {
                var close = s.IndexOf('>', i + 1);
                if (close > i + 1)
                {
                    var tag = s[(i + 1)..close].Trim();
                    var tagLower = tag.ToLowerInvariant();
                    if (tagLower is "b" or "strong")
                    {
                        boldDepth++;
                        i = close + 1;
                        continue;
                    }

                    if (tagLower is "/b" or "/strong")
                    {
                        boldDepth = Math.Max(0, boldDepth - 1);
                        i = close + 1;
                        continue;
                    }

                    if (tagLower is "i" or "em")
                    {
                        italicDepth++;
                        i = close + 1;
                        continue;
                    }

                    if (tagLower is "/i" or "/em")
                    {
                        italicDepth = Math.Max(0, italicDepth - 1);
                        i = close + 1;
                        continue;
                    }

                    if (tagLower.StartsWith("span", StringComparison.Ordinal) || tagLower == "/span")
                    {
                        i = close + 1;
                        continue;
                    }
                }
            }

            if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '*')
            {
                var end = s.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    var inner = s[(i + 2)..end];
                    var startPos = sb.Length;
                    sb.Append(inner);
                    spans.Add(new DiagramTextSpan(startPos, inner.Length, Bold: true, Italic: italicDepth > 0));
                    i = end + 2;
                    continue;
                }
            }

            var runStart = sb.Length;
            sb.Append(s[i]);
            if (boldDepth > 0 || italicDepth > 0)
            {
                spans.Add(new DiagramTextSpan(runStart, 1, Bold: boldDepth > 0, Italic: italicDepth > 0));
            }

            i++;
        }

        return (sb.ToString().Trim(), CoalesceSpans(spans));
    }

    private static List<DiagramTextSpan> CoalesceSpans(List<DiagramTextSpan> raw)
    {
        if (raw.Count <= 1)
        {
            return raw;
        }

        var merged = new List<DiagramTextSpan>(raw.Count) { raw[0] };
        for (var i = 1; i < raw.Count; i++)
        {
            var prev = merged[^1];
            var cur = raw[i];
            if (prev.StartIndex + prev.Length == cur.StartIndex &&
                prev.Bold == cur.Bold &&
                prev.Italic == cur.Italic &&
                prev.Color == cur.Color)
            {
                merged[^1] = prev with { Length = prev.Length + cur.Length };
            }
            else
            {
                merged.Add(cur);
            }
        }

        return merged;
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BrRegex();

    [GeneratedRegex(@"\b(?:fa[srb]?):([A-Za-z0-9\-]+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FaIconRegex();

    [GeneratedRegex(@"\$\$([^$]+)\$\$", RegexOptions.CultureInvariant)]
    private static partial Regex LabelMathRegex();
}
