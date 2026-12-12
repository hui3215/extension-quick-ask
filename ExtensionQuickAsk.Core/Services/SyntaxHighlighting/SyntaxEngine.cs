using System.Text;
using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Services.SyntaxHighlighting;

internal sealed class KeywordTable
{
    public KeywordTable(
        IEnumerable<string>? keywords = null,
        IEnumerable<string>? builtIns = null,
        IEnumerable<string>? types = null,
        IEnumerable<string>? literals = null,
        bool caseInsensitive = false,
        bool highlightPascalCaseTypes = false,
        bool highlightUpperConstants = false,
        bool highlightFunctionCalls = true,
        bool ignoreAfterDot = true,
        bool allowDollarInIdent = false,
        bool allowHyphenInIdent = false,
        bool allowBangSuffix = false)
    {
        var comparer = caseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        Keywords = keywords is not null ? new HashSet<string>(keywords, comparer) : new HashSet<string>(comparer);
        BuiltIns = builtIns is not null ? new HashSet<string>(builtIns, comparer) : new HashSet<string>(comparer);
        Types = types is not null ? new HashSet<string>(types, comparer) : new HashSet<string>(comparer);
        Literals = literals is not null ? new HashSet<string>(literals, comparer) : new HashSet<string>(comparer);
        CaseInsensitive = caseInsensitive;
        HighlightPascalCaseTypes = highlightPascalCaseTypes;
        HighlightUpperConstants = highlightUpperConstants;
        HighlightFunctionCalls = highlightFunctionCalls;
        IgnoreAfterDot = ignoreAfterDot;
        AllowDollarInIdent = allowDollarInIdent;
        AllowHyphenInIdent = allowHyphenInIdent;
        AllowBangSuffix = allowBangSuffix;
    }

    public HashSet<string> Keywords { get; }

    public HashSet<string> BuiltIns { get; }

    public HashSet<string> Types { get; }

    public HashSet<string> Literals { get; }

    public bool CaseInsensitive { get; }

    public bool HighlightPascalCaseTypes { get; }

    public bool HighlightUpperConstants { get; }

    public bool HighlightFunctionCalls { get; }

    public bool IgnoreAfterDot { get; }

    public bool AllowDollarInIdent { get; }

    public bool AllowHyphenInIdent { get; }

    public bool AllowBangSuffix { get; }
}

internal sealed class SyntaxMode
{
    public CodeTokenKind? Scope { get; init; }

    public CodeTokenKind? BeginScope { get; init; }

    public CodeTokenKind? EndScope { get; init; }

    public Regex? Begin { get; init; }

    public Regex? End { get; init; }

    /// <summary>
    /// Highlight.js END_SAME_AS_BEGIN equivalent: when > 0, the end delimiter is built dynamically
    /// from capture group N of the begin match (e.g. Rust r###"..."### or Bash heredoc EOF).
    /// </summary>
    public int EndSameAsBeginGroup { get; init; }

    /// <summary>
    /// Optional prefix/suffix wrapped around the captured group when EndSameAsBeginGroup > 0.
    /// </summary>
    public string EndSameAsBeginPrefix { get; init; } = string.Empty;

    public string EndSameAsBeginSuffix { get; init; } = string.Empty;

    public bool EndSameAsBeginAtLineStart { get; init; }

    public bool ExcludeBegin { get; init; }

    public bool ExcludeEnd { get; init; }

    public bool ReturnEnd { get; init; }

    public bool AllowSelf { get; init; }

    public string? SubLanguage { get; init; }

    public KeywordTable? Keywords { get; init; }

    /// <summary>
    /// Highlight.js v11 multi-capture scope mapping: maps 1-based regex capture group indices
    /// to distinct token kinds within a single match (e.g. `def foo` -> 1:Keyword, 3:Function).
    /// </summary>
    public IReadOnlyDictionary<int, CodeTokenKind>? MultiScope { get; init; }

    /// <summary>
    /// Highlight.js `on:begin` guard callback; return false to reject a candidate match.
    /// </summary>
    public Func<string, Match, bool>? Validator { get; init; }

    public List<SyntaxMode> Contains { get; init; } = [];

    public int Relevance { get; init; }
}

