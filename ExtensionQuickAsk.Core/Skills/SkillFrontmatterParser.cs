using System.Text;

namespace ExtensionQuickAsk.Core.Skills;

public sealed record ParsedSkillDocument(
    IReadOnlyDictionary<string, string> Scalars,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Lists,
    string Body);

/// <summary>
/// Pure-managed, reflection-free (AOT/trim-safe) YAML frontmatter parser and conditional
/// block evaluator (<c>&lt;!-- @if flag:... --&gt;</c> ... <c>&lt;!-- @endif --&gt;</c>)
/// for embedded built-in <c>SKILL.md</c> and <c>references/*.md</c> assets.
/// </summary>
public static class SkillFrontmatterParser
{
    private const string IfDirectivePrefix = "<!-- @if flag:";
    private const string EndIfDirective = "<!-- @endif -->";

    public static ParsedSkillDocument Parse(string rawMarkdown)
    {
        var scalars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lists = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(rawMarkdown))
        {
            return new ParsedSkillDocument(scalars, lists, string.Empty);
        }

        var normalized = rawMarkdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (normalized.Length > 0 && normalized[0] == '\uFEFF')
        {
            normalized = normalized[1..];
        }

        var lines = normalized.Split('\n');
        if (lines.Length < 3 || !string.Equals(lines[0].Trim(), "---", StringComparison.Ordinal))
        {
            return new ParsedSkillDocument(scalars, lists, normalized.Trim());
        }

        var closingIndex = -1;
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.Equals(lines[i].Trim(), "---", StringComparison.Ordinal))
            {
                closingIndex = i;
                break;
            }
        }

        if (closingIndex < 0)
        {
            return new ParsedSkillDocument(scalars, lists, normalized.Trim());
        }

        var listBuffers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? activeListKey = null;

        for (var i = 1; i < closingIndex; i++)
        {
            var rawLine = lines[i];
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (activeListKey is not null && trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                var item = Unquote(trimmed[2..].Trim());
                if (!string.IsNullOrEmpty(item))
                {
                    listBuffers[activeListKey].Add(item);
                }

                continue;
            }

            activeListKey = null;
            var colonIdx = trimmed.IndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            var key = trimmed[..colonIdx].Trim();
            var valuePart = trimmed[(colonIdx + 1)..].Trim();
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            if (string.IsNullOrEmpty(valuePart))
            {
                // Multi-line YAML dash list starts on subsequent lines
                if (!listBuffers.TryGetValue(key, out var buf))
                {
                    buf = [];
                    listBuffers[key] = buf;
                }

                activeListKey = key;
                continue;
            }

            if (valuePart.StartsWith('[') && valuePart.EndsWith(']'))
            {
                var parsedItems = ParseInlineFlowList(valuePart[1..^1]);
                listBuffers[key] = parsedItems;
                continue;
            }

            scalars[key] = Unquote(valuePart);
        }

        foreach (var (k, v) in listBuffers)
        {
            lists[k] = v;
        }

        var body = closingIndex + 1 < lines.Length
            ? string.Join('\n', lines, closingIndex + 1, lines.Length - closingIndex - 1).Trim()
            : string.Empty;

        return new ParsedSkillDocument(scalars, lists, body);
    }

    public static string EvaluateConditionalBlocks(string markdown, Func<string, bool> flagEvaluator)
    {
        ArgumentNullException.ThrowIfNull(flagEvaluator);
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var sb = new StringBuilder(normalized.Length);
        var activeStack = new Stack<bool>();
        activeStack.Push(true);

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            if (trimmed.StartsWith(IfDirectivePrefix, StringComparison.OrdinalIgnoreCase) &&
                trimmed.EndsWith("-->", StringComparison.Ordinal))
            {
                var expr = trimmed[IfDirectivePrefix.Length..^3].Trim();
                var parentActive = activeStack.Peek();
                var cond = parentActive && EvaluateFlagExpression(expr, flagEvaluator);
                activeStack.Push(cond);
                continue;
            }

            if (string.Equals(trimmed, EndIfDirective, StringComparison.OrdinalIgnoreCase))
            {
                if (activeStack.Count > 1)
                {
                    activeStack.Pop();
                }

                continue;
            }

            if (activeStack.Peek())
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                sb.Append(line);
            }
        }

        return CollapseExcessBlankLines(sb.ToString()).Trim();
    }

    public static bool EvaluateFlagExpression(string expression, Func<string, bool> flagEvaluator)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return true;
        }

        // Support OR ("||") at top level, AND ("&&") inside each branch, and optional leading "!"
        var orBranches = expression.Split("||", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var branch in orBranches)
        {
            var andTerms = branch.Split("&&", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var branchOk = true;
            foreach (var rawTerm in andTerms)
            {
                var term = rawTerm.Trim();
                if (string.IsNullOrEmpty(term))
                {
                    continue;
                }

                var negate = term[0] == '!';
                var flagName = negate ? term[1..].Trim() : term;
                var value = flagEvaluator(flagName);
                if (negate ? value : !value)
                {
                    branchOk = false;
                    break;
                }
            }

            if (branchOk)
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> ParseInlineFlowList(string inner)
    {
        var items = new List<string>();
        if (string.IsNullOrWhiteSpace(inner))
        {
            return items;
        }

        var current = new StringBuilder();
        char quoteChar = '\0';
        var escaped = false;

        for (var i = 0; i < inner.Length; i++)
        {
            var ch = inner[i];
            if (escaped)
            {
                current.Append(ch);
                escaped = false;
                continue;
            }

            if (ch == '\\' && quoteChar != '\0')
            {
                escaped = true;
                continue;
            }

            if (quoteChar != '\0')
            {
                if (ch == quoteChar)
                {
                    quoteChar = '\0';
                }
                else
                {
                    current.Append(ch);
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                quoteChar = ch;
                continue;
            }

            if (ch == ',')
            {
                var token = current.ToString().Trim();
                if (!string.IsNullOrEmpty(token))
                {
                    items.Add(token);
                }

                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        var tail = current.ToString().Trim();
        if (!string.IsNullOrEmpty(tail))
        {
            items.Add(tail);
        }

        return items;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 &&
            ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\'", "'", StringComparison.Ordinal);
        }

        return value;
    }

    private static string CollapseExcessBlankLines(string text)
    {
        var sb = new StringBuilder(text.Length);
        var consecutiveNewlines = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\n')
            {
                consecutiveNewlines++;
                if (consecutiveNewlines <= 2)
                {
                    sb.Append(ch);
                }
            }
            else
            {
                consecutiveNewlines = 0;
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }
}
