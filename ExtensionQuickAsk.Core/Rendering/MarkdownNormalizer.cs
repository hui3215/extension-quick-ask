using System.Text;
using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record MarkdownNormalizationOptions(
    bool NormalizeMathDelimiters = true,
    bool ConvertInlineMathToUnicode = true,
    bool DowngradeHtmlTags = true,
    bool NormalizeListIndentation = true,
    bool JoinCjkSoftLineBreaks = true)
{
    public static MarkdownNormalizationOptions Default { get; } = new();
}

public sealed record MarkdownNormalizationStats(
    int MathDelimitersConverted,
    int InlineMathConverted,
    int HtmlTagsDowngraded,
    int ListLinesNormalized,
    int SoftBreaksJoined)
{
    public int TotalChanges =>
        MathDelimitersConverted + InlineMathConverted + HtmlTagsDowngraded + ListLinesNormalized + SoftBreaksJoined;
}

public sealed record MarkdownNormalizationResult(
    string NormalizedMarkdown,
    MarkdownNormalizationStats Stats);

/// <summary>
/// Pre-processing normalization layer (Spec 3.3 &amp; 11.2 #14) applied outside fenced code blocks
/// and inline code spans: unifies LaTeX delimiters, converts simple inline math to crisp Unicode,
/// downgrades unsupported HTML tags, normalizes nested list indentation, and joins CJK soft line breaks.
/// </summary>
public static partial class MarkdownNormalizer
{
    private static readonly Dictionary<string, string> LatexSymbols = new(StringComparer.Ordinal)
    {
        // Lowercase Greek
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ",
        ["epsilon"] = "ε", ["varepsilon"] = "ε", ["zeta"] = "ζ", ["eta"] = "η",
        ["theta"] = "θ", ["vartheta"] = "ϑ", ["iota"] = "ι", ["kappa"] = "κ",
        ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν", ["xi"] = "ξ",
        ["pi"] = "π", ["rho"] = "ρ", ["sigma"] = "σ", ["tau"] = "τ",
        ["upsilon"] = "υ", ["phi"] = "φ", ["varphi"] = "φ", ["chi"] = "χ",
        ["psi"] = "ψ", ["omega"] = "ω",

        // Uppercase Greek
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ",
        ["Xi"] = "Ξ", ["Pi"] = "Π", ["Sigma"] = "Σ", ["Upsilon"] = "Υ",
        ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",

        // Operators, relations, arrows & sets
        ["le"] = "≤", ["leq"] = "≤", ["ge"] = "≥", ["geq"] = "≥",
        ["ne"] = "≠", ["neq"] = "≠", ["approx"] = "≈", ["equiv"] = "≡",
        ["sim"] = "∼", ["simeq"] = "≃", ["cong"] = "≅", ["propto"] = "∝",
        ["pm"] = "±", ["mp"] = "∓", ["times"] = "×", ["cdot"] = "·",
        ["div"] = "÷", ["circ"] = "∘", ["bullet"] = "•", ["star"] = "⋆",
        ["infty"] = "∞", ["partial"] = "∂", ["nabla"] = "∇",
        ["sum"] = "∑", ["prod"] = "∏", ["int"] = "∫",
        ["forall"] = "∀", ["exists"] = "∃", ["nexists"] = "∄",
        ["in"] = "∈", ["notin"] = "∉", ["ni"] = "∋",
        ["subset"] = "⊂", ["subseteq"] = "⊆", ["supset"] = "⊃", ["supseteq"] = "⊇",
        ["cup"] = "∪", ["cap"] = "∩", ["emptyset"] = "∅", ["varnothing"] = "∅",
        ["land"] = "∧", ["lor"] = "∨", ["lnot"] = "¬", ["neg"] = "¬",
        ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←", ["leftrightarrow"] = "↔",
        ["Rightarrow"] = "⇒", ["Leftarrow"] = "⇐", ["Leftrightarrow"] = "⇔", ["iff"] = "⇔",
        ["mapsto"] = "↦", ["implies"] = "⇒",
        ["cdots"] = "⋯", ["ldots"] = "…", ["dots"] = "…",
        ["degree"] = "°", ["angle"] = "∠", ["perp"] = "⊥", ["parallel"] = "∥",
        ["ell"] = "ℓ", ["hbar"] = "ℏ", ["Re"] = "ℜ", ["Im"] = "ℑ",
    };