internal sealed class SyntaxLanguage
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public IReadOnlyList<string> Aliases { get; init; } = [];

    public bool CaseInsensitive { get; init; }

    public KeywordTable? Keywords { get; init; }

    public IReadOnlyList<SyntaxMode> Contains { get; init; } = [];

    /// <summary>
    /// Highlight.js `illegal` pattern used during auto-detection to penalize/disqualify mismatched grammars.
    /// </summary>
    public Regex? Illegal { get; init; }

    /// <summary>
    /// Whether this language participates in automatic detection for untagged fenced blocks.
    /// </summary>
    public bool AutoDetectEnabled { get; init; } = true;
}

internal static class CommonModes
{
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    public static Regex Rx(string pattern, RegexOptions extra = RegexOptions.None) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | extra, RegexTimeout);

    public static readonly SyntaxMode BackslashEscape = new()
    {
        Scope = CodeTokenKind.EscapeSequence,
        Begin = Rx(@"\\(?:u[0-9a-fA-F]{4}|U[0-9a-fA-F]{8}|x[0-9a-fA-F]{2}|u\{[0-9a-fA-F]+\}|[\s\S])"),
        Relevance = 0,
    };

    public static readonly SyntaxMode DocTagTodo = new()
    {
        Scope = CodeTokenKind.DocTag,
        Begin = Rx(@"\b(?:TODO|FIXME|NOTE|BUG|OPTIMIZE|HACK|XXX):"),
        Relevance = 0,
    };

    public static readonly SyntaxMode JsDocTag = new()
    {
        Scope = CodeTokenKind.DocTag,
        Begin = Rx(@"@[a-zA-Z]+"),
        Relevance = 0,
    };

    public static SyntaxMode Comment(string beginPattern, string endPattern, bool includeJsDocTags = false, int relevance = 1, Func<string, Match, bool>? validator = null, bool allowNestedSelf = false)
    {
        var children = new List<SyntaxMode> { DocTagTodo };
        if (includeJsDocTags)
        {
            children.Add(JsDocTag);
        }

        return new SyntaxMode
        {
            Scope = CodeTokenKind.Comment,
            Begin = Rx(beginPattern, RegexOptions.Multiline),
            End = Rx(endPattern, RegexOptions.Multiline),
            AllowSelf = allowNestedSelf,
            Validator = validator,
            Relevance = relevance,
            Contains = children,
        };
    }

    public static readonly SyntaxMode CLineComment = Comment(@"//", @"$", relevance: 0);

    public static readonly SyntaxMode CBlockComment = Comment(@"/\*", @"\*/", includeJsDocTags: true, relevance: 0);

    public static readonly SyntaxMode HashComment = Comment(@"#", @"$", relevance: 0);

    public static readonly SyntaxMode HashCommentAtBoundary = Comment(
        @"#",
        @"$",
        relevance: 0,
        validator: static (text, match) => match.Index == 0 || char.IsWhiteSpace(text[match.Index - 1]));

    public static readonly SyntaxMode Shebang = new()
    {
        Scope = CodeTokenKind.Attribute,
        Begin = Rx(@"^#![ \t]*/[^\n]*", RegexOptions.Multiline),
        Validator = static (_, match) => match.Index == 0,
        Relevance = 5,
    };

    public static readonly SyntaxMode QuoteString = new()
    {
        Scope = CodeTokenKind.StringLiteral,
        Begin = Rx("\""),
        End = Rx("\"|(?=\n)"),
        Contains = [BackslashEscape],
        Relevance = 0,
    };

    public static readonly SyntaxMode AposString = new()
    {
        Scope = CodeTokenKind.StringLiteral,
        Begin = Rx("'"),
        End = Rx("'|(?=\n)"),
        Contains = [BackslashEscape],
        Relevance = 0,
    };

    public static readonly SyntaxMode MultilineQuoteString = new()
    {
        Scope = CodeTokenKind.StringLiteral,
        Begin = Rx("\""),
        End = Rx("\""),
        Contains = [BackslashEscape],
        Relevance = 0,
    };

    public static readonly SyntaxMode MultilineAposString = new()
    {
        Scope = CodeTokenKind.StringLiteral,
        Begin = Rx("'"),
        End = Rx("'"),
        Contains = [BackslashEscape],
        Relevance = 0,
    };

    public static readonly SyntaxMode CNumber = new()
    {
        Scope = CodeTokenKind.Number,
        Begin = Rx(@"(?<![\w$])(?:0[xX][0-9a-fA-F](?:_?[0-9a-fA-F])*|0[bB][01](?:_?[01])*|0[oO][0-7](?:_?[0-7])*|(?:\d(?:_?\d)*(?:\.\d(?:_?\d)*)?|\.\d(?:_?\d)*)(?:[eE][+-]?\d(?:_?\d)*)?)(?:[uUlLfFdDmMn]|i(?:8|16|32|64|128|size)|u(?:8|16|32|64|128|size)|f(?:16|32|64))?(?![\w$])"),
        Relevance = 0,
    };

    /// <summary>
    /// Highlight.js RE_STARTERS_RE context check: determines whether `/` at `match.Index` starts
    /// a regular expression literal (after operator/delimiter/keyword) rather than division.
    /// </summary>
    public static bool CanStartRegExpLiteral(string text, Match match)
    {
        var i = match.Index - 1;
        while (i >= 0 && text[i] is ' ' or '\t')
        {
            i--;
        }

        if (i < 0)
        {
            return true;
        }

        var prev = text[i];
        if (prev is '\n' or '(' or '[' or '{' or ',' or ';' or ':' or '?' or '=' or '!' or '&' or '|' or '^' or '~' or '+' or '-' or '*' or '%' or '<' or '>' or '/')
        {
            return true;
        }

        if (char.IsLetter(prev) || prev == '_')
        {
            var end = i + 1;
            while (i >= 0 && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '$'))
            {
                i--;
            }

            var word = text.AsSpan(i + 1, end - (i + 1));
            return word.SequenceEqual("return") ||
                   word.SequenceEqual("case") ||
                   word.SequenceEqual("throw") ||
                   word.SequenceEqual("in") ||
                   word.SequenceEqual("of") ||
                   word.SequenceEqual("typeof") ||
                   word.SequenceEqual("instanceof") ||
                   word.SequenceEqual("yield") ||
                   word.SequenceEqual("await") ||
                   word.SequenceEqual("delete") ||
                   word.SequenceEqual("void") ||
                   word.SequenceEqual("else");
        }

        return false;
    }

    public static readonly SyntaxMode JsRegExp = new()
    {
        Scope = CodeTokenKind.EscapeSequence,
        Begin = Rx(@"/(?![/*])(?:\\.|\[(?:\\.|[^\]\n])*\]|[^/\\\n])+/[dgimsuvy]*"),
        Validator = CanStartRegExpLiteral,
        Relevance = 2,
    };

    public static SyntaxMode MakeSubstMode(string beginPattern, string endPattern, KeywordTable? keywords, List<SyntaxMode> innerModes)
    {
        return new SyntaxMode
        {
            Scope = CodeTokenKind.Plain,
            BeginScope = CodeTokenKind.Subst,
            EndScope = CodeTokenKind.Subst,
            Begin = Rx(beginPattern),
            End = Rx(endPattern),
            AllowSelf = true,
            Keywords = keywords,
            Contains = innerModes,
            Relevance = 1,
        };
    }
}

