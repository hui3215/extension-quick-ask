using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering.CodeBlocks;

/// <summary>
/// Parses VitePress fenced code block info strings (<c>lang{1,3-5}:no-line-numbers [title]</c>,
/// <c>:line-numbers=10</c>, <c>md:img [tab]</c>) and Shiki/VitePress line magic comments
/// (<c>[!code hl]</c>, <c>[!code focus]</c>, <c>[!code ++]</c>, <c>[!code --]</c>,
/// <c>[!code warning]</c>, <c>[!code error]</c>), producing clean runnable code for clipboard copy
/// and per-line syntax-highlighted token streams for 1:1 Direct2D rendering.
/// </summary>
public static partial class VitePressCodeParser
{
    public static CodeBlockFenceInfo ParseFenceInfo(string? fullInfoString)
    {
        var raw = (fullInfoString ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return new CodeBlockFenceInfo(
                RawInfoString: string.Empty,
                NormalizedLanguage: string.Empty,
                DisplayLangBadge: "txt",
                Title: null,
                ShowLineNumbersOverride: null,
                StartLineNumber: 1,
                HighlightedLines: new HashSet<int>(),
                IsMarkdownImageTab: false);
        }

        var working = raw;
        string? title = null;

        // 1. Extract optional [title] bracket attribute (e.g. `css [marker.css]`, `sh [pnpm]`, `md:img [cmd console]`)
        var titleMatch = BracketTitleRegex().Match(working);
        if (titleMatch.Success)
        {
            title = titleMatch.Groups[1].Value.Trim();
            working = (working[..titleMatch.Index] + " " + working[(titleMatch.Index + titleMatch.Length)..]).Trim();
        }

        // 2. Extract optional {1,3-5} line highlight ranges
        var highlightedLines = new HashSet<int>();
        var rangeMatch = LineRangeBraceRegex().Match(working);
        if (rangeMatch.Success)
        {
            ParseLineRangeList(rangeMatch.Groups[1].Value, highlightedLines);
            working = (working[..rangeMatch.Index] + working[(rangeMatch.Index + rangeMatch.Length)..]).Trim();
        }

        // 3. Extract :no-line-numbers or :line-numbers[=N] modifiers
        bool? showLineNumbersOverride = null;
        var startLine = 1;
        if (NoLineNumbersRegex().IsMatch(working))
        {
            showLineNumbersOverride = false;
            working = NoLineNumbersRegex().Replace(working, string.Empty).Trim();
        }
        else
        {
            var lnMatch = LineNumbersRegex().Match(working);
            if (lnMatch.Success)
            {
                showLineNumbersOverride = true;
                if (lnMatch.Groups[1].Success &&
                    int.TryParse(lnMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedStart) &&
                    parsedStart >= 1)
                {
                    startLine = parsedStart;
                }

                working = (working[..lnMatch.Index] + working[(lnMatch.Index + lnMatch.Length)..]).Trim();
            }
        }

        // 4. Detect md:img code-group image tab syntax
        var isMdImg = false;
        var primaryToken = working.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (string.Equals(primaryToken, "md:img", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(primaryToken, "markdown:img", StringComparison.OrdinalIgnoreCase))
        {
            isMdImg = true;
            primaryToken = "md";
        }
        else
        {
            // Strip any remaining :modifier suffixes attached to the language token
            var colonIdx = primaryToken.IndexOf(':');
            if (colonIdx > 0)
            {
                primaryToken = primaryToken[..colonIdx];
            }
        }

        // Infer language from [title] extension if primary token was omitted (e.g. ```[config.mts])
        if (string.IsNullOrEmpty(primaryToken) && !string.IsNullOrEmpty(title))
        {
            primaryToken = InferLanguageFromFilename(title);
        }

        var langBadge = string.IsNullOrEmpty(primaryToken) ? "txt" : primaryToken.ToLowerInvariant();

        return new CodeBlockFenceInfo(
            RawInfoString: raw,
            NormalizedLanguage: primaryToken,
            DisplayLangBadge: langBadge,
            Title: string.IsNullOrWhiteSpace(title) ? null : title,
            ShowLineNumbersOverride: showLineNumbersOverride,
            StartLineNumber: startLine,
            HighlightedLines: highlightedLines,
            IsMarkdownImageTab: isMdImg);
    }

    public static ParsedCodeBlockDocument ParseCodeDocument(string? rawCode, string? fullInfoString)
    {
        var fence = ParseFenceInfo(fullInfoString);
        var normalized = (rawCode ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\t", "    ", StringComparison.Ordinal);

        // Trim a single trailing newline emitted by fenced block extractors
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        var rawLines = normalized.Length == 0 ? [string.Empty] : normalized.Split('\n');
        var finalLines = new List<string>(rawLines.Length);
        var finalEffects = new List<CodeLineEffect>(rawLines.Length);
        var hasFocus = false;
        var pendingEffect = CodeLineEffect.None;
        var pendingRemaining = 0;

        // Scan and strip Shiki/VitePress magic comments per line.
        // Standalone directive lines (e.g. `// [!code focus:2]` on its own line) are omitted cleanly
        // and apply their effect to the next N code lines; inline directives keep the code prefix
        // and apply to the current line plus the next N-1 lines.
        for (var i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i];
            var m = MagicCommentRegex().Match(line);
            if (!m.Success)
            {
                finalLines.Add(line);
                var oneBased = finalLines.Count;
                var eff = CodeLineEffect.None;
                if (fence.HighlightedLines.Contains(oneBased))
                {
                    eff = CodeLineEffect.Highlighted;
                }

                if (pendingRemaining > 0)
                {
                    eff = pendingEffect;
                    pendingRemaining--;
                }

                finalEffects.Add(eff);
                continue;
            }

            var directive = m.Groups[1].Value.Trim().ToLowerInvariant();
            var spanLines = 1;
            if (m.Groups[2].Success &&
                int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSpan) &&
                parsedSpan >= 1)
            {
                spanLines = Math.Min(parsedSpan, rawLines.Length - i);
            }

            var mappedEffect = directive switch
            {
                "hl" or "highlight" => CodeLineEffect.Highlighted,
                "focus" => CodeLineEffect.Focused,
                "++" => CodeLineEffect.DiffAdd,
                "--" => CodeLineEffect.DiffRemove,
                "warning" => CodeLineEffect.Warning,
                "error" => CodeLineEffect.Error,
                _ => CodeLineEffect.None,
            };

            if (mappedEffect == CodeLineEffect.Focused)
            {
                hasFocus = true;
            }

            var stripped = line[..m.Index].TrimEnd(' ', '\t');
            if (string.IsNullOrWhiteSpace(stripped))
            {
                if (mappedEffect != CodeLineEffect.None)
                {
                    pendingEffect = mappedEffect;
                    pendingRemaining = spanLines;
                }

                continue;
            }

            finalLines.Add(stripped);
            var lineOneBased = finalLines.Count;
            var lineEff = mappedEffect != CodeLineEffect.None
                ? mappedEffect
                : (fence.HighlightedLines.Contains(lineOneBased) ? CodeLineEffect.Highlighted : CodeLineEffect.None);
            finalEffects.Add(lineEff);

            if (mappedEffect != CodeLineEffect.None && spanLines > 1)
            {
                pendingEffect = mappedEffect;
                pendingRemaining = spanLines - 1;
            }
            else if (pendingRemaining > 0)
            {
                pendingRemaining--;
            }
        }

        if (finalLines.Count == 0)
        {
            finalLines.Add(string.Empty);
            finalEffects.Add(CodeLineEffect.None);
        }

        // Native diff language fallback: mark leading '+'/'-' lines when no explicit magic comment was set
        var isDiffLang = string.Equals(fence.NormalizedLanguage, "diff", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(fence.NormalizedLanguage, "patch", StringComparison.OrdinalIgnoreCase);
        if (isDiffLang)
        {
            for (var i = 0; i < finalLines.Count; i++)
            {
                if (finalEffects[i] != CodeLineEffect.None)
                {
                    continue;
                }

                var l = finalLines[i];
                if (l.StartsWith('+') && !l.StartsWith("+++", StringComparison.Ordinal))
                {
                    finalEffects[i] = CodeLineEffect.DiffAdd;
                }
                else if (l.StartsWith('-') && !l.StartsWith("---", StringComparison.Ordinal))
                {
                    finalEffects[i] = CodeLineEffect.DiffRemove;
                }
            }
        }

        var cleanCode = string.Join('\n', finalLines);
        var highlighted = CodeSyntaxHighlighter.Highlight(cleanCode, fence.NormalizedLanguage);
        var tokensPerLine = SplitTokensByLine(highlighted.Tokens, finalLines.Count);

        var lineModels = new List<CodeBlockLineModel>(finalLines.Count);
        for (var i = 0; i < finalLines.Count; i++)
        {
            lineModels.Add(new CodeBlockLineModel(
                DisplayLineNumber: fence.StartLineNumber + i,
                CleanText: finalLines[i],
                Effect: finalEffects[i],
                Tokens: tokensPerLine[i]));
        }

        var badge = !string.IsNullOrEmpty(fence.NormalizedLanguage)
            ? fence.DisplayLangBadge
            : (string.IsNullOrEmpty(highlighted.ResolvedLanguageId) ? "txt" : highlighted.ResolvedLanguageId);

        var finalFence = fence with { DisplayLangBadge = badge };

        return new ParsedCodeBlockDocument(
            Fence: finalFence,
            CleanCode: cleanCode,
            HasFocusedLines: hasFocus,
            Lines: lineModels,
            ResolvedLanguageId: highlighted.ResolvedLanguageId,
            LanguageLabel: highlighted.LanguageLabel,
            IsAutoDetected: highlighted.IsAutoDetected);
    }

    public static CodeGroupTabItem ParseCodeGroupTab(string rawBody, string? fullInfoString, int fallbackIndex)
    {
        var fence = ParseFenceInfo(fullInfoString);
        var tabTitle = !string.IsNullOrWhiteSpace(fence.Title)
            ? fence.Title!
            : (!string.IsNullOrWhiteSpace(fence.DisplayLangBadge) && fence.DisplayLangBadge != "txt"
                ? fence.DisplayLangBadge
                : string.Create(CultureInfo.InvariantCulture, $"Tab {fallbackIndex + 1}"));

        var iconKey = ResolveIconKey(tabTitle, fence.NormalizedLanguage, fence.IsMarkdownImageTab);

        if (fence.IsMarkdownImageTab)
        {
            var imgMatch = MarkdownImageExtractRegex().Match(rawBody ?? string.Empty);
            var alt = imgMatch.Success ? imgMatch.Groups[1].Value.Trim() : tabTitle;
            var url = imgMatch.Success ? imgMatch.Groups[2].Value.Trim() : null;
            return new CodeGroupTabItem(
                TabTitle: tabTitle,
                IconKey: iconKey,
                IsImageTab: true,
                ImageMarkdown: (rawBody ?? string.Empty).Trim(),
                ImageUrl: url,
                ImageAltText: alt,
                CodeBlock: null);
        }

        var doc = ParseCodeDocument(rawBody, fullInfoString);
        return new CodeGroupTabItem(
            TabTitle: tabTitle,
            IconKey: iconKey,
            IsImageTab: false,
            ImageMarkdown: null,
            ImageUrl: null,
            ImageAltText: null,
            CodeBlock: doc);
    }

    public static string ResolveIconKey(string? titleOrTab, string? language, bool isImageTab = false)
    {
        if (isImageTab)
        {
            return ResolveToolOrExtKey(titleOrTab) ?? "cmd";
        }

        var fromTitle = ResolveToolOrExtKey(titleOrTab);
        if (fromTitle is not null)
        {
            return fromTitle;
        }

        var lang = (language ?? string.Empty).Trim().ToLowerInvariant();
        return lang switch
        {
            "ts" or "typescript" or "mts" or "cts" or "tsx" => "ts",
            "js" or "javascript" or "mjs" or "cjs" or "jsx" => "js",
            "css" or "scss" or "less" => "css",
            "html" or "htm" or "xml" or "xaml" or "svg" => "html",
            "vue" => "vue",
            "cs" or "csharp" or "c#" => "cs",
            "py" or "python" => "py",
            "rs" or "rust" => "rs",
            "go" or "golang" => "go",
            "java" or "kt" or "kotlin" => "java",
            "json" or "jsonc" => "json",
            "yml" or "yaml" or "toml" or "ini" => "yaml",
            "md" or "markdown" => "md",
            "sh" or "bash" or "zsh" or "shell" or "console" or "ps1" or "pwsh" or "powershell" or "bat" or "cmd" => "cmd",
            "sql" => "sql",
            "dockerfile" or "docker" => "docker",
            _ => "file",
        };
    }

    private static string? ResolveToolOrExtKey(string? titleOrTab)
    {
        if (string.IsNullOrWhiteSpace(titleOrTab))
        {
            return null;
        }

        var lower = titleOrTab.Trim().ToLowerInvariant();
        if (lower.Contains("pnpm", StringComparison.Ordinal))
        {
            return "pnpm";
        }

        if (lower.Contains("yarn", StringComparison.Ordinal))
        {
            return "yarn";
        }

        if (lower.Contains("npm", StringComparison.Ordinal))
        {
            return "npm";
        }

        if (lower.Contains("bun", StringComparison.Ordinal))
        {
            return "bun";
        }

        if (lower.Contains("cmd", StringComparison.Ordinal) ||
            lower.Contains("terminal", StringComparison.Ordinal) ||
            lower.Contains("powershell", StringComparison.Ordinal) ||
            lower.Contains("shell", StringComparison.Ordinal))
        {
            return "cmd";
        }

        var dot = lower.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < lower.Length)
        {
            var ext = lower[(dot + 1)..];
            return ext switch
            {
                "ts" or "mts" or "cts" or "tsx" => "ts",
                "js" or "mjs" or "cjs" or "jsx" => "js",
                "css" or "scss" or "less" => "css",
                "html" or "htm" or "xml" or "xaml" or "svg" => "html",
                "vue" => "vue",
                "cs" or "csproj" => "cs",
                "py" => "py",
                "rs" => "rs",
                "go" => "go",
                "java" or "kt" => "java",
                "json" or "jsonc" => "json",
                "yml" or "yaml" or "toml" or "ini" => "yaml",
                "md" or "mdx" => "md",
                "sh" or "bash" or "zsh" or "ps1" or "bat" => "cmd",
                "sql" => "sql",
                _ => null,
            };
        }

        return null;
    }