    private static readonly Dictionary<char, char> SuperscriptMap = new()
    {
        ['0'] = '⁰', ['1'] = '¹', ['2'] = '²', ['3'] = '³', ['4'] = '⁴',
        ['5'] = '⁵', ['6'] = '⁶', ['7'] = '⁷', ['8'] = '⁸', ['9'] = '⁹',
        ['+'] = '⁺', ['-'] = '⁻', ['='] = '⁼', ['('] = '⁽', [')'] = '⁾',
        ['a'] = 'ᵃ', ['b'] = 'ᵇ', ['c'] = 'ᶜ', ['d'] = 'ᵈ', ['e'] = 'ᵉ',
        ['f'] = 'ᶠ', ['g'] = 'ᵍ', ['h'] = 'ʰ', ['i'] = 'ⁱ', ['j'] = 'ʲ',
        ['k'] = 'ᵏ', ['l'] = 'ˡ', ['m'] = 'ᵐ', ['n'] = 'ⁿ', ['o'] = 'ᵒ',
        ['p'] = 'ᵖ', ['r'] = 'ʳ', ['s'] = 'ˢ', ['t'] = 'ᵗ', ['u'] = 'ᵘ',
        ['v'] = 'ᵛ', ['w'] = 'ʷ', ['x'] = 'ˣ', ['y'] = 'ʸ', ['z'] = 'ᶻ',
        ['T'] = 'ᵀ',
    };

    private static readonly Dictionary<char, char> SubscriptMap = new()
    {
        ['0'] = '₀', ['1'] = '₁', ['2'] = '₂', ['3'] = '₃', ['4'] = '₄',
        ['5'] = '₅', ['6'] = '₆', ['7'] = '₇', ['8'] = '₈', ['9'] = '₉',
        ['+'] = '₊', ['-'] = '₋', ['='] = '₌', ['('] = '₍', [')'] = '₎',
        ['a'] = 'ₐ', ['e'] = 'ₑ', ['h'] = 'ₕ', ['i'] = 'ᵢ', ['j'] = 'ⱼ',
        ['k'] = 'ₖ', ['l'] = 'ₗ', ['m'] = 'ₘ', ['n'] = 'ₙ', ['o'] = 'ₒ',
        ['p'] = 'ₚ', ['r'] = 'ᵣ', ['s'] = 'ₛ', ['t'] = 'ₜ', ['u'] = 'ᵤ',
        ['v'] = 'ᵥ', ['x'] = 'ₓ',
    };