internal static class SyntaxEngine
{
    private const int MaxHighlightedChars = 16_000;
    private const int MaxEmittedTokens = 1_400;
    private const int MaxNestingDepth = 12;

    public readonly record struct HighlightRunResult(
        IReadOnlyList<CodeHighlightToken> Tokens,
        int RelevanceScore,
        bool HitIllegal);

    public static HighlightRunResult Highlight(
        string normalizedCode,
        SyntaxLanguage language,
        Func<string, SyntaxLanguage?> languageResolver,
        bool scoreOnly = false)
    {
        if (string.IsNullOrEmpty(normalizedCode))
        {
            return new HighlightRunResult([], 0, false);
        }

        var limit = Math.Min(normalizedCode.Length, scoreOnly ? 4_000 : MaxHighlightedChars);
        var slice = limit == normalizedCode.Length ? normalizedCode : normalizedCode[..limit];

        if (scoreOnly && language.Illegal is not null)
        {
            try
            {
                if (language.Illegal.IsMatch(slice))
                {
                    return new HighlightRunResult([], 0, true);
                }
            }
            catch (RegexMatchTimeoutException)
            {
            }
        }

        var tokens = scoreOnly ? null : new List<CodeHighlightToken>(128);
        var relevance = 0;

        var rootMode = new SyntaxMode
        {
            Scope = CodeTokenKind.Plain,
            Keywords = language.Keywords,
            Contains = [.. language.Contains],
        };

        ExecuteMode(
            slice,
            start: 0,
            endLimit: slice.Length,
            mode: rootMode,
            dynamicEnd: null,
            languageResolver: languageResolver,
            tokens: tokens,
            relevance: ref relevance,
            depth: 0);

        if (!scoreOnly && tokens is not null)
        {
            if (limit < normalizedCode.Length)
            {
                tokens.Add(new CodeHighlightToken(normalizedCode[limit..], CodeTokenKind.Plain));
            }

            return new HighlightRunResult(CoalesceAndCap(tokens), relevance, false);
        }

        return new HighlightRunResult([], relevance, false);
    }

