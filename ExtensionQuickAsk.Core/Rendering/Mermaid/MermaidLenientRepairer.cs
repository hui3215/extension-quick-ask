using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public sealed record LenientRepairEdit(
    int LineNumber,
    string RuleId,
    string Summary);

public sealed record LenientRepairResult(
    string RepairedSource,
    IReadOnlyList<LenientRepairEdit> Edits)
{
    public bool WasRepaired => Edits.Count > 0;

    public string FormatNotice()
    {
        if (Edits.Count == 0)
        {
            return string.Empty;
        }

        var lines = Edits.Select(static e => e.LineNumber).Distinct().OrderBy(static n => n).ToList();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Auto-repaired {Edits.Count} issue(s) (lines {string.Join(", ", lines)})");
    }
}

/// <summary>
/// Token/quote-aware deterministic Mermaid lenient repair engine (Spec §12.1).
/// Only invoked when strict parsing fails; implements rules L1–L11 and last-resort L99.
/// Valid Mermaid diagrams never enter this code path and remain byte-identical.
/// </summary>
public static partial class MermaidLenientRepairer
{
    public const string RuleSetVersion = "len1";
    public const int MaxRepairRounds = 3;

    private static readonly HashSet<string> FlowchartReservedIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "end", "subgraph", "graph", "flowchart", "classDef", "style", "linkStyle", "click",
    };

    public static LenientRepairResult Repair(string rawSource, int? errorLineHint = null)
    {
        var edits = new List<LenientRepairEdit>();
        if (string.IsNullOrWhiteSpace(rawSource))
        {
            return new LenientRepairResult(string.Empty, edits);
        }

        // L6: strip BOM, CRLF, stray code fences, tabs, duplicate leading "mermaid" line
        var working = rawSource.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = working.Split('\n').ToList();

        for (var i = lines.Count - 1; i >= 0; i--)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal) ||
                trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                lines.RemoveAt(i);
                edits.Add(new LenientRepairEdit(i + 1, "L6", "Removed stray code fence"));
            }
        }

        while (lines.Count >= 2 &&
               string.Equals(lines[0].Trim(), "mermaid", StringComparison.OrdinalIgnoreCase))
        {
            lines.RemoveAt(0);
            edits.Add(new LenientRepairEdit(1, "L6", "Removed duplicate leading 'mermaid' line"));
        }

        // L5: Replace fullwidth syntax punctuation outside quoted strings
        for (var i = 0; i < lines.Count; i++)
        {
            var orig = lines[i];
            var replaced = ReplaceFullwidthOutsideQuotes(orig);
            if (!string.Equals(orig, replaced, StringComparison.Ordinal))
            {
                lines[i] = replaced;
                edits.Add(new LenientRepairEdit(i + 1, "L5", "Normalized fullwidth punctuation"));
            }
        }

        // L7: Normalize unclosed <br> tags -> <br/>
        for (var i = 0; i < lines.Count; i++)
        {
            var orig = lines[i];
            var fixedBr = UnclosedBrRegex().Replace(orig, "<br/>");
            if (!string.Equals(orig, fixedBr, StringComparison.Ordinal))
            {
                lines[i] = fixedBr;
                edits.Add(new LenientRepairEdit(i + 1, "L7", "Normalized <br> tag"));
            }
        }

        // L9: Normalize non-standard diagram header declaration on first non-comment line
        var headerLineIdx = FindFirstContentLineIndex(lines);
        var isFlowchart = false;
        var isSequence = false;
        if (headerLineIdx >= 0)
        {
            var h = lines[headerLineIdx].Trim();
            var fixedHeader = NormalizeHeaderDeclaration(h);
            if (!string.Equals(h, fixedHeader, StringComparison.Ordinal))
            {
                lines[headerLineIdx] = fixedHeader;
                edits.Add(new LenientRepairEdit(headerLineIdx + 1, "L9", $"Normalized diagram header to '{fixedHeader}'"));
            }

            var lower = lines[headerLineIdx].Trim().ToLowerInvariant();
            isFlowchart = lower.StartsWith("flowchart", StringComparison.Ordinal) || lower.StartsWith("graph", StringComparison.Ordinal);
            isSequence = lower.StartsWith("sequencediagram", StringComparison.Ordinal);
        }

        if (isFlowchart)
        {
            var subgraphAutoIdx = 0;
            for (var i = headerLineIdx + 1; i < lines.Count; i++)
            {
                var line = lines[i];
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal))
                {
                    continue;
                }

                // L10: Unquoted multi-word subgraph title: `subgraph Render Pipeline` -> `subgraph sg_1["Render Pipeline"]`
                if (trimmed.StartsWith("subgraph ", StringComparison.OrdinalIgnoreCase) &&
                    !trimmed.Contains('[', StringComparison.Ordinal) &&
                    !trimmed.Contains('"', StringComparison.Ordinal))
                {
                    var titleRest = trimmed["subgraph ".Length..].Trim();
                    if (titleRest.Contains(' ', StringComparison.Ordinal) || ContainsNonAscii(titleRest))
                    {
                        var indent = line[..(line.Length - line.TrimStart().Length)];
                        subgraphAutoIdx++;
                        lines[i] = $"{indent}subgraph sg_{subgraphAutoIdx}[\"{titleRest}\"]";
                        edits.Add(new LenientRepairEdit(i + 1, "L10", "Quoted subgraph title"));
                        continue;
                    }
                }

                // L4: Edge variants `-->|label|>` -> `-->|label|` and bare `->` -> `-->`
                var afterL4 = EdgeLabelTrailingArrowRegex().Replace(line, "$1|$2|");
                afterL4 = SingleArrowInFlowchartRegex().Replace(afterL4, "$1-->$2");
                if (!string.Equals(afterL4, line, StringComparison.Ordinal))
                {
                    line = afterL4;
                    edits.Add(new LenientRepairEdit(i + 1, "L4", "Fixed flowchart edge arrow syntax"));
                }

                // L3: `---oOrder` / `---xExport` -> insert space before node ID
                var afterL3 = TouchingMarkerNodeRegex().Replace(line, "$1 $2");
                if (!string.Equals(afterL3, line, StringComparison.Ordinal))
                {
                    line = afterL3;
                    edits.Add(new LenientRepairEdit(i + 1, "L3", "Inserted space after edge marker"));
                }

                // L2: Reserved keyword as node ID (e.g. `--> end[Finish]` or `end[Finish] --> A`)
                var afterL2 = ReplaceReservedNodeIds(line);
                if (!string.Equals(afterL2, line, StringComparison.Ordinal))
                {
                    line = afterL2;
                    edits.Add(new LenientRepairEdit(i + 1, "L2", "Renamed reserved keyword node ID"));
                }

                // L1: Unquoted node label containing parentheses / angle brackets / colons
                var afterL1 = QuoteUnsafeBracketLabels(line);
                if (!string.Equals(afterL1, line, StringComparison.Ordinal))
                {
                    line = afterL1;
                    edits.Add(new LenientRepairEdit(i + 1, "L1", "Quoted node label with special characters"));
                }

                lines[i] = line;
            }
        }
        else if (isSequence)
        {
            for (var i = headerLineIdx + 1; i < lines.Count; i++)
            {
                var line = lines[i];
                var afterL11 = BadSequenceArrowRegex().Replace(line, m => m.Value.StartsWith("--", StringComparison.Ordinal) ? "-->>" : "->>");
                if (!string.Equals(afterL11, line, StringComparison.Ordinal))
                {
                    lines[i] = afterL11;
                    edits.Add(new LenientRepairEdit(i + 1, "L11", "Normalized sequence diagram arrow"));
                }
            }
        }

        // L8: Append missing `end` for unclosed block scopes (subgraph / loop / alt / opt / par / critical / rect)
        var openBlocks = CountUnclosedBlocks(lines, isFlowchart, isSequence);
        for (var k = 0; k < openBlocks; k++)
        {
            lines.Add("end");
            edits.Add(new LenientRepairEdit(lines.Count, "L8", "Appended missing 'end'"));
        }

        // L99: If an explicit failing line hint was provided and no structural fix touched it, excise that line as last resort
        if (errorLineHint is int errLine &&
            edits.Count == 0 &&
            errLine >= 2 &&
            errLine <= lines.Count)
        {
            lines.RemoveAt(errLine - 1);
            edits.Add(new LenientRepairEdit(errLine, "L99", "Removed unparseable line"));
        }

        return new LenientRepairResult(string.Join('\n', lines), edits);
    }

    private static string ReplaceFullwidthOutsideQuotes(string line)
    {
        var sb = new StringBuilder(line.Length + 8);
        var inDouble = false;
        var inSingle = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"' && !inSingle)
            {
                inDouble = !inDouble;
                sb.Append(c);
                continue;
            }

            if (c == '\'' && !inDouble)
            {
                inSingle = !inSingle;
                sb.Append(c);
                continue;
            }

            if (inDouble || inSingle)
            {
                sb.Append(c);
                continue;
            }

            switch (c)
            {
                case '【':
                    sb.Append('[');
                    break;
                case '】':
                    sb.Append(']');
                    break;
                case '（':
                    sb.Append('(');
                    break;
                case '）':
                    sb.Append(')');
                    break;
                case '：':
                    sb.Append(':');
                    break;
                case '；':
                    sb.Append(';');
                    break;
                case '→':
                    sb.Append("-->");
                    break;
                case '←':
                    sb.Append("<--");
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    private static string NormalizeHeaderDeclaration(string header)
    {
        var trimmed = header.Trim();
        if (string.Equals(trimmed, "sequence", StringComparison.OrdinalIgnoreCase))
        {
            return "sequenceDiagram";
        }

        if (string.Equals(trimmed, "classdiagram", StringComparison.OrdinalIgnoreCase))
        {
            return "classDiagram";
        }

        if (string.Equals(trimmed, "state", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "statediagram", StringComparison.OrdinalIgnoreCase))
        {
            return "stateDiagram-v2";
        }

        if (string.Equals(trimmed, "er", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "erdiagram", StringComparison.OrdinalIgnoreCase))
        {
            return "erDiagram";
        }

        if (string.Equals(trimmed, "git", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "gitgraph", StringComparison.OrdinalIgnoreCase))
        {
            return "gitGraph";
        }

        if (trimmed.StartsWith("flowchart ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("graph ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed[(trimmed.IndexOf(' ') + 1)..].Trim();
            var dir = rest.ToLowerInvariant() switch
            {
                "top-down" or "topdown" or "tb" or "td" => "TD",
                "bottom-up" or "bottomup" or "bt" => "BT",
                "left-right" or "leftright" or "lr" => "LR",
                "right-left" or "rightleft" or "rl" => "RL",
                _ => rest,
            };
            var prefix = trimmed.StartsWith("graph", StringComparison.OrdinalIgnoreCase) ? "graph" : "flowchart";
            return $"{prefix} {dir}";
        }

        return trimmed;
    }

    private static string ReplaceReservedNodeIds(string line)
    {
        var trimmed = line.Trim();
        if (string.Equals(trimmed, "end", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("subgraph", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("classDef", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("style ", StringComparison.OrdinalIgnoreCase))
        {
            return line;
        }

        return ReservedNodeIdRegex().Replace(line, m =>
        {
            var id = m.Groups[1].Value;
            if (!FlowchartReservedIds.Contains(id))
            {
                return m.Value;
            }

            var rest = m.Groups[2].Value;
            return $"{id}_node{rest}";
        });
    }

    private static string QuoteUnsafeBracketLabels(string line)
    {
        return UnquotedSquareLabelRegex().Replace(line, m =>
        {
            var id = m.Groups[1].Value;
            var label = m.Groups[2].Value;
            if (label.StartsWith('"') && label.EndsWith('"'))
            {
                return m.Value;
            }

            // Skip shape pairs like ([stadium]), [[subroutine]], [(cylinder)], [/para/], [\para\]
            if ((label.StartsWith('(') && label.EndsWith(')')) ||
                (label.StartsWith('[') && label.EndsWith(']')) ||
                (label.StartsWith('/') && (label.EndsWith('/') || label.EndsWith('\\'))) ||
                (label.StartsWith('\\') && (label.EndsWith('\\') || label.EndsWith('/'))))
            {
                return m.Value;
            }

            if (label.IndexOfAny(['(', ')', '<', '>', ';', ':']) >= 0)
            {
                var escaped = label.Replace("\"", "&quot;", StringComparison.Ordinal);
                return $"{id}[\"{escaped}\"]";
            }

            return m.Value;
        });
    }

    private static int CountUnclosedBlocks(List<string> lines, bool isFlowchart, bool isSequence)
    {
        var depth = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (isFlowchart && t.StartsWith("subgraph ", StringComparison.OrdinalIgnoreCase))
            {
                depth++;
            }
            else if (isSequence &&
                     (t.StartsWith("loop ", StringComparison.OrdinalIgnoreCase) ||
                      t.StartsWith("alt ", StringComparison.OrdinalIgnoreCase) ||
                      t.StartsWith("opt ", StringComparison.OrdinalIgnoreCase) ||
                      t.StartsWith("par ", StringComparison.OrdinalIgnoreCase) ||
                      t.StartsWith("critical ", StringComparison.OrdinalIgnoreCase) ||
                      t.StartsWith("rect ", StringComparison.OrdinalIgnoreCase)))
            {
                depth++;
            }
            else if (string.Equals(t, "end", StringComparison.OrdinalIgnoreCase))
            {
                depth = Math.Max(0, depth - 1);
            }
        }

        return depth;
    }

    private static int FindFirstContentLineIndex(List<string> lines)
    {
        var inFrontmatter = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (i == 0 && t == "---")
            {
                inFrontmatter = true;
                continue;
            }

            if (inFrontmatter)
            {
                if (t == "---")
                {
                    inFrontmatter = false;
                }

                continue;
            }

            if (t.Length == 0 || t.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            return i;
        }

        return -1;
    }

    private static bool ContainsNonAscii(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] > 127)
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"<br\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnclosedBrRegex();

    [GeneratedRegex(@"(-->|-.->|==>)\|([^|]+)\|>", RegexOptions.CultureInvariant)]
    private static partial Regex EdgeLabelTrailingArrowRegex();

    [GeneratedRegex(@"(^|[^-<>=!])->([^>])", RegexOptions.CultureInvariant)]
    private static partial Regex SingleArrowInFlowchartRegex();

    [GeneratedRegex(@"(--[-.=]*|==+)([ox][A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex TouchingMarkerNodeRegex();

    [GeneratedRegex(@"\b(end|subgraph|graph)(\s*[\[\(\{])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedNodeIdRegex();

    [GeneratedRegex(@"\b([A-Za-z_][A-Za-z0-9_]*)\[([^\]\r\n]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex UnquotedSquareLabelRegex();

    [GeneratedRegex(@"-->>>|->>>", RegexOptions.CultureInvariant)]
    private static partial Regex BadSequenceArrowRegex();
}
