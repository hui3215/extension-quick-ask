using System.Text;
using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public sealed record MermaidDetectionResult(
    string CanonicalType,
    MermaidDiagramFamily Family,
    string MatchedHeaderKeyword,
    SanitizedMermaidConfig Config,
    string BodyWithoutDirectivesAndAcc,
    string? AccTitle,
    string? AccDescr);

/// <summary>
/// Detects all 35+ Mermaid v13.0.0 official diagram types (+ ZenUML + layout: elk promotion),
/// filters frontmatter / <c>%%{init}%%</c> config through <see cref="MermaidConfigWhitelist"/>,
/// and extracts <c>accTitle</c> / <c>accDescr</c> accessibility metadata (Spec §5.2 &amp; §11.4 #24).
/// </summary>
public static partial class MermaidDetector
{
    public static MermaidDetectionResult? Detect(string? rawSource)
    {
        if (string.IsNullOrWhiteSpace(rawSource))
        {
            return null;
        }

        var config = MermaidConfigWhitelist.ParseAndFilter(rawSource);
        var body = ExtractAccessibilityMetadata(config.BodyWithoutDirectives, out var accTitle, out var accDescr);

        // Find first non-empty, non-comment line
        string? firstLine = null;
        foreach (var rawLine in body.Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            firstLine = trimmed;
            break;
        }

        if (string.IsNullOrEmpty(firstLine))
        {
            return null;
        }

        var token = ExtractFirstKeyword(firstLine);
        var spec = MermaidBaselineCatalog.FindByKeyword(token);
        if (spec is null)
        {
            return null;
        }

        var canonical = spec.CanonicalType;
        var family = spec.Family;

        // Honor whitelisted layout: elk override on flowchart/graph/class/state
        if (string.Equals(config.Layout, "elk", StringComparison.OrdinalIgnoreCase) &&
            canonical == "flowchart")
        {
            canonical = "flowchart-elk";
            family = MermaidDiagramFamily.ElkLayered;
        }

        return new MermaidDetectionResult(
            CanonicalType: canonical,
            Family: family,
            MatchedHeaderKeyword: token,
            Config: config,
            BodyWithoutDirectivesAndAcc: body,
            AccTitle: accTitle,
            AccDescr: accDescr);
    }

    private static string ExtractFirstKeyword(string line)
    {
        var idx = 0;
        while (idx < line.Length && (char.IsLetterOrDigit(line[idx]) || line[idx] == '-'))
        {
            idx++;
        }

        return idx > 0 ? line[..idx] : line;
    }

    private static string ExtractAccessibilityMetadata(string body, out string? accTitle, out string? accDescr)
    {
        accTitle = null;
        accDescr = null;

        // Multi-line accDescr { ... }
        var multiMatch = AccDescrBlockRegex().Match(body);
        if (multiMatch.Success)
        {
            accDescr = multiMatch.Groups[1].Value.Trim();
            body = AccDescrBlockRegex().Replace(body, string.Empty, 1);
        }

        var lines = body.Split('\n');
        var sb = new StringBuilder(body.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("accTitle:", StringComparison.OrdinalIgnoreCase))
            {
                accTitle = trimmed["accTitle:".Length..].Trim();
                continue;
            }

            if (trimmed.StartsWith("accDescr:", StringComparison.OrdinalIgnoreCase))
            {
                accDescr = trimmed["accDescr:".Length..].Trim();
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            sb.Append(lines[i]);
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"accDescr\s*\{([\s\S]*?)\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccDescrBlockRegex();
}