    private static string InferLanguageFromFilename(string title)
    {
        var dot = title.LastIndexOf('.');
        if (dot < 0 || dot + 1 >= title.Length)
        {
            return string.Empty;
        }

        return title[(dot + 1)..].Trim().ToLowerInvariant() switch
        {
            "mts" or "cts" => "ts",
            "mjs" or "cjs" => "js",
            var ext => ext,
        };
    }

    private static void ParseLineRangeList(string spec, HashSet<int> target)
    {
        foreach (var part in spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = part.IndexOf('-');
            if (dash > 0)
            {
                if (int.TryParse(part[..dash].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) &&
                    int.TryParse(part[(dash + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
                {
                    var lo = Math.Max(1, Math.Min(start, end));
                    var hi = Math.Min(10_000, Math.Max(start, end));
                    for (var n = lo; n <= hi; n++)
                    {
                        target.Add(n);
                    }
                }
            }
            else if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var single) && single >= 1)
            {
                target.Add(single);
            }
        }
    }

    private static List<List<CodeHighlightToken>> SplitTokensByLine(
        IReadOnlyList<CodeHighlightToken> tokens,
        int expectedLineCount)
    {
        var result = new List<List<CodeHighlightToken>>(Math.Max(1, expectedLineCount));
        for (var i = 0; i < Math.Max(1, expectedLineCount); i++)
        {
            result.Add([]);
        }

        var lineIdx = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            var text = tok.Text;
            var segStart = 0;
            for (var c = 0; c < text.Length; c++)
            {
                if (text[c] == '\n')
                {
                    if (c > segStart && lineIdx < result.Count)
                    {
                        result[lineIdx].Add(new CodeHighlightToken(text[segStart..c], tok.Kind));
                    }

                    lineIdx++;
                    if (lineIdx >= result.Count)
                    {
                        result.Add([]);
                    }

                    segStart = c + 1;
                }
            }

            if (segStart < text.Length && lineIdx < result.Count)
            {
                result[lineIdx].Add(new CodeHighlightToken(text[segStart..], tok.Kind));
            }
        }

        return result;
    }

    [GeneratedRegex(@"\[([^\[\]\r\n]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex BracketTitleRegex();

    [GeneratedRegex(@"\{([0-9,\-\s]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex LineRangeBraceRegex();

    [GeneratedRegex(@":no-line-numbers\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoLineNumbersRegex();

    [GeneratedRegex(@":line-numbers(?:=(\d+))?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LineNumbersRegex();

    // Matches trailing magic comments: `// [!code hl]`, `# [!code focus:3]`, `/* [!code ++] */`, `<!-- [!code error] -->`, `-- [!code warning]`
    [GeneratedRegex(@"\s*(?://|#|/\*+|<!--|--)\s*\[!code\s+(hl|highlight|focus|\+\+|--|warning|error)(?::(\d+))?\]\s*(?:\*/|-->)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MagicCommentRegex();

    [GeneratedRegex(@"!\[([^\]]*)\]\(([^)\s]+)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownImageExtractRegex();
}