    private static int ExecuteMode(
        string text,
        int start,
        int endLimit,
        SyntaxMode mode,
        Regex? dynamicEnd,
        Func<string, SyntaxLanguage?> languageResolver,
        List<CodeHighlightToken>? tokens,
        ref int relevance,
        int depth)
    {
        var activeEnd = dynamicEnd ?? mode.End;
        var children = mode.Contains;
        var childCount = children.Count + (mode.AllowSelf ? 1 : 0);

        // Cached next-match tables: each child regex is scanned only when cursor passes its last match.
        var cachedMatches = childCount > 0 ? new Match?[childCount] : null;
        var cachedPos = childCount > 0 ? new int[childCount] : null;
        if (cachedPos is not null)
        {
            Array.Fill(cachedPos, -1);
        }

        Match? cachedEndMatch = null;
        var cachedEndPos = -1;

        var pos = start;
        var defaultScope = mode.Scope ?? CodeTokenKind.Plain;

        while (pos < endLimit)
        {
            // 1. Evaluate end delimiter match (if this is a bounded child mode)
            var endIdx = int.MaxValue;
            if (activeEnd is not null)
            {
                if (cachedEndPos < pos)
                {
                    cachedEndMatch = SafeNextMatch(activeEnd, text, pos, endLimit);
                    cachedEndPos = cachedEndMatch is { Success: true } ? cachedEndMatch.Index : int.MaxValue;
                }

                endIdx = cachedEndPos;
            }

            // 2. Find earliest valid child match before endIdx (ties prefer earlier declaration order)
            var bestChildIdx = -1;
            var bestMatchPos = endIdx;
            Match? bestMatch = null;

            if (depth < MaxNestingDepth && cachedMatches is not null && cachedPos is not null)
            {
                for (var c = 0; c < childCount; c++)
                {
                    var childMode = c < children.Count ? children[c] : mode;
                    if (childMode.Begin is null)
                    {
                        continue;
                    }

                    if (cachedPos[c] < pos)
                    {
                        var candidate = FindNextValidMatch(childMode, text, pos, endLimit);
                        cachedMatches[c] = candidate;
                        cachedPos[c] = candidate is { Success: true } ? candidate.Index : int.MaxValue;
                    }

                    var mPos = cachedPos[c];
                    if (mPos < bestMatchPos)
                    {
                        bestMatchPos = mPos;
                        bestChildIdx = c;
                        bestMatch = cachedMatches[c];
                        if (mPos == pos)
                        {
                            break;
                        }
                    }
                }
            }

            // 3. No child match before end (or end reached)
            if (bestChildIdx < 0)
            {
                if (endIdx < endLimit && cachedEndMatch is { Success: true })
                {
                    // Emit trailing plain/keyword segment before end delimiter
                    if (endIdx > pos)
                    {
                        EmitTextSegment(text, pos, endIdx, defaultScope, mode.Keywords, tokens, ref relevance);
                    }

                    if (mode.ReturnEnd)
                    {
                        return endIdx;
                    }

                    var endTokenEnd = Math.Min(endLimit, cachedEndMatch.Index + cachedEndMatch.Length);
                    if (endTokenEnd > endIdx)
                    {
                        var endScope = mode.ExcludeEnd ? CodeTokenKind.Plain : (mode.EndScope ?? defaultScope);
                        EmitToken(text, endIdx, endTokenEnd, endScope, tokens);
                    }

                    return endTokenEnd;
                }

                // Reached endLimit without hitting end delimiter
                if (endLimit > pos)
                {
                    EmitTextSegment(text, pos, endLimit, defaultScope, mode.Keywords, tokens, ref relevance);
                }

                return endLimit;
            }

            // 4. Process winning child match
            var matchedChild = bestChildIdx < children.Count ? children[bestChildIdx] : mode;
            var m = bestMatch!;
            var mStart = m.Index;
            var mEnd = Math.Min(endLimit, m.Index + m.Length);

            // Emit gap before child match
            if (mStart > pos)
            {
                EmitTextSegment(text, pos, mStart, defaultScope, mode.Keywords, tokens, ref relevance);
            }

            if (matchedChild.Relevance > 0)
            {
                relevance += matchedChild.Relevance;
            }

            // Single-token mode (no End and no EndSameAsBeginGroup)
            if (matchedChild.End is null && matchedChild.EndSameAsBeginGroup <= 0)
            {
                if (matchedChild.MultiScope is { Count: > 0 })
                {
                    EmitMultiScopeMatch(text, m, matchedChild.MultiScope, matchedChild.Scope ?? defaultScope, tokens);
                }
                else
                {
                    EmitToken(text, mStart, mEnd, matchedChild.Scope ?? defaultScope, tokens);
                }

                pos = mEnd > pos ? mEnd : pos + 1;
                continue;
            }

            // Bounded mode with Begin + End
            Regex? childDynamicEnd = null;
            if (matchedChild.EndSameAsBeginGroup > 0 && matchedChild.EndSameAsBeginGroup < m.Groups.Count)
            {
                var captured = m.Groups[matchedChild.EndSameAsBeginGroup].Value;
                var prefix = matchedChild.EndSameAsBeginAtLineStart ? @"^[ \t]*" : string.Empty;
                var pattern = prefix + matchedChild.EndSameAsBeginPrefix + Regex.Escape(captured) + matchedChild.EndSameAsBeginSuffix;
                childDynamicEnd = CommonModes.Rx(pattern, RegexOptions.Multiline);
            }

            // Emit begin token
            if (mEnd > mStart)
            {
                if (matchedChild.MultiScope is { Count: > 0 })
                {
                    EmitMultiScopeMatch(text, m, matchedChild.MultiScope, matchedChild.Scope ?? defaultScope, tokens);
                }
                else
                {
                    var beginScope = matchedChild.ExcludeBegin
                        ? defaultScope
                        : (matchedChild.BeginScope ?? matchedChild.Scope ?? defaultScope);
                    EmitToken(text, mStart, mEnd, beginScope, tokens);
                }
            }

            // SubLanguage delegation (e.g. HTML <script> -> javascript, <style> -> css, Dockerfile RUN -> bash)
            if (!string.IsNullOrEmpty(matchedChild.SubLanguage))
            {
                var subEndRegex = childDynamicEnd ?? matchedChild.End;
                var subEndMatch = subEndRegex is not null ? SafeNextMatch(subEndRegex, text, mEnd, endLimit) : null;
                var subBodyEnd = subEndMatch is { Success: true } ? subEndMatch.Index : endLimit;

                if (subBodyEnd > mEnd)
                {
                    var subLang = languageResolver(matchedChild.SubLanguage);
                    if (subLang is not null && depth < MaxNestingDepth)
                    {
                        var subRoot = new SyntaxMode
                        {
                            Scope = CodeTokenKind.Plain,
                            Keywords = subLang.Keywords,
                            Contains = [.. subLang.Contains],
                        };
                        ExecuteMode(text, mEnd, subBodyEnd, subRoot, null, languageResolver, tokens, ref relevance, depth + 1);
                    }
                    else
                    {
                        EmitToken(text, mEnd, subBodyEnd, matchedChild.Scope ?? defaultScope, tokens);
                    }
                }

                if (subEndMatch is { Success: true })
                {
                    if (matchedChild.ReturnEnd)
                    {
                        pos = subBodyEnd;
                    }
                    else
                    {
                        var afterEnd = Math.Min(endLimit, subEndMatch.Index + subEndMatch.Length);
                        if (afterEnd > subBodyEnd)
                        {
                            var endScope = matchedChild.ExcludeEnd ? defaultScope : (matchedChild.EndScope ?? matchedChild.Scope ?? defaultScope);
                            EmitToken(text, subBodyEnd, afterEnd, endScope, tokens);
                        }

                        pos = afterEnd;
                    }
                }
                else
                {
                    pos = subBodyEnd;
                }

                if (pos <= mStart)
                {
                    pos = Math.Min(endLimit, mStart + 1);
                }

                continue;
            }

            // Standard recursive bounded child mode
            var afterChild = ExecuteMode(
                text,
                mEnd,
                endLimit,
                matchedChild,
                childDynamicEnd,
                languageResolver,
                tokens,
                ref relevance,
                depth + 1);

            pos = afterChild > mStart ? afterChild : Math.Min(endLimit, mStart + 1);
        }

        return pos;
    }

