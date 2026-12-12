namespace ExtensionQuickAsk.Core.Services.SyntaxHighlighting;

internal static class SyntaxLanguageRegistry
{
    private const int AutoDetectMinRelevance = 5;

    private static readonly HashSet<string> ExplicitPlainAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "text", "txt", "plaintext", "plain", "nohighlight", "none", "log", "output",
    };

    private static readonly Dictionary<string, SyntaxLanguage> LanguagesByKey;
    private static readonly IReadOnlyList<SyntaxLanguage> AutoDetectCandidates;

    static SyntaxLanguageRegistry()
    {
        var all = new List<SyntaxLanguage>();
        all.AddRange(ProgrammingLanguageGrammars.CreateAll());
        all.AddRange(WebDataOpsLanguageGrammars.CreateAll());

        var map = new Dictionary<string, SyntaxLanguage>(StringComparer.OrdinalIgnoreCase);
        foreach (var lang in all)
        {
            map[lang.Id] = lang;
            foreach (var alias in lang.Aliases)
            {
                map[alias] = lang;
            }
        }

        LanguagesByKey = map;
        AutoDetectCandidates = all.Where(static l => l.AutoDetectEnabled).ToList();
    }

    public static bool IsExplicitPlain(string? language) =>
        !string.IsNullOrWhiteSpace(language) && ExplicitPlainAliases.Contains(language.Trim());

    public static SyntaxLanguage? Resolve(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        return LanguagesByKey.TryGetValue(language.Trim(), out var lang) ? lang : null;
    }

    public static IReadOnlyList<string> GetRegisteredLanguageIds() =>
        LanguagesByKey.Values.Select(static l => l.Id).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(static id => id, StringComparer.OrdinalIgnoreCase).ToList();

    public static string FormatDisplayLabel(string? rawLanguage, SyntaxLanguage? resolved)
    {
        var raw = rawLanguage?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(raw))
        {
            var specific = raw.ToLowerInvariant() switch
            {
                "cs" or "c#" or "csharp" or "dotnet" => "C#",
                "cpp" or "c++" or "cc" or "cxx" or "hpp" or "hxx" or "hh" => "C++",
                "c" or "h" => "C",
                "ts" or "typescript" or "mts" or "cts" => "TypeScript",
                "tsx" => "TSX",
                "js" or "javascript" or "mjs" or "cjs" => "JavaScript",
                "jsx" => "JSX",
                "py" or "python" or "ipython" => "Python",
                "rs" or "rust" => "Rust",
                "go" or "golang" => "Go",
                "java" => "Java",
                "kt" or "kts" or "kotlin" => "Kotlin",
                "swift" => "Swift",
                "dart" => "Dart",
                "php" => "PHP",
                "rb" or "ruby" => "Ruby",
                "lua" => "Lua",
                "ps1" or "psm1" or "pwsh" or "ps" or "powershell" => "PowerShell",
                "sh" or "bash" or "zsh" or "shell" or "console" => "Bash",
                "sql" or "sqlite" or "mysql" or "postgres" or "postgresql" or "tsql" or "plsql" => "SQL",
                "json" => "JSON",
                "jsonc" or "json5" => "JSONC",
                "html" or "htm" or "xhtml" => "HTML",
                "xml" or "csproj" or "props" or "targets" or "plist" => "XML",
                "xaml" => "XAML",
                "svg" => "SVG",
                "vue" => "Vue",
                "css" => "CSS",
                "scss" => "SCSS",
                "less" => "Less",
                "yml" or "yaml" => "YAML",
                "toml" => "TOML",
                "ini" or "cfg" or "conf" or "env" or "properties" => "INI",
                "dockerfile" or "docker" => "Dockerfile",
                "makefile" or "mk" or "make" => "Makefile",
                "diff" or "patch" => "Diff",
                "md" or "markdown" or "mkdown" or "mkd" => "Markdown",
                "graphql" or "gql" => "GraphQL",
                "protobuf" or "proto" => "Protobuf",
                "http" or "https" => "HTTP",
                "text" or "txt" or "plaintext" or "plain" => "TEXT",
                _ => null,
            };

            if (specific is not null)
            {
                return specific;
            }
        }

        if (resolved is not null)
        {
            return resolved.DisplayName;
        }

        return string.IsNullOrEmpty(raw) ? "CODE" : raw.ToUpperInvariant();
    }

    /// <summary>
    /// Highlight.js-inspired relevance scoring across auto-detect candidate languages.
    /// Returns null if the snippet is too short or ambiguous to avoid false-positive coloring.
    /// </summary>
    public static SyntaxLanguage? DetectLanguage(string normalizedCode)
    {
        if (string.IsNullOrWhiteSpace(normalizedCode) || normalizedCode.Length < 12)
        {
            return null;
        }

        var trimmed = normalizedCode.TrimStart();

        // Fast structural short-circuits matching high-confidence formats
        if (trimmed.StartsWith("diff --git ", StringComparison.Ordinal) ||
            (trimmed.Contains("\n@@ -", StringComparison.Ordinal) && trimmed.Contains(" @@", StringComparison.Ordinal)))
        {
            return Resolve("diff");
        }

        if ((trimmed.StartsWith('{') && trimmed.TrimEnd().EndsWith('}')) ||
            (trimmed.StartsWith('[') && trimmed.TrimEnd().EndsWith(']')))
        {
            if (trimmed.Contains("\":", StringComparison.Ordinal))
            {
                var jsonLang = Resolve("json");
                if (jsonLang is not null)
                {
                    var probe = SyntaxEngine.Highlight(normalizedCode, jsonLang, Resolve, scoreOnly: true);
                    if (!probe.HitIllegal && probe.RelevanceScore >= 2)
                    {
                        return jsonLang;
                    }
                }
            }
        }

        if (trimmed.StartsWith("<!DOCTYPE ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("<?xml ", StringComparison.OrdinalIgnoreCase))
        {
            return Resolve("xml");
        }

        SyntaxLanguage? bestLang = null;
        var bestScore = 0;

        foreach (var candidate in AutoDetectCandidates)
        {
            var result = SyntaxEngine.Highlight(normalizedCode, candidate, Resolve, scoreOnly: true);
            if (result.HitIllegal)
            {
                continue;
            }

            if (result.RelevanceScore > bestScore)
            {
                bestScore = result.RelevanceScore;
                bestLang = candidate;
            }
        }

        return bestScore >= AutoDetectMinRelevance ? bestLang : null;
    }
}
