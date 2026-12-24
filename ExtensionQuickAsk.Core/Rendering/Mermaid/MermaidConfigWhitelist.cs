using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Catalog;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public sealed record IgnoredMermaidConfigEntry(string Path, string Reason);

public sealed record SanitizedMermaidConfig(
    string? Title,
    string Layout,
    string Look,
    IReadOnlyDictionary<string, string> ThemeVariables,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, object>> DiagramOptions,
    IReadOnlyList<IgnoredMermaidConfigEntry> IgnoredEntries,
    string BodyWithoutDirectives)
{
    public const int HardMaxTextSize = 50_000;
    public const int HardMaxEdges = 500;
    public const int MaxDirectiveBytes = 4 * 1024;
    public const int MaxNestingDepth = 4;

    public static SanitizedMermaidConfig Empty { get; } = Default(string.Empty);

    public static SanitizedMermaidConfig Default(string body) => new(
        Title: null,
        Layout: "dagre",
        Look: "classic",
        ThemeVariables: new Dictionary<string, string>(StringComparer.Ordinal),
        DiagramOptions: new Dictionary<string, IReadOnlyDictionary<string, object>>(StringComparer.Ordinal),
        IgnoredEntries: [],
        BodyWithoutDirectives: body);
}

/// <summary>
/// Data-driven whitelist parser and validator for Mermaid YAML frontmatter and
/// <c>%%{init: ...}%%</c> / <c>%%{initialize: ...}%%</c> directives (Spec 12.5).
/// Only pure visual options are accepted; security, script, font, CSS, and theme overrides are stripped silently.
/// </summary>
public static partial class MermaidConfigWhitelist
{
    private static readonly HashSet<string> DeniedTopLevelKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "securityLevel",
        "htmlLabels",
        "startOnLoad",
        "secure",
        "maxTextSize",
        "maxEdges",
        "dompurifyConfig",
        "fontFamily",
        "themeCSS",
        "arrowMarkerAbsolute",
        "deterministicIds",
        "deterministicIDSeed",
        "theme",
        "logLevel",
        "suppressErrorRendering",
        "markdownAutoWrap",
    };

    private static readonly HashSet<string> AllowedColorThemeVariables = new(StringComparer.Ordinal)
    {
        "primaryColor",
        "primaryTextColor",
        "primaryBorderColor",
        "secondaryColor",
        "secondaryTextColor",
        "secondaryBorderColor",
        "tertiaryColor",
        "tertiaryTextColor",
        "tertiaryBorderColor",
        "lineColor",
        "textColor",
        "mainBkg",
        "nodeBorder",
        "clusterBkg",
        "clusterBorder",
        "defaultLinkColor",
        "titleColor",
        "edgeLabelBackground",
        "actorBkg",
        "actorBorder",
        "actorTextColor",
        "actorLineColor",
        "signalColor",
        "signalTextColor",
        "labelBoxBkgColor",
        "labelBoxBorderColor",
        "labelTextColor",
        "loopTextColor",
        "noteBkgColor",
        "noteBorderColor",
        "noteTextColor",
        "activationBorderColor",
        "activationBkgColor",
        "sectionBkgColor",
        "altSectionBkgColor",
        "gridColor",
        "doneTaskBkgColor",
        "activeTaskBkgColor",
        "critBkgColor",
        "pie1", "pie2", "pie3", "pie4", "pie5", "pie6",
        "pie7", "pie8", "pie9", "pie10", "pie11", "pie12",
        "git0", "git1", "git2", "git3", "git4", "git5", "git6", "git7",
        "cScale0", "cScale1", "cScale2", "cScale3", "cScale4", "cScale5",
    };

    private static readonly HashSet<string> NamedCssColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "transparent", "black", "white", "red", "green", "blue", "yellow", "orange", "purple",
        "pink", "gray", "grey", "silver", "maroon", "olive", "lime", "aqua", "teal", "navy",
        "fuchsia", "cyan", "magenta", "gold", "coral", "crimson", "indigo", "ivory", "khaki",
        "lavender", "linen", "mintcream", "moccasin", "oldlace", "orchid", "peru", "plum",
        "salmon", "sienna", "skyblue", "slateblue", "slategray", "slategrey", "snow", "steelblue",
        "tan", "thistle", "tomato", "turquoise", "violet", "wheat", "whitesmoke", "yellowgreen",
        "aliceblue", "antiquewhite", "aquamarine", "azure", "beige", "bisque", "blanchedalmond",
        "blueviolet", "brown", "burlywood", "cadetblue", "chartreuse", "chocolate", "cornflowerblue",
        "cornsilk", "darkblue", "darkcyan", "darkgoldenrod", "darkgray", "darkgrey", "darkgreen",
        "darkkhaki", "darkmagenta", "darkolivegreen", "darkorange", "darkorchid", "darkred",
        "darksalmon", "darkseagreen", "darkslateblue", "darkslategray", "darkslategrey",
        "darkturquoise", "darkviolet", "deeppink", "deepskyblue", "dimgray", "dimgrey",
        "dodgerblue", "firebrick", "floralwhite", "forestgreen", "gainsboro", "ghostwhite",
        "goldenrod", "greenyellow", "honeydew", "hotpink", "indianred", "lawngreen", "lemonchiffon",
        "lightblue", "lightcoral", "lightcyan", "lightgoldenrodyellow", "lightgray", "lightgrey",
        "lightgreen", "lightpink", "lightsalmon", "lightseagreen", "lightskyblue", "lightslategray",
        "lightslategrey", "lightsteelblue", "lightyellow", "limegreen", "mediumaquamarine",
        "mediumblue", "mediumorchid", "mediumpurple", "mediumseagreen", "mediumslateblue",
        "mediumspringgreen", "mediumturquoise", "mediumvioletred", "midnightblue", "mistyrose",
        "navajowhite", "olivedrab", "orangered", "palegoldenrod", "palegreen", "paleturquoise",
        "palevioletred", "papayawhip", "peachpuff", "powderblue", "rebeccapurple", "rosybrown",
        "royalblue", "saddlebrown", "sandybrown", "seagreen", "seashell", "springgreen",
    };

    private static readonly Dictionary<string, Dictionary<string, OptionRule>> DiagramRules = BuildDiagramRules();

    public static SanitizedMermaidConfig ParseAndFilter(string? rawMermaidSource)
    {
        if (string.IsNullOrWhiteSpace(rawMermaidSource))
        {
            return SanitizedMermaidConfig.Default(string.Empty);
        }

        var normalized = rawMermaidSource.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string? title = null;
        var layout = "dagre";
        var look = "classic";
        var themeVars = new Dictionary<string, string>(StringComparer.Ordinal);
        var diagramOpts = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        var ignored = new List<IgnoredMermaidConfigEntry>();

        var body = normalized;

        // 1. Parse optional YAML frontmatter (--- ... ---)
        if (TryExtractFrontmatter(body, out var yamlBlock, out var afterFrontmatter))
        {
            body = afterFrontmatter;
            if (Encoding.UTF8.GetByteCount(yamlBlock) > SanitizedMermaidConfig.MaxDirectiveBytes)
            {
                ignored.Add(new IgnoredMermaidConfigEntry("frontmatter", "exceeds_4kb_limit"));
            }
            else
            {
                try
                {
                    var root = CatalogYamlParser.Parse(yamlBlock);
                    if (root is YamlMappingNode map)
                    {
                        ProcessYamlFrontmatter(map, ref title, ref layout, ref look, themeVars, diagramOpts, ignored);
                    }
                    else
                    {
                        ignored.Add(new IgnoredMermaidConfigEntry("frontmatter", "invalid_root_type"));
                    }
                }
                catch (YamlParseException)
                {
                    ignored.Add(new IgnoredMermaidConfigEntry("frontmatter", "parse_error"));
                }
            }
        }

        // 2. Parse optional %%{init: ...}%% or %%{initialize: ...}%% directives
        body = InitDirectiveRegex().Replace(body, match =>
        {
            var payload = match.Groups[1].Value.Trim();
            if (Encoding.UTF8.GetByteCount(payload) > SanitizedMermaidConfig.MaxDirectiveBytes)
            {
                ignored.Add(new IgnoredMermaidConfigEntry("%%{init}%%", "exceeds_4kb_limit"));
                return string.Empty;
            }

            if (TryParseRelaxedJson(payload, out var doc))
            {
                using (doc)
                {
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        ProcessJsonConfigObject(doc.RootElement, depth: 0, ref title, ref layout, ref look, themeVars, diagramOpts, ignored);
                    }
                    else
                    {
                        ignored.Add(new IgnoredMermaidConfigEntry("%%{init}%%", "invalid_root_type"));
                    }
                }
            }
            else
            {
                ignored.Add(new IgnoredMermaidConfigEntry("%%{init}%%", "parse_error"));
            }

            return string.Empty;
        });

        var readonlyDiagramOpts = new Dictionary<string, IReadOnlyDictionary<string, object>>(diagramOpts.Count, StringComparer.Ordinal);
        foreach (var kv in diagramOpts)
        {
            readonlyDiagramOpts[kv.Key] = kv.Value;
        }

        return new SanitizedMermaidConfig(
            Title: title,
            Layout: layout,
            Look: look,
            ThemeVariables: themeVars,
            DiagramOptions: readonlyDiagramOpts,
            IgnoredEntries: ignored,
            BodyWithoutDirectives: body.TrimStart('\n'));
    }

    public static bool IsValidCssColor(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 64)
        {
            return false;
        }

        if (HexColorRegex().IsMatch(trimmed))
        {
            return true;
        }

        if (RgbColorRegex().IsMatch(trimmed))
        {
            return true;
        }

        return NamedCssColors.Contains(trimmed);
    }

    private static bool TryExtractFrontmatter(string text, out string yamlBlock, out string remaining)
    {
        yamlBlock = string.Empty;
        remaining = text;

        var start = 0;
        while (start < text.Length && (text[start] == ' ' || text[start] == '\t' || text[start] == '\n'))
        {
            start++;
        }

        if (start + 4 > text.Length || !text.AsSpan(start).StartsWith("---\n", StringComparison.Ordinal))
        {
            return false;
        }

        var contentStart = start + 4;
        var pos = contentStart;
        while (pos < text.Length)
        {
            var nl = text.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : text.Length;
            var line = text.AsSpan(pos, lineEnd - pos).Trim();
            if (line.SequenceEqual("---"))
            {
                yamlBlock = text[contentStart..pos];
                remaining = nl >= 0 ? text[(nl + 1)..] : string.Empty;
                return true;
            }

            if (nl < 0)
            {
                break;
            }

            pos = nl + 1;
        }

        return false;
    }

    private static void ProcessYamlFrontmatter(
        YamlMappingNode root,
        ref string? title,
        ref string layout,
        ref string look,
        Dictionary<string, string> themeVars,
        Dictionary<string, Dictionary<string, object>> diagramOpts,
        List<IgnoredMermaidConfigEntry> ignored)
    {
        foreach (var (key, node) in root.Entries)
        {
            if (string.Equals(key, "title", StringComparison.OrdinalIgnoreCase))
            {
                if (node is YamlScalarNode scalar && !scalar.IsNull && !string.IsNullOrWhiteSpace(scalar.Value))
                {
                    title = SanitizeTitle(scalar.Value);
                }

                continue;
            }

            if (string.Equals(key, "config", StringComparison.OrdinalIgnoreCase) && node is YamlMappingNode cfgMap)
            {
                ProcessYamlConfigMap(cfgMap, depth: 1, ref title, ref layout, ref look, themeVars, diagramOpts, ignored);
                continue;
            }

            // Also support direct keys at frontmatter root if valid
            if (string.Equals(key, "displayMode", StringComparison.OrdinalIgnoreCase) && node is YamlScalarNode dm && !dm.IsNull)
            {
                ValidateAndAddDiagramOption("gantt", "displayMode", dm.Value, diagramOpts, ignored);
                continue;
            }

            ignored.Add(new IgnoredMermaidConfigEntry(key, "not_in_whitelist"));
        }
    }

    private static void ProcessYamlConfigMap(
        YamlMappingNode map,
        int depth,
        ref string? title,
        ref string layout,
        ref string look,
        Dictionary<string, string> themeVars,
        Dictionary<string, Dictionary<string, object>> diagramOpts,
        List<IgnoredMermaidConfigEntry> ignored)
    {
        if (depth > SanitizedMermaidConfig.MaxNestingDepth)
        {
            ignored.Add(new IgnoredMermaidConfigEntry("config", "max_depth_exceeded"));
            return;
        }

        foreach (var (key, node) in map.Entries)
        {
            if (DeniedTopLevelKeys.Contains(key))
            {
                ignored.Add(new IgnoredMermaidConfigEntry(key, "denied_key"));
                continue;
            }

            if (string.Equals(key, "title", StringComparison.OrdinalIgnoreCase) && node is YamlScalarNode t && !t.IsNull)
            {
                title = SanitizeTitle(t.Value);
                continue;
            }

            if (string.Equals(key, "layout", StringComparison.OrdinalIgnoreCase) && node is YamlScalarNode l && !l.IsNull)
            {
                ApplyLayout(l.Value, ref layout, ignored);
                continue;
            }

            if (string.Equals(key, "look", StringComparison.OrdinalIgnoreCase) && node is YamlScalarNode lk && !lk.IsNull)
            {
                ApplyLook(lk.Value, ref look, ignored);
                continue;
            }

            if (string.Equals(key, "themeVariables", StringComparison.OrdinalIgnoreCase) && node is YamlMappingNode tvMap)
            {
                if (depth + 1 > SanitizedMermaidConfig.MaxNestingDepth)
                {
                    ignored.Add(new IgnoredMermaidConfigEntry("themeVariables", "max_depth_exceeded"));
                    continue;
                }

                foreach (var (tvKey, tvVal) in tvMap.Entries)
                {
                    if (tvVal is YamlScalarNode scalar && !scalar.IsNull)
                    {
                        ApplyThemeVariable(tvKey, scalar.Value, themeVars, ignored);
                    }
                    else
                    {
                        ignored.Add(new IgnoredMermaidConfigEntry($"themeVariables.{tvKey}", "invalid_type"));
                    }
                }

                continue;
            }

            if (DiagramRules.ContainsKey(key) && node is YamlMappingNode dMap)
            {
                if (depth + 1 > SanitizedMermaidConfig.MaxNestingDepth)
                {
                    ignored.Add(new IgnoredMermaidConfigEntry(key, "max_depth_exceeded"));
                    continue;
                }

                foreach (var (optKey, optNode) in dMap.Entries)
                {
                    if (optNode is YamlScalarNode scalar && !scalar.IsNull)
                    {
                        ValidateAndAddDiagramOption(key, optKey, scalar.Value, diagramOpts, ignored);
                    }
                    else
                    {
                        ignored.Add(new IgnoredMermaidConfigEntry($"{key}.{optKey}", "invalid_type"));
                    }
                }

                continue;
            }

            ignored.Add(new IgnoredMermaidConfigEntry(key, "not_in_whitelist"));
        }
    }

    private static void ProcessJsonConfigObject(
        JsonElement obj,
        int depth,
        ref string? title,
        ref string layout,
        ref string look,
        Dictionary<string, string> themeVars,
        Dictionary<string, Dictionary<string, object>> diagramOpts,
        List<IgnoredMermaidConfigEntry> ignored)
    {
        if (depth > SanitizedMermaidConfig.MaxNestingDepth)
        {
            ignored.Add(new IgnoredMermaidConfigEntry("%%{init}%%", "max_depth_exceeded"));
            return;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            var key = prop.Name;
            var val = prop.Value;

            if (DeniedTopLevelKeys.Contains(key))
            {
                ignored.Add(new IgnoredMermaidConfigEntry(key, "denied_key"));
                continue;
            }

            if (string.Equals(key, "title", StringComparison.OrdinalIgnoreCase) && val.ValueKind == JsonValueKind.String)
            {
                title = SanitizeTitle(val.GetString());
                continue;
            }

            if (string.Equals(key, "layout", StringComparison.OrdinalIgnoreCase) && val.ValueKind == JsonValueKind.String)
            {
                ApplyLayout(val.GetString(), ref layout, ignored);
                continue;
            }

            if (string.Equals(key, "look", StringComparison.OrdinalIgnoreCase) && val.ValueKind == JsonValueKind.String)
            {
                ApplyLook(val.GetString(), ref look, ignored);
                continue;
            }

            if (string.Equals(key, "themeVariables", StringComparison.OrdinalIgnoreCase) && val.ValueKind == JsonValueKind.Object)
            {
                if (depth + 1 > SanitizedMermaidConfig.MaxNestingDepth)
                {
                    ignored.Add(new IgnoredMermaidConfigEntry("themeVariables", "max_depth_exceeded"));
                    continue;
                }

                foreach (var tv in val.EnumerateObject())
                {
                    var scalar = JsonScalarToString(tv.Value);
                    if (scalar is not null)
                    {
                        ApplyThemeVariable(tv.Name, scalar, themeVars, ignored);
                    }
                    else
                    {
                        ignored.Add(new IgnoredMermaidConfigEntry($"themeVariables.{tv.Name}", "invalid_type"));
                    }
                }

                continue;
            }

            if (DiagramRules.ContainsKey(key) && val.ValueKind == JsonValueKind.Object)
            {
                if (depth + 1 > SanitizedMermaidConfig.MaxNestingDepth)
                {
                    ignored.Add(new IgnoredMermaidConfigEntry(key, "max_depth_exceeded"));
                    continue;
                }

                foreach (var opt in val.EnumerateObject())
                {
                    var scalar = JsonScalarToString(opt.Value);
                    if (scalar is not null)
                    {
                        ValidateAndAddDiagramOption(key, opt.Name, scalar, diagramOpts, ignored);
                    }
                    else
                    {
                        ignored.Add(new IgnoredMermaidConfigEntry($"{key}.{opt.Name}", "invalid_type"));
                    }
                }

                continue;
            }

            ignored.Add(new IgnoredMermaidConfigEntry(key, "not_in_whitelist"));
        }
    }

    private static void ApplyLayout(string? value, ref string layout, List<IgnoredMermaidConfigEntry> ignored)
    {
        var v = value?.Trim().ToLowerInvariant();
        if (v is "dagre" or "elk")
        {
            layout = v;
        }
        else
        {
            ignored.Add(new IgnoredMermaidConfigEntry("layout", "invalid_value"));
        }
    }

    private static void ApplyLook(string? value, ref string look, List<IgnoredMermaidConfigEntry> ignored)
    {
        var v = value?.Trim();
        if (string.Equals(v, "classic", StringComparison.OrdinalIgnoreCase))
        {
            look = "classic";
        }
        else if (string.Equals(v, "handDrawn", StringComparison.OrdinalIgnoreCase))
        {
            // Spec 12.5: handDrawn maps cleanly to classic in native Fluent renderer
            look = "classic";
            ignored.Add(new IgnoredMermaidConfigEntry("look", "mapped_to_classic"));
        }
        else
        {
            ignored.Add(new IgnoredMermaidConfigEntry("look", "invalid_value"));
        }
    }

    private static void ApplyThemeVariable(
        string key,
        string? rawValue,
        Dictionary<string, string> themeVars,
        List<IgnoredMermaidConfigEntry> ignored)
    {
        if (string.Equals(key, "fontFamily", StringComparison.OrdinalIgnoreCase))
        {
            ignored.Add(new IgnoredMermaidConfigEntry("themeVariables.fontFamily", "denied_key"));
            return;
        }

        if (string.Equals(key, "fontSize", StringComparison.Ordinal))
        {
            if (TryParseFontSizePx(rawValue, out var px) && px is >= 10 and <= 24)
            {
                themeVars["fontSize"] = string.Create(CultureInfo.InvariantCulture, $"{px}px");
            }
            else
            {
                ignored.Add(new IgnoredMermaidConfigEntry("themeVariables.fontSize", "out_of_range_10_24"));
            }

            return;
        }

        if (AllowedColorThemeVariables.Contains(key))
        {
            if (IsValidCssColor(rawValue))
            {
                themeVars[key] = rawValue!.Trim();
            }
            else
            {
                ignored.Add(new IgnoredMermaidConfigEntry($"themeVariables.{key}", "invalid_color"));
            }

            return;
        }

        ignored.Add(new IgnoredMermaidConfigEntry($"themeVariables.{key}", "not_in_whitelist"));
    }

    private static void ValidateAndAddDiagramOption(
        string diagramKey,
        string optionKey,
        string? rawValue,
        Dictionary<string, Dictionary<string, object>> diagramOpts,
        List<IgnoredMermaidConfigEntry> ignored)
    {
        if (DeniedTopLevelKeys.Contains(optionKey))
        {
            ignored.Add(new IgnoredMermaidConfigEntry($"{diagramKey}.{optionKey}", "denied_key"));
            return;
        }

        if (!DiagramRules.TryGetValue(diagramKey, out var rules) || !rules.TryGetValue(optionKey, out var rule))
        {
            ignored.Add(new IgnoredMermaidConfigEntry($"{diagramKey}.{optionKey}", "not_in_whitelist"));
            return;
        }

        if (!rule.TryValidate(rawValue, out var coerced) || coerced is null)
        {
            ignored.Add(new IgnoredMermaidConfigEntry($"{diagramKey}.{optionKey}", "invalid_value"));
            return;
        }

        if (!diagramOpts.TryGetValue(diagramKey, out var bucket))
        {
            bucket = new Dictionary<string, object>(StringComparer.Ordinal);
            diagramOpts[diagramKey] = bucket;
        }

        bucket[optionKey] = coerced;
    }

    private static bool TryParseFontSizePx(string? raw, out double px)
    {
        px = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^2].Trim();
        }

        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out px) && double.IsFinite(px);
    }

    private static string? SanitizeTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return cleaned.Length > 200 ? cleaned[..200] : cleaned;
    }

    private static string? JsonScalarToString(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => el.GetString(),
        JsonValueKind.Number => el.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };

    private static bool TryParseRelaxedJson(string input, out JsonDocument doc)
    {
        // Convert single-quoted JS object literals (used heavily in %%{init: {'theme': 'dark'}}%%)
        // to valid JSON, while allowing trailing commas.
        var converted = ConvertSingleQuotesToJson(input);
        try
        {
            doc = JsonDocument.Parse(
                converted,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                    MaxDepth = SanitizedMermaidConfig.MaxNestingDepth + 2,
                });
            return true;
        }
        catch (JsonException)
        {
            doc = null!;
            return false;
        }
    }

    private static string ConvertSingleQuotesToJson(string input)
    {
        var sb = new StringBuilder(input.Length + 16);
        var inDouble = false;
        var inSingle = false;

        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            if (inDouble)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < input.Length)
                {
                    sb.Append(input[++i]);
                }
                else if (c == '"')
                {
                    inDouble = false;
                }

                continue;
            }

            if (inSingle)
            {
                if (c == '\\' && i + 1 < input.Length)
                {
                    var next = input[++i];
                    if (next == '\'')
                    {
                        sb.Append('\'');
                    }
                    else
                    {
                        sb.Append('\\').Append(next);
                    }
                }
                else if (c == '"')
                {
                    sb.Append("\\\"");
                }
                else if (c == '\'')
                {
                    sb.Append('"');
                    inSingle = false;
                }
                else
                {
                    sb.Append(c);
                }

                continue;
            }

            if (c == '"')
            {
                inDouble = true;
                sb.Append(c);
            }
            else if (c == '\'')
            {
                inSingle = true;
                sb.Append('"');
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static Dictionary<string, Dictionary<string, OptionRule>> BuildDiagramRules()
    {
        var curveRule = OptionRule.Enum("basis", "linear", "cardinal", "monotoneX", "monotoneY", "step", "stepBefore", "stepAfter");
        var spacingRule = OptionRule.Range(10, 200);
        var paddingRule = OptionRule.Range(2, 80);
        var wrapWidthRule = OptionRule.Range(80, 600);
        var boolRule = OptionRule.Bool();
        var shortTextRule = OptionRule.ShortString(64);

        return new Dictionary<string, Dictionary<string, OptionRule>>(StringComparer.OrdinalIgnoreCase)
        {
            ["flowchart"] = new(StringComparer.Ordinal)
            {
                ["curve"] = curveRule,
                ["nodeSpacing"] = spacingRule,
                ["rankSpacing"] = spacingRule,
                ["diagramPadding"] = paddingRule,
                ["padding"] = paddingRule,
                ["wrappingWidth"] = wrapWidthRule,
                ["subGraphTitleMargin"] = paddingRule,
                ["defaultRenderer"] = OptionRule.Enum("dagre-d3", "dagre-wrapper", "elk"),
            },
            ["sequence"] = new(StringComparer.Ordinal)
            {
                ["showSequenceNumbers"] = boolRule,
                ["mirrorActors"] = boolRule,
                ["wrap"] = boolRule,
                ["wrapPadding"] = paddingRule,
                ["actorMargin"] = spacingRule,
                ["boxMargin"] = paddingRule,
                ["messageMargin"] = spacingRule,
                ["noteMargin"] = paddingRule,
                ["diagramMarginX"] = paddingRule,
                ["diagramMarginY"] = paddingRule,
                ["rightAngles"] = boolRule,
            },
            ["class"] = new(StringComparer.Ordinal)
            {
                ["hideEmptyMembersBox"] = boolRule,
                ["nodeSpacing"] = spacingRule,
                ["rankSpacing"] = spacingRule,
                ["padding"] = paddingRule,
            },
            ["state"] = new(StringComparer.Ordinal)
            {
                ["dividerMargin"] = paddingRule,
                ["sizeUnit"] = OptionRule.Range(2, 20),
                ["padding"] = paddingRule,
                ["nodeSpacing"] = spacingRule,
                ["rankSpacing"] = spacingRule,
            },
            ["er"] = new(StringComparer.Ordinal)
            {
                ["diagramPadding"] = paddingRule,
                ["layoutDirection"] = OptionRule.Enum("TB", "BT", "LR", "RL"),
                ["minEntityWidth"] = OptionRule.Range(40, 300),
                ["minEntityHeight"] = OptionRule.Range(30, 200),
                ["entityPadding"] = paddingRule,
            },
            ["gantt"] = new(StringComparer.Ordinal)
            {
                ["axisFormat"] = shortTextRule,
                ["tickInterval"] = shortTextRule,
                ["displayMode"] = OptionRule.Enum("compact", ""),
                ["barHeight"] = OptionRule.Range(10, 60),
                ["barGap"] = OptionRule.Range(1, 24),
                ["topPadding"] = OptionRule.Range(10, 120),
                ["leftPadding"] = OptionRule.Range(20, 200),
                ["numberSectionStyles"] = OptionRule.Range(1, 12),
                ["todayMarker"] = OptionRule.Enum("on", "off"),
            },
            ["pie"] = new(StringComparer.Ordinal)
            {
                ["textPosition"] = OptionRule.Range(0.1, 0.95),
            },
            ["gitGraph"] = new(StringComparer.Ordinal)
            {
                ["mainBranchName"] = shortTextRule,
                ["mainBranchOrder"] = OptionRule.Range(0, 20),
                ["showBranches"] = boolRule,
                ["showCommitLabel"] = boolRule,
                ["rotateCommitLabel"] = boolRule,
                ["parallelCommits"] = boolRule,
            },
            ["mindmap"] = new(StringComparer.Ordinal)
            {
                ["padding"] = paddingRule,
                ["maxNodeWidth"] = wrapWidthRule,
            },
            ["timeline"] = new(StringComparer.Ordinal)
            {
                ["diagramMarginX"] = paddingRule,
                ["diagramMarginY"] = paddingRule,
                ["disableMulticolor"] = boolRule,
            },
            ["journey"] = new(StringComparer.Ordinal)
            {
                ["diagramMarginX"] = paddingRule,
                ["diagramMarginY"] = paddingRule,
                ["taskMargin"] = spacingRule,
            },
            ["quadrantChart"] = new(StringComparer.Ordinal)
            {
                ["chartWidth"] = OptionRule.Range(240, 1400),
                ["chartHeight"] = OptionRule.Range(240, 1200),
                ["pointRadius"] = OptionRule.Range(2, 20),
            },
            ["sankey"] = new(StringComparer.Ordinal)
            {
                ["showValues"] = boolRule,
                ["nodeAlignment"] = OptionRule.Enum("justify", "center", "left", "right"),
                ["linkColor"] = OptionRule.Enum("source", "target", "gradient"),
                ["width"] = OptionRule.Range(240, 1400),
                ["height"] = OptionRule.Range(160, 1200),
            },
            ["xyChart"] = new(StringComparer.Ordinal)
            {
                ["width"] = OptionRule.Range(240, 1400),
                ["height"] = OptionRule.Range(160, 1200),
                ["plotReservedSpacePercent"] = OptionRule.Range(30, 90),
                ["showDataLabel"] = boolRule,
            },
            ["block"] = new(StringComparer.Ordinal)
            {
                ["padding"] = paddingRule,
            },
            ["packet"] = new(StringComparer.Ordinal)
            {
                ["rowHeight"] = OptionRule.Range(20, 80),
                ["bitWidth"] = OptionRule.Range(16, 64),
                ["bitsPerRow"] = OptionRule.Range(8, 64),
                ["showBits"] = boolRule,
            },
            ["kanban"] = new(StringComparer.Ordinal)
            {
                ["padding"] = paddingRule,
            },
            ["architecture"] = new(StringComparer.Ordinal)
            {
                ["padding"] = paddingRule,
                ["iconSize"] = OptionRule.Range(16, 96),
            },
            ["c4"] = new(StringComparer.Ordinal)
            {
                ["diagramMarginX"] = paddingRule,
                ["diagramMarginY"] = paddingRule,
                ["c4ShapeMargin"] = spacingRule,
                ["c4ShapePadding"] = paddingRule,
                ["c4ShapeInRow"] = OptionRule.Range(1, 8),
                ["c4BoundaryInRow"] = OptionRule.Range(1, 6),
            },
            ["radar"] = new(StringComparer.Ordinal)
            {
                ["width"] = OptionRule.Range(240, 1200),
                ["height"] = OptionRule.Range(240, 1200),
                ["showLegend"] = boolRule,
            },
            ["treemap"] = new(StringComparer.Ordinal)
            {
                ["padding"] = paddingRule,
                ["showValues"] = boolRule,
            },
            ["elk"] = new(StringComparer.Ordinal)
            {
                ["mergeEdges"] = boolRule,
                ["nodePlacementStrategy"] = OptionRule.Enum("SIMPLE", "NETWORK_SIMPLEX", "LINEAR_SEGMENTS", "BRANDES_KOEPF"),
                ["cycleBreakingStrategy"] = OptionRule.Enum("GREEDY", "DEPTH_FIRST", "INTERACTIVE", "MODEL_ORDER", "GREEDY_MODEL_ORDER"),
            },
        };
    }

    [GeneratedRegex(@"%%\{\s*(?:init|initialize)\s*:\s*([\s\S]*?)\s*\}%%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InitDirectiveRegex();

    [GeneratedRegex(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^rgba?\(\s*\d{1,3}\s*,\s*\d{1,3}\s*,\s*\d{1,3}(?:\s*,\s*(?:0|1|0?\.\d+))?\s*\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RgbColorRegex();

    private abstract class OptionRule
    {
        public abstract bool TryValidate(string? raw, out object? coerced);

        public static OptionRule Bool() => new BoolRule();

        public static OptionRule Range(double min, double max) => new RangeRule(min, max);

        public static OptionRule Enum(params string[] allowed) => new EnumRule(allowed);

        public static OptionRule ShortString(int maxLength) => new ShortStringRule(maxLength);

        private sealed class BoolRule : OptionRule
        {
            public override bool TryValidate(string? raw, out object? coerced)
            {
                if (bool.TryParse(raw?.Trim(), out var b))
                {
                    coerced = b;
                    return true;
                }

                coerced = null;
                return false;
            }
        }

        private sealed class RangeRule(double min, double max) : OptionRule
        {
            public override bool TryValidate(string? raw, out object? coerced)
            {
                if (double.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var num) &&
                    double.IsFinite(num) &&
                    num >= min &&
                    num <= max)
                {
                    coerced = num;
                    return true;
                }

                coerced = null;
                return false;
            }
        }

        private sealed class EnumRule(string[] allowed) : OptionRule
        {
            private readonly HashSet<string> _allowed = new(allowed, StringComparer.OrdinalIgnoreCase);

            public override bool TryValidate(string? raw, out object? coerced)
            {
                var trimmed = raw?.Trim() ?? string.Empty;
                if (_allowed.Contains(trimmed))
                {
                    coerced = trimmed;
                    return true;
                }

                coerced = null;
                return false;
            }
        }

        private sealed class ShortStringRule(int maxLength) : OptionRule
        {
            public override bool TryValidate(string? raw, out object? coerced)
            {
                if (raw is null)
                {
                    coerced = null;
                    return false;
                }

                var trimmed = raw.Trim();
                if (trimmed.Length == 0 || trimmed.Length > maxLength)
                {
                    coerced = null;
                    return false;
                }

                for (var i = 0; i < trimmed.Length; i++)
                {
                    if (char.IsControl(trimmed[i]))
                    {
                        coerced = null;
                        return false;
                    }
                }

                coerced = trimmed;
                return true;
            }
        }
    }
}