    private static Match? FindNextValidMatch(SyntaxMode mode, string text, int pos, int endLimit)
    {
        var searchPos = pos;
        var guard = 0;
        while (searchPos < endLimit && guard++ < 64)
        {
            var m = SafeNextMatch(mode.Begin!, text, searchPos, endLimit);
            if (m is not { Success: true })
            {
                return null;
            }

            if (mode.Validator is null || mode.Validator(text, m))
            {
                return m;
            }

            searchPos = m.Index + Math.Max(1, m.Length);
        }

        return null;
    }

    private static Match? SafeNextMatch(Regex regex, string text, int startAt, int endLimit)
    {
        try
        {
            var m = regex.Match(text, startAt, endLimit - startAt);
            return m.Success ? m : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static void EmitMultiScopeMatch(
        string text,
        Match match,
        IReadOnlyDictionary<int, CodeTokenKind> multiScope,
        CodeTokenKind fallbackScope,
        List<CodeHighlightToken>? tokens)
    {
        if (tokens is null)
        {
            return;
        }

        var cursor = match.Index;
        var matchEnd = match.Index + match.Length;

        for (var g = 1; g < match.Groups.Count; g++)
        {
            var grp = match.Groups[g];
            if (!grp.Success || grp.Length == 0 || grp.Index < cursor)
            {
                continue;
            }

            if (!multiScope.TryGetValue(g, out var groupScope))
            {
                continue;
            }

            if (grp.Index > cursor)
            {
                EmitToken(text, cursor, grp.Index, fallbackScope, tokens);
            }

            EmitToken(text, grp.Index, grp.Index + grp.Length, groupScope, tokens);
            cursor = grp.Index + grp.Length;
        }

        if (cursor < matchEnd)
        {
            EmitToken(text, cursor, matchEnd, fallbackScope, tokens);
        }
    }

    private static void EmitTextSegment(
        string text,
        int start,
        int end,
        CodeTokenKind defaultScope,
        KeywordTable? keywords,
        List<CodeHighlightToken>? tokens,
        ref int relevance)
    {
        if (end <= start)
        {
            return;
        }

        if (keywords is null)
        {
            EmitToken(text, start, end, defaultScope, tokens);
            return;
        }

        var i = start;
        var plainStart = start;

        while (i < end)
        {
            var ch = text[i];
            var isIdentLead = char.IsLetter(ch) || ch == '_' || (keywords.AllowDollarInIdent && ch == '$');
            if (!isIdentLead)
            {
                i++;
                continue;
            }

            var wordStart = i;
            i++;
            while (i < end &&
                   (char.IsLetterOrDigit(text[i]) ||
                    text[i] == '_' ||
                    (keywords.AllowDollarInIdent && text[i] == '$') ||
                    (keywords.AllowHyphenInIdent && text[i] == '-')))
            {
                i++;
            }

            if (keywords.AllowBangSuffix && i < end && text[i] == '!')
            {
                i++;
            }

            // Highlight.js METHOD_GUARD: exclude property/method names directly after `.` from keyword coloring
            var afterDot = keywords.IgnoreAfterDot && IsPrecededByDot(text, wordStart);
            var word = text[wordStart..i];

            CodeTokenKind? resolved = null;
            if (!afterDot)
            {
                if (keywords.Keywords.Contains(word))
                {
                    resolved = CodeTokenKind.Keyword;
                    relevance += 1;
                }
                else if (keywords.Literals.Contains(word))
                {
                    resolved = CodeTokenKind.Number;
                }
                else if (keywords.BuiltIns.Contains(word))
                {
                    resolved = CodeTokenKind.BuiltIn;
                    relevance += 1;
                }
                else if (keywords.Types.Contains(word))
                {
                    resolved = CodeTokenKind.TypeName;
                }
            }

            if (resolved is null)
            {
                if (keywords.HighlightFunctionCalls && IsFollowedByOpenParen(text, i, end))
                {
                    resolved = CodeTokenKind.Function;
                }
                else if (!afterDot && keywords.HighlightUpperConstants && IsAllCapsConstant(word))
                {
                    resolved = CodeTokenKind.Attribute;
                }
                else if (!afterDot && keywords.HighlightPascalCaseTypes && IsPascalCaseType(word))
                {
                    resolved = CodeTokenKind.TypeName;
                }
            }

            if (resolved is CodeTokenKind kind && kind != defaultScope)
            {
                if (wordStart > plainStart)
                {
                    EmitToken(text, plainStart, wordStart, defaultScope, tokens);
                }

                EmitToken(text, wordStart, i, kind, tokens);
                plainStart = i;
            }
        }

        if (end > plainStart)
        {
            EmitToken(text, plainStart, end, defaultScope, tokens);
        }
    }

    private static bool IsPrecededByDot(string text, int wordStart)
    {
        var j = wordStart - 1;
        while (j >= 0 && text[j] is ' ' or '\t')
        {
            j--;
        }

        if (j < 0 || text[j] != '.')
        {
            return false;
        }

        // Ignore range `..` and spread `...`
        return j == 0 || text[j - 1] != '.';
    }

    private static bool IsFollowedByOpenParen(string text, int index, int limit)
    {
        var j = index;
        while (j < limit && text[j] is ' ' or '\t')
        {
            j++;
        }

        return j < limit && text[j] == '(';
    }

    private static bool IsPascalCaseType(string word)
    {
        if (word.Length < 2 || !char.IsUpper(word[0]))
        {
            return false;
        }

        var hasLower = false;
        for (var k = 1; k < word.Length; k++)
        {
            if (char.IsLower(word[k]))
            {
                hasLower = true;
                break;
            }
        }

        return hasLower;
    }

    private static bool IsAllCapsConstant(string word)
    {
        if (word.Length < 2 || !char.IsUpper(word[0]))
        {
            return false;
        }

        var hasUnderscoreOrSecondUpper = false;
        for (var k = 0; k < word.Length; k++)
        {
            var c = word[k];
            if (char.IsLower(c))
            {
                return false;
            }

            if (k > 0 && (char.IsUpper(c) || c == '_'))
            {
                hasUnderscoreOrSecondUpper = true;
            }
        }

        return hasUnderscoreOrSecondUpper;
    }

    private static void EmitToken(string text, int start, int end, CodeTokenKind kind, List<CodeHighlightToken>? tokens)
    {
        if (tokens is null || end <= start)
        {
            return;
        }

        tokens.Add(new CodeHighlightToken(text[start..end], kind));
    }

    private static List<CodeHighlightToken> CoalesceAndCap(List<CodeHighlightToken> raw)
    {
        if (raw.Count == 0)
        {
            return raw;
        }

        var merged = new List<CodeHighlightToken>(Math.Min(raw.Count, MaxEmittedTokens));
        var currentKind = raw[0].Kind;
        var sb = new StringBuilder(raw[0].Text);

        for (var i = 1; i < raw.Count; i++)
        {
            var token = raw[i];
            if (token.Kind == currentKind)
            {
                sb.Append(token.Text);
                continue;
            }

            merged.Add(new CodeHighlightToken(sb.ToString(), currentKind));
            sb.Clear();

            if (merged.Count >= MaxEmittedTokens - 1)
            {
                sb.Append(token.Text);
                for (var j = i + 1; j < raw.Count; j++)
                {
                    sb.Append(raw[j].Text);
                }

                merged.Add(new CodeHighlightToken(sb.ToString(), CodeTokenKind.Plain));
                return merged;
            }

            currentKind = token.Kind;
            sb.Append(token.Text);
        }

        if (sb.Length > 0)
        {
            merged.Add(new CodeHighlightToken(sb.ToString(), currentKind));
        }

        return merged;
    }
}