    public static MarkdownNormalizationResult Normalize(string? markdown, MarkdownNormalizationOptions? options = null)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return new MarkdownNormalizationResult(string.Empty, new MarkdownNormalizationStats(0, 0, 0, 0, 0));
        }

        var opts = options ?? MarkdownNormalizationOptions.Default;
        var text = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        var mathDelimiters = 0;
        var inlineMath = 0;
        var htmlTags = 0;
        var listLines = 0;
        var softBreaks = 0;

        // Split into alternating fenced-code and prose chunks so code fences are NEVER touched.
        var chunks = SplitPreservingFences(text);
        var output = new StringBuilder(text.Length + 64);

        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            if (chunk.IsFence)
            {
                output.Append(chunk.Text);
                continue;
            }

            var prose = chunk.Text;

            if (opts.DowngradeHtmlTags)
            {
                prose = DowngradeBlockDetailsTags(prose, ref htmlTags);
            }

            if (opts.NormalizeMathDelimiters)
            {
                prose = NormalizeDisplayMathDelimiters(prose, ref mathDelimiters);
                prose = NormalizeInlineMathDelimiters(prose, ref mathDelimiters);
            }

            if (opts.DowngradeHtmlTags)
            {
                prose = DowngradeInlineHtmlTags(prose, ref htmlTags);
            }

            if (opts.ConvertInlineMathToUnicode)
            {
                prose = ConvertInlineMathSpans(prose, ref inlineMath);
            }

            if (opts.NormalizeListIndentation)
            {
                prose = NormalizeNestedListIndentation(prose, ref listLines);
            }

            if (opts.JoinCjkSoftLineBreaks)
            {
                prose = JoinSoftLineBreaks(prose, ref softBreaks);
            }

            output.Append(prose);
        }

        return new MarkdownNormalizationResult(
            output.ToString(),
            new MarkdownNormalizationStats(mathDelimiters, inlineMath, htmlTags, listLines, softBreaks));
    }

    public static bool TryConvertLatexToUnicode(string latex, out string unicode)
    {
        unicode = string.Empty;
        if (string.IsNullOrWhiteSpace(latex))
        {
            return false;
        }

        var working = latex.Trim();

        // Reject multi-line / complex environments immediately
        if (working.Contains(@"\begin{", StringComparison.Ordinal) ||
            working.Contains(@"\left", StringComparison.Ordinal) ||
            working.Contains(@"\right", StringComparison.Ordinal) ||
            working.Contains(@"\underbrace", StringComparison.Ordinal) ||
            working.Contains(@"\overbrace", StringComparison.Ordinal))
        {
            return false;
        }

        // Convert \text{...} / \mathrm{...} / \operatorname{...} to plain content
        working = TextCommandRegex().Replace(working, "$1");

        // Convert \sqrt{x} -> √x or √(expr)
        working = SqrtCommandRegex().Replace(working, m =>
        {
            var inner = m.Groups[1].Value.Trim();
            return inner.Length == 1 || (inner.StartsWith('\\') && !inner.Contains(' ', StringComparison.Ordinal))
                ? "√" + inner
                : "√(" + inner + ")";
        });

        // Convert simple \frac{a}{b} -> a⁄b (or (a)/(b) for compound terms)
        working = SimpleFracRegex().Replace(working, m =>
        {
            var num = m.Groups[1].Value.Trim();
            var den = m.Groups[2].Value.Trim();
            var simpleNum = num.Length <= 2 && !num.Contains(' ', StringComparison.Ordinal);
            var simpleDen = den.Length <= 2 && !den.Contains(' ', StringComparison.Ordinal);
            return simpleNum && simpleDen ? $"{num}⁄{den}" : $"({num})/({den})";
        });

        // Replace thin spaces \, \; \: \! \quad
        working = LatexSpacingRegex().Replace(working, " ");

        // Replace known \command symbols
        var unknownCommand = false;
        working = LatexCommandRegex().Replace(working, m =>
        {
            var cmd = m.Groups[1].Value;
            if (LatexSymbols.TryGetValue(cmd, out var sym))
            {
                return sym;
            }

            unknownCommand = true;
            return m.Value;
        });

        if (unknownCommand)
        {
            return false;
        }

        // Convert superscripts ^{...} or ^x and subscripts _{...} or _x
        var sb = new StringBuilder(working.Length);
        var idx = 0;
        while (idx < working.Length)
        {
            var c = working[idx];
            if ((c == '^' || c == '_') && idx + 1 < working.Length)
            {
                var map = c == '^' ? SuperscriptMap : SubscriptMap;
                string group;
                int nextIdx;
                if (working[idx + 1] == '{')
                {
                    var close = FindMatchingBrace(working, idx + 1);
                    if (close < 0)
                    {
                        return false;
                    }

                    group = working[(idx + 2)..close];
                    nextIdx = close + 1;
                }
                else
                {
                    group = working.Substring(idx + 1, 1);
                    nextIdx = idx + 2;
                }

                if (!TryMapScriptChars(group, map, out var mapped))
                {
                    return false;
                }

                sb.Append(mapped);
                idx = nextIdx;
                continue;
            }

            if (c is '{' or '}')
            {
                idx++;
                continue;
            }

            sb.Append(c);
            idx++;
        }

        var finalText = MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
        if (string.IsNullOrEmpty(finalText))
        {
            return false;
        }

        unicode = finalText;
        return true;
    }

    private static string NormalizeDisplayMathDelimiters(string prose, ref int count)
    {
        var localCount = 0;
        var updated = TransformOutsideInlineCode(prose, segment =>
            DisplayBracketMathRegex().Replace(segment, m =>
            {
                localCount++;
                var body = m.Groups[1].Value.Trim();
                return $"\n$$\n{body}\n$$\n";
            }));
        count += localCount;
        return updated;
    }

    private static string NormalizeInlineMathDelimiters(string prose, ref int count)
    {
        var localCount = 0;
        var updated = TransformOutsideInlineCode(prose, segment =>
            InlineParenMathRegex().Replace(segment, m =>
            {
                localCount++;
                var body = m.Groups[1].Value.Trim();
                return $"${body}$";
            }));
        count += localCount;
        return updated;
    }

    private static string DowngradeBlockDetailsTags(string prose, ref int count)
    {
        var localCount = 0;
        var updated = DetailsBlockRegex().Replace(prose, m =>
        {
            localCount++;
            var summary = m.Groups[1].Value.Trim();
            var body = m.Groups[2].Value.Trim();
            return string.IsNullOrEmpty(summary)
                ? body
                : $"**{summary}**\n\n{body}";
        });
        count += localCount;
        return updated;
    }

    private static string DowngradeInlineHtmlTags(string prose, ref int count)
    {
        var lines = prose.Split('\n');
        var localCount = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.Contains('<', StringComparison.Ordinal))
            {
                continue;
            }

            var isTableRow = line.TrimStart().StartsWith('|');
            lines[i] = TransformOutsideInlineCode(line, seg =>
            {
                var current = KbdTagRegex().Replace(seg, m =>
                {
                    localCount++;
                    var inner = m.Groups[1].Value.Trim();
                    return $"`{inner}`";
                });

                current = SubTagRegex().Replace(current, m =>
                {
                    localCount++;
                    var inner = m.Groups[1].Value.Trim();
                    return TryMapScriptChars(inner, SubscriptMap, out var mapped) ? mapped : $"_({inner})";
                });

                current = SupTagRegex().Replace(current, m =>
                {
                    localCount++;
                    var inner = m.Groups[1].Value.Trim();
                    return TryMapScriptChars(inner, SuperscriptMap, out var mapped) ? mapped : $"^({inner})";
                });

                current = BrTagRegex().Replace(current, _ =>
                {
                    localCount++;
                    return isTableRow ? " / " : "  \n";
                });

                return current;
            });
        }

        count += localCount;
        return string.Join('\n', lines);
    }

    private static string ConvertInlineMathSpans(string prose, ref int count)
    {
        var lines = prose.Split('\n');
        var inDisplayMath = false;
        var localCount = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("$$", StringComparison.Ordinal))
            {
                if (trimmed == "$$" || !trimmed.EndsWith("$$", StringComparison.Ordinal) || trimmed.Length == 2)
                {
                    inDisplayMath = !inDisplayMath;
                }

                continue;
            }

            if (inDisplayMath || !lines[i].Contains('$', StringComparison.Ordinal))
            {
                continue;
            }

            lines[i] = TransformOutsideInlineCode(lines[i], seg => ReplaceInlineDollarMath(seg, ref localCount));
        }

        count += localCount;
        return string.Join('\n', lines);
    }

    private static string ReplaceInlineDollarMath(string segment, ref int count)
    {
        var sb = new StringBuilder(segment.Length);
        var i = 0;
        var len = segment.Length;

        while (i < len)
        {
            if (segment[i] == '\\' && i + 1 < len && segment[i + 1] == '$')
            {
                sb.Append("\\$");
                i += 2;
                continue;
            }

            if (segment[i] == '$')
            {
                // Skip $$ display math
                if (i + 1 < len && segment[i + 1] == '$')
                {
                    sb.Append("$$");
                    i += 2;
                    continue;
                }

                // Opening $ must not be followed by whitespace
                if (i + 1 < len && !char.IsWhiteSpace(segment[i + 1]))
                {
                    var close = FindClosingInlineDollar(segment, i + 1);
                    if (close > i + 1)
                    {
                        var inner = segment[(i + 1)..close];
                        if (!LooksLikeCurrency(inner) && TryConvertLatexToUnicode(inner, out var unicode))
                        {
                            sb.Append(unicode);
                            count++;
                            i = close + 1;
                            continue;
                        }
                    }
                }
            }

            sb.Append(segment[i]);
            i++;
        }

        return sb.ToString();
    }

    private static int FindClosingInlineDollar(string text, int start)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '$')
            {
                if (i + 1 < text.Length && text[i + 1] == '$')
                {
                    return -1;
                }

                if (!char.IsWhiteSpace(text[i - 1]))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static bool LooksLikeCurrency(string inner)
    {
        // Guard against "$100 to $200" or "$5.00" being mistaken for math
        var trimmed = inner.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (char.IsAsciiDigit(trimmed[0]) && trimmed.Contains(' ', StringComparison.Ordinal) &&
            !trimmed.Contains('\\', StringComparison.Ordinal) &&
            !trimmed.Contains('^', StringComparison.Ordinal) &&
            !trimmed.Contains('_', StringComparison.Ordinal) &&
            !trimmed.Contains('=', StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static string NormalizeNestedListIndentation(string prose, ref int count)
    {
        var lines = prose.Split('\n');
        var indentStack = new Stack<(int RawVisualIndent, int TargetIndent, int ChildContentIndent)>();
        var localCount = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                indentStack.Clear();
                continue;
            }

            var match = ListItemLineRegex().Match(line);
            if (!match.Success)
            {
                // Continuation lines that are indented do not reset list stack
                if (line[0] is not ' ' and not '\t')
                {
                    indentStack.Clear();
                }

                continue;
            }

            var rawIndentStr = match.Groups[1].Value;
            var visualIndent = ComputeVisualIndent(rawIndentStr);
            var markerAndRest = match.Groups[2].Value;

            while (indentStack.Count > 0 && visualIndent < indentStack.Peek().RawVisualIndent)
            {
                indentStack.Pop();
            }

            int targetIndent;
            if (indentStack.Count == 0)
            {
                targetIndent = 0;
                indentStack.Push((visualIndent, targetIndent, targetIndent + ComputeListMarkerWidth(markerAndRest)));
            }
            else if (visualIndent > indentStack.Peek().RawVisualIndent)
            {
                targetIndent = indentStack.Peek().ChildContentIndent;
                indentStack.Push((visualIndent, targetIndent, targetIndent + ComputeListMarkerWidth(markerAndRest)));
            }
            else
            {
                var sameLevel = indentStack.Pop();
                targetIndent = sameLevel.TargetIndent;
                indentStack.Push((visualIndent, targetIndent, targetIndent + ComputeListMarkerWidth(markerAndRest)));
            }

            var normalizedLine = new string(' ', targetIndent) + markerAndRest;
            if (!string.Equals(normalizedLine, line, StringComparison.Ordinal))
            {
                lines[i] = normalizedLine;
                localCount++;
            }
        }

        count += localCount;
        return string.Join('\n', lines);
    }

    private static int ComputeListMarkerWidth(string markerAndRest)
    {
        // CommonMark requires child lists under `1. ` to be indented >= 3 spaces (`10. ` >= 4 spaces),
        // while bullet lists `- ` require 2 spaces.
        var idx = 0;
        while (idx < markerAndRest.Length && char.IsAsciiDigit(markerAndRest[idx]))
        {
            idx++;
        }

        if (idx > 0 && idx + 1 < markerAndRest.Length && markerAndRest[idx] is '.' or ')' && markerAndRest[idx + 1] == ' ')
        {
            return idx + 2;
        }

        return 2;
    }

    private static string JoinSoftLineBreaks(string prose, ref int count)
    {
        var lines = prose.Split('\n');
        if (lines.Length < 2)
        {
            return prose;
        }

        var sb = new StringBuilder(prose.Length);
        var inDisplayMath = false;
        var localCount = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var current = lines[i];
            var trimmedCurrent = current.Trim();
            if (trimmedCurrent == "$$")
            {
                inDisplayMath = !inDisplayMath;
            }

            sb.Append(current);

            if (i + 1 >= lines.Length)
            {
                break;
            }

            var next = lines[i + 1];
            if (!inDisplayMath && ShouldJoinSoftBreak(current, next))
            {
                var lastChar = LastNonSpaceChar(current);
                var firstChar = FirstNonSpaceChar(next);
                var nextTrimmed = next.TrimStart();

                if (IsCjkChar(lastChar) && IsCjkChar(firstChar))
                {
                    // Spec 11.2 #14: CJK-to-CJK soft line breaks join directly with zero space
                    sb.Append(nextTrimmed);
                }
                else
                {
                    sb.Append(' ').Append(nextTrimmed);
                }

                // Consume the joined line; continue chaining if subsequent lines also soft-break
                localCount++;
                i++;
                while (i + 1 < lines.Length && ShouldJoinSoftBreak(lines[i], lines[i + 1]))
                {
                    var prevChar = LastNonSpaceChar(lines[i]);
                    var nextChar = FirstNonSpaceChar(lines[i + 1]);
                    var tail = lines[i + 1].TrimStart();
                    if (IsCjkChar(prevChar) && IsCjkChar(nextChar))
                    {
                        sb.Append(tail);
                    }
                    else
                    {
                        sb.Append(' ').Append(tail);
                    }

                    localCount++;
                    i++;
                }

                if (i + 1 < lines.Length)
                {
                    sb.Append('\n');
                }

                continue;
            }

            sb.Append('\n');
        }

        count += localCount;
        return sb.ToString();
    }

    private static bool ShouldJoinSoftBreak(string current, string next)
    {
        if (string.IsNullOrWhiteSpace(current) || string.IsNullOrWhiteSpace(next))
        {
            return false;
        }

        // Preserve explicit Markdown hard line breaks (trailing two spaces or backslash)
        if (current.EndsWith("  ", StringComparison.Ordinal) || current.EndsWith('\\'))
        {
            return false;
        }

        if (IsStructuralMarkdownLine(current) || IsStructuralMarkdownLine(next))
        {
            return false;
        }

        return true;
    }

    private static bool IsStructuralMarkdownLine(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0)
        {
            return true;
        }

        var c = trimmed[0];
        if (c is '#' or '>' or '|' or '`' or '~')
        {
            return true;
        }

        if (trimmed.StartsWith("$$", StringComparison.Ordinal) ||
            trimmed.StartsWith(":::", StringComparison.Ordinal) ||
            trimmed.StartsWith("![", StringComparison.Ordinal) ||
            trimmed.StartsWith("---", StringComparison.Ordinal) ||
            trimmed.StartsWith("***", StringComparison.Ordinal) ||
            trimmed.StartsWith("___", StringComparison.Ordinal) ||
            trimmed.StartsWith("===", StringComparison.Ordinal) ||
            trimmed.StartsWith("<details", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("</details", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (ListItemLineRegex().IsMatch(line))
        {
            return true;
        }

        // Reference link definition
        if (c == '[' && trimmed.Contains("]:", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static char LastNonSpaceChar(string s)
    {
        for (var i = s.Length - 1; i >= 0; i--)
        {
            if (!char.IsWhiteSpace(s[i]))
            {
                return s[i];
            }
        }

        return '\0';
    }

    private static char FirstNonSpaceChar(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (!char.IsWhiteSpace(s[i]))
            {
                return s[i];
            }
        }

        return '\0';
    }

    private static bool IsCjkChar(char c) =>
        (c >= '\u4E00' && c <= '\u9FFF') ||
        (c >= '\u3400' && c <= '\u4DBF') ||
        (c >= '\u3000' && c <= '\u303F') ||
        (c >= '\uFF00' && c <= '\uFFEF');

    private static int ComputeVisualIndent(string indent)
    {
        var cols = 0;
        for (var i = 0; i < indent.Length; i++)
        {
            cols += indent[i] == '\t' ? 4 : 1;
        }

        return cols;
    }

    private static bool TryMapScriptChars(string text, Dictionary<char, char> map, out string mapped)
    {
        mapped = string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (!map.TryGetValue(text[i], out var sub))
            {
                return false;
            }

            sb.Append(sub);
        }

        mapped = sb.ToString();
        return true;
    }

    private static int FindMatchingBrace(string text, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string TransformOutsideInlineCode(string text, Func<string, string> transformer)
    {
        if (!text.Contains('`', StringComparison.Ordinal))
        {
            return transformer(text);
        }

        var sb = new StringBuilder(text.Length + 16);
        var i = 0;
        var plainStart = 0;
        var len = text.Length;

        while (i < len)
        {
            if (text[i] != '`')
            {
                i++;
                continue;
            }

            var tickStart = i;
            while (i < len && text[i] == '`')
            {
                i++;
            }

            var tickLen = i - tickStart;
            var closeIdx = FindClosingBackticks(text, i, tickLen);
            if (closeIdx < 0)
            {
                continue;
            }

            if (tickStart > plainStart)
            {
                sb.Append(transformer(text[plainStart..tickStart]));
            }

            var spanEnd = closeIdx + tickLen;
            sb.Append(text, tickStart, spanEnd - tickStart);
            i = spanEnd;
            plainStart = spanEnd;
        }

        if (plainStart < len)
        {
            sb.Append(transformer(text[plainStart..]));
        }

        return sb.ToString();
    }

    private static int FindClosingBackticks(string text, int start, int tickLen)
    {
        var i = start;
        var len = text.Length;
        while (i < len)
        {
            if (text[i] == '`')
            {
                var runStart = i;
                while (i < len && text[i] == '`')
                {
                    i++;
                }

                if (i - runStart == tickLen)
                {
                    return runStart;
                }
            }
            else
            {
                i++;
            }
        }

        return -1;
    }

    private static List<(bool IsFence, string Text)> SplitPreservingFences(string text)
    {
        var lines = text.Split('\n');
        var chunks = new List<(bool IsFence, string Text)>();
        var current = new StringBuilder();
        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var suffix = i + 1 < lines.Length ? "\n" : string.Empty;

            if (!inFence && TryMatchFenceOpen(line, out var ch, out var count))
            {
                if (current.Length > 0)
                {
                    chunks.Add((false, current.ToString()));
                    current.Clear();
                }

                inFence = true;
                fenceChar = ch;
                fenceLen = count;
                current.Append(line).Append(suffix);
                continue;
            }

            if (inFence)
            {
                current.Append(line).Append(suffix);
                if (IsFenceClose(line, fenceChar, fenceLen))
                {
                    chunks.Add((true, current.ToString()));
                    current.Clear();
                    inFence = false;
                    fenceChar = '\0';
                    fenceLen = 0;
                }

                continue;
            }

            current.Append(line).Append(suffix);
        }

        if (current.Length > 0)
        {
            chunks.Add((inFence, current.ToString()));
        }

        return chunks;
    }

    private static bool TryMatchFenceOpen(string line, out char fenceChar, out int fenceLen)
    {
        fenceChar = '\0';
        fenceLen = 0;

        var idx = 0;
        var spaces = 0;
        while (idx < line.Length && line[idx] == ' ' && spaces < 3)
        {
            idx++;
            spaces++;
        }

        if (idx >= line.Length || (line[idx] != '`' && line[idx] != '~'))
        {
            return false;
        }

        var ch = line[idx];
        var count = 0;
        while (idx + count < line.Length && line[idx + count] == ch)
        {
            count++;
        }

        if (count < 3)
        {
            return false;
        }

        if (ch == '`' && line[(idx + count)..].Contains('`', StringComparison.Ordinal))
        {
            return false;
        }

        fenceChar = ch;
        fenceLen = count;
        return true;
    }

    private static bool IsFenceClose(string line, char fenceChar, int minLen)
    {
        var idx = 0;
        var spaces = 0;
        while (idx < line.Length && line[idx] == ' ' && spaces < 3)
        {
            idx++;
            spaces++;
        }

        var count = 0;
        while (idx + count < line.Length && line[idx + count] == fenceChar)
        {
            count++;
        }

        return count >= minLen && string.IsNullOrWhiteSpace(line[(idx + count)..]);
    }

    [GeneratedRegex(@"\\\[([\s\S]+?)\\\]", RegexOptions.CultureInvariant)]
    private static partial Regex DisplayBracketMathRegex();

    [GeneratedRegex(@"\\\((.+?)\\\)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineParenMathRegex();

    [GeneratedRegex(@"<details\b[^>]*>\s*<summary\b[^>]*>([\s\S]*?)</summary>([\s\S]*?)</details>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DetailsBlockRegex();

    [GeneratedRegex(@"<kbd\b[^>]*>([^<]+)</kbd>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KbdTagRegex();

    [GeneratedRegex(@"<sub\b[^>]*>([^<]+)</sub>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SubTagRegex();

    [GeneratedRegex(@"<sup\b[^>]*>([^<]+)</sup>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SupTagRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"^([ \t]*)((?:[-*+]|\d+[.)])\s+.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ListItemLineRegex();

    [GeneratedRegex(@"\\(?:text|mathrm|operatorname|mathbf)\{([^{}]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex TextCommandRegex();

    [GeneratedRegex(@"\\sqrt\{([^{}]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex SqrtCommandRegex();

    [GeneratedRegex(@"\\frac\{([^{}]+)\}\{([^{}]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex SimpleFracRegex();

    [GeneratedRegex(@"\\(?:,|;|:|!|quad|qquad)", RegexOptions.CultureInvariant)]
    private static partial Regex LatexSpacingRegex();

    [GeneratedRegex(@"\\([A-Za-z]+)", RegexOptions.CultureInvariant)]
    private static partial Regex LatexCommandRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();
}
