using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Streaming filter and parser that intercepts leaked internal tool-call markup
/// (such as DeepSeek DSML blocks: &lt;｜DSML｜function_calls&gt;, &lt;｜｜DSML｜｜ calls&gt;,
/// &lt;||DSML|| tool_calls&gt;, or orphaned &lt;｜DSML｜invoke&gt; blocks) before it can
/// pollute streamed UI content or persisted chat history.
/// </summary>
public sealed partial class LeakedToolCallMarkupFilter
{
    private const int MaxTagLookaheadChars = 256;

    private readonly bool _enabled;
    private readonly StringBuilder _pending = new();
    private readonly StringBuilder _dsmlBuffer = new();
    private readonly List<AiToolCall> _extractedToolCalls = [];

    private bool _inDsmlBlock;
    private bool _expectWrapperClose;

    // CommonMark fenced-code-block & per-line inline-code state (O(1) memory, zero allocations)
    private bool _inCodeFence;
    private char _fenceChar;
    private int _fenceLen;
    private LineFenceState _lineFenceState = LineFenceState.Start;
    private int _lineLeadingSpaces;
    private char _candidateFenceChar;
    private int _candidateFenceCount;
    private bool _inlineBacktickOpen;

    public LeakedToolCallMarkupFilter(bool enabled)
    {
        _enabled = enabled;
    }

    public bool DetectedLeakedMarkup { get; private set; }

    public IReadOnlyList<AiToolCall> ExtractedToolCalls => _extractedToolCalls;

    public string ProcessChunk(string? chunk)
    {
        if (string.IsNullOrEmpty(chunk))
        {
            return string.Empty;
        }

        if (!_enabled)
        {
            return chunk;
        }

        string working;
        if (_pending.Length > 0)
        {
            _pending.Append(chunk);
            working = _pending.ToString();
            _pending.Clear();
        }
        else
        {
            working = chunk;
        }

        var output = new StringBuilder(working.Length);
        var pos = 0;

        while (pos < working.Length)
        {
            if (_inDsmlBlock)
            {
                _dsmlBuffer.Append(working, pos, working.Length - pos);
                pos = working.Length;

                var buffered = _dsmlBuffer.ToString();
                var closeMatch = _expectWrapperClose
                    ? DsmlWrapperCloseTagRegex().Match(buffered)
                    : DsmlInvokeCloseTagRegex().Match(buffered);

                if (!closeMatch.Success)
                {
                    break;
                }

                var blockEnd = closeMatch.Index + closeMatch.Length;
                ParseInvokeBlocksInto(buffered[..blockEnd], _extractedToolCalls);
                _dsmlBuffer.Clear();
                _inDsmlBlock = false;
                _expectWrapperClose = false;

                if (blockEnd < buffered.Length)
                {
                    working = buffered[blockEnd..];
                    pos = 0;
                    continue;
                }

                break;
            }

            if (_inCodeFence || _inlineBacktickOpen)
            {
                // Advance character-by-character until we exit code fence / inline code or finish chunk.
                var start = pos;
                while (pos < working.Length && (_inCodeFence || _inlineBacktickOpen))
                {
                    AdvanceMarkdownChar(working[pos]);
                    pos++;
                }

                output.Append(working, start, pos - start);
                continue;
            }

            var ltIdx = working.IndexOf('<', pos);
            if (ltIdx < 0)
            {
                AppendNormalSpan(working.AsSpan(pos), output);
                break;
            }

            if (ltIdx > pos)
            {
                // Scan characters before '<' so code fences or inline backticks opening before '<' are respected.
                var start = pos;
                while (pos < ltIdx && !_inCodeFence && !_inlineBacktickOpen)
                {
                    AdvanceMarkdownChar(working[pos]);
                    pos++;
                }

                output.Append(working, start, pos - start);
                if (pos < ltIdx)
                {
                    // Entered code fence or inline code before reaching '<'; loop handles it cleanly.
                    continue;
                }
            }

            // Now working[pos] == '<' and we are outside fenced/inline code.
            // If 1-2 leading backticks at column 0 immediately precede '<', they opened an inline code span.
            if (!_inCodeFence &&
                _lineFenceState == LineFenceState.CountingFence &&
                _candidateFenceChar == '`' &&
                _candidateFenceCount is 1 or 2)
            {
                _inlineBacktickOpen = true;
                _lineFenceState = LineFenceState.NotFence;
                AdvanceMarkdownChar('<');
                output.Append('<');
                pos++;
                continue;
            }

            var remaining = working[pos..];

            var openMatch = DsmlOpenTagAtStartRegex().Match(remaining);
            if (openMatch.Success)
            {
                DetectedLeakedMarkup = true;
                var tagName = openMatch.Groups["tag"].Value;
                var isSelfClosing = openMatch.Groups["selfclose"].Success;
                var openTagText = openMatch.Value;

                if (isSelfClosing)
                {
                    if (string.Equals(tagName, "invoke", StringComparison.OrdinalIgnoreCase))
                    {
                        TryAddSelfClosingInvoke(openTagText, _extractedToolCalls);
                    }

                    pos += openMatch.Length;
                    continue;
                }

                _inDsmlBlock = true;
                _expectWrapperClose = !string.Equals(tagName, "invoke", StringComparison.OrdinalIgnoreCase);
                _dsmlBuffer.Clear();
                _dsmlBuffer.Append(openTagText);
                pos += openMatch.Length;
                continue;
            }

            var strayCloseMatch = DsmlStrayCloseTagAtStartRegex().Match(remaining);
            if (strayCloseMatch.Success)
            {
                DetectedLeakedMarkup = true;
                pos += strayCloseMatch.Length;
                continue;
            }

            if (CouldBeDsmlTagPrefix(remaining.AsSpan()))
            {
                _pending.Append(remaining);
                break;
            }

            // Guaranteed not a DSML tag; emit '<' and advance.
            AdvanceMarkdownChar('<');
            output.Append('<');
            pos++;
        }

        return output.ToString();
    }

    public string Flush()
    {
        if (!_enabled)
        {
            return string.Empty;
        }

        if (_inDsmlBlock)
        {
            var remainingBlock = _dsmlBuffer.ToString();
            _dsmlBuffer.Clear();
            _inDsmlBlock = false;
            _expectWrapperClose = false;

            if (!string.IsNullOrWhiteSpace(remainingBlock))
            {
                ParseInvokeBlocksInto(remainingBlock, _extractedToolCalls);
            }

            _pending.Clear();
            return string.Empty;
        }

        if (_pending.Length == 0)
        {
            return string.Empty;
        }

        var tail = _pending.ToString();
        _pending.Clear();

        if (tail.Contains("DSML", StringComparison.OrdinalIgnoreCase))
        {
            DetectedLeakedMarkup = true;
            return string.Empty;
        }

        return tail;
    }

    /// <summary>
    /// Parses all complete DSML invoke blocks from a captured DSML payload into standard <see cref="AiToolCall"/> instances.
    /// </summary>
    public static IReadOnlyList<AiToolCall> ParseDsmlToolCalls(string? dsmlText)
    {
        if (string.IsNullOrWhiteSpace(dsmlText))
        {
            return [];
        }

        var list = new List<AiToolCall>();
        ParseInvokeBlocksInto(dsmlText, list);
        return list;
    }

    private static void ParseInvokeBlocksInto(string text, List<AiToolCall> target)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        foreach (Match invokeMatch in DsmlInvokeBlockRegex().Matches(text))
        {
            var attrs = invokeMatch.Groups["attrs"].Value;
            var toolName = ExtractAttribute(attrs, "name")?.Trim();
            if (string.IsNullOrWhiteSpace(toolName))
            {
                continue;
            }

            var body = invokeMatch.Groups["body"].Value;
            var argsObj = new JsonObject();

            foreach (Match paramMatch in DsmlParameterBlockRegex().Matches(body))
            {
                var paramAttrs = paramMatch.Groups["attrs"].Value;
                var paramName = ExtractAttribute(paramAttrs, "name")?.Trim();
                if (string.IsNullOrWhiteSpace(paramName))
                {
                    continue;
                }

                var stringAttr = ExtractAttribute(paramAttrs, "string")?.Trim();
                var isTypedNonString = string.Equals(stringAttr, "false", StringComparison.OrdinalIgnoreCase);
                var rawValue = paramMatch.Groups["val"].Value;

                if (isTypedNonString)
                {
                    argsObj[paramName] = ParseNonStringParameterValue(rawValue);
                }
                else
                {
                    argsObj[paramName] = JsonValue.Create(rawValue);
                }
            }

            target.Add(new AiToolCall(
                CallId: $"call_{Guid.NewGuid():N}",
                Name: toolName,
                ArgumentsJson: argsObj.ToJsonString()));
        }

        foreach (Match selfClosing in DsmlSelfClosingInvokeRegex().Matches(text))
        {
            TryAddSelfClosingInvoke(selfClosing.Value, target);
        }
    }

    private static void TryAddSelfClosingInvoke(string openTagText, List<AiToolCall> target)
    {
        var toolName = ExtractAttribute(openTagText, "name")?.Trim();
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return;
        }

        target.Add(new AiToolCall(
            CallId: $"call_{Guid.NewGuid():N}",
            Name: toolName,
            ArgumentsJson: "{}"));
    }

    private static JsonNode? ParseNonStringParameterValue(string rawValue)
    {
        var trimmed = rawValue.Trim();
        if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (trimmed.Length > 0)
        {
            try
            {
                var parsed = JsonNode.Parse(trimmed);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
            }
        }

        return JsonValue.Create(rawValue);
    }

    private static string? ExtractAttribute(string attrs, string attrName)
    {
        foreach (Match m in TagAttributeRegex().Matches(attrs))
        {
            if (string.Equals(m.Groups["key"].Value, attrName, StringComparison.OrdinalIgnoreCase))
            {
                if (m.Groups["dq"].Success)
                {
                    return m.Groups["dq"].Value;
                }

                if (m.Groups["sq"].Success)
                {
                    return m.Groups["sq"].Value;
                }

                return m.Groups["bare"].Value;
            }
        }

        return null;
    }

    private static bool IsPipeChar(char c) => c is '\uFF5C' or '|';

    private static bool CouldBeDsmlTagPrefix(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty || span[0] != '<')
        {
            return false;
        }

        var idx = 1;
        if (idx >= span.Length)
        {
            return true;
        }

        if (span[idx] == '/')
        {
            idx++;
            if (idx >= span.Length)
            {
                return true;
            }
        }

        // Expect 1 or 2 pipe characters (full-width '｜' or ASCII '|')
        if (!IsPipeChar(span[idx]))
        {
            return false;
        }

        idx++;
        if (idx < span.Length && IsPipeChar(span[idx]))
        {
            idx++;
        }

        if (idx >= span.Length)
        {
            return true;
        }

        // Expect "DSML" (case-insensitive)
        ReadOnlySpan<char> marker = "DSML";
        for (var k = 0; k < marker.Length; k++)
        {
            if (idx >= span.Length)
            {
                return true;
            }

            if (char.ToUpperInvariant(span[idx]) != marker[k])
            {
                return false;
            }

            idx++;
        }

        if (idx >= span.Length)
        {
            return true;
        }

        // Expect 1 or 2 closing pipe characters
        if (!IsPipeChar(span[idx]))
        {
            return false;
        }

        idx++;
        if (idx < span.Length && IsPipeChar(span[idx]))
        {
            idx++;
        }

        if (idx >= span.Length)
        {
            return true;
        }

        // Past "<[｜|]{1,2}DSML[｜|]{1,2}": hold until '>' unless broken by newline or length bound.
        var limit = Math.Min(span.Length, MaxTagLookaheadChars);
        for (var i = idx; i < limit; i++)
        {
            if (span[i] is '>' or '\n' or '\r')
            {
                // Complete tag that didn't match valid open/close DSML tag, or broken across newline.
                return false;
            }
        }

        return span.Length < MaxTagLookaheadChars;
    }

    private void AppendNormalSpan(ReadOnlySpan<char> span, StringBuilder output)
    {
        for (var i = 0; i < span.Length; i++)
        {
            AdvanceMarkdownChar(span[i]);
        }

        output.Append(span);
    }

    private void AdvanceMarkdownChar(char c)
    {
        if (c == '\n')
        {
            if (!_inCodeFence &&
                (_lineFenceState == LineFenceState.OpeningInfo ||
                 (_lineFenceState == LineFenceState.CountingFence && _candidateFenceCount >= 3)))
            {
                _inCodeFence = true;
                _fenceChar = _candidateFenceChar;
                _fenceLen = _candidateFenceCount;
            }
            else if (_inCodeFence && _lineFenceState == LineFenceState.ClosingTail)
            {
                _inCodeFence = false;
                _fenceChar = '\0';
                _fenceLen = 0;
            }

            _lineFenceState = LineFenceState.Start;
            _lineLeadingSpaces = 0;
            _candidateFenceChar = '\0';
            _candidateFenceCount = 0;
            _inlineBacktickOpen = false;
            return;
        }

        if (c == '\r')
        {
            return;
        }

        if (!_inCodeFence)
        {
            switch (_lineFenceState)
            {
                case LineFenceState.Start:
                    if (c == ' ' && _lineLeadingSpaces < 3)
                    {
                        _lineLeadingSpaces++;
                        return;
                    }

                    if (c is '`' or '~')
                    {
                        _candidateFenceChar = c;
                        _candidateFenceCount = 1;
                        _lineFenceState = LineFenceState.CountingFence;
                        return;
                    }

                    _lineFenceState = LineFenceState.NotFence;
                    break;

                case LineFenceState.CountingFence:
                    if (c == _candidateFenceChar)
                    {
                        _candidateFenceCount++;
                        return;
                    }

                    if (_candidateFenceCount >= 3)
                    {
                        if (_candidateFenceChar == '`' && c == '`')
                        {
                            _lineFenceState = LineFenceState.NotFence;
                        }
                        else
                        {
                            _lineFenceState = LineFenceState.OpeningInfo;
                        }

                        return;
                    }

                    // Fewer than 3 backticks at start of line -> could be inline code (`...`)
                    if (_candidateFenceChar == '`' && (_candidateFenceCount % 2) == 1)
                    {
                        _inlineBacktickOpen = !_inlineBacktickOpen;
                    }

                    _lineFenceState = LineFenceState.NotFence;
                    break;

                case LineFenceState.OpeningInfo:
                    if (_candidateFenceChar == '`' && c == '`')
                    {
                        _lineFenceState = LineFenceState.NotFence;
                    }

                    return;
            }

            if (c == '`')
            {
                _inlineBacktickOpen = !_inlineBacktickOpen;
            }
        }
        else
        {
            switch (_lineFenceState)
            {
                case LineFenceState.Start:
                    if (c == ' ' && _lineLeadingSpaces < 3)
                    {
                        _lineLeadingSpaces++;
                        return;
                    }

                    if (c == _fenceChar)
                    {
                        _candidateFenceChar = c;
                        _candidateFenceCount = 1;
                        _lineFenceState = _candidateFenceCount >= _fenceLen
                            ? LineFenceState.ClosingTail
                            : LineFenceState.CountingFence;
                        return;
                    }

                    _lineFenceState = LineFenceState.NotFence;
                    return;

                case LineFenceState.CountingFence:
                    if (c == _fenceChar)
                    {
                        _candidateFenceCount++;
                        if (_candidateFenceCount >= _fenceLen)
                        {
                            _lineFenceState = LineFenceState.ClosingTail;
                        }

                        return;
                    }

                    _lineFenceState = LineFenceState.NotFence;
                    return;

                case LineFenceState.ClosingTail:
                    if (c is not (' ' or '\t'))
                    {
                        _lineFenceState = LineFenceState.NotFence;
                    }

                    return;
            }
        }
    }

    private enum LineFenceState
    {
        Start = 0,
        CountingFence = 1,
        OpeningInfo = 2,
        ClosingTail = 3,
        NotFence = 4,
    }

    [GeneratedRegex(
        @"\A<[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*(?<tag>function_calls|tool_calls|calls|invoke)(?:\b(?<attrs>[^>\r\n]*?))?(?<selfclose>/)?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlOpenTagAtStartRegex();

    [GeneratedRegex(
        @"\A</[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*(?:function_calls|tool_calls|calls|invoke|parameter)[ \t]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlStrayCloseTagAtStartRegex();

    [GeneratedRegex(
        @"</[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*(?:function_calls|tool_calls|calls)[ \t]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlWrapperCloseTagRegex();

    [GeneratedRegex(
        @"</[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*invoke[ \t]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlInvokeCloseTagRegex();

    [GeneratedRegex(
        @"<[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*invoke\b(?<attrs>[^>]*)>(?<body>[\s\S]*?)</[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*invoke[ \t]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlInvokeBlockRegex();

    [GeneratedRegex(
        @"<[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*invoke\b(?<attrs>[^>]*)/\s*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlSelfClosingInvokeRegex();

    [GeneratedRegex(
        @"<[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*parameter\b(?<attrs>[^>]*)>(?<val>[\s\S]*?)</[\uFF5C|]{1,2}DSML[\uFF5C|]{1,2}[ \t]*parameter[ \t]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DsmlParameterBlockRegex();

    [GeneratedRegex(
        @"(?<key>[a-zA-Z0-9_-]+)\s*=\s*(?:""(?<dq>[^""]*)""|'(?<sq>[^']*)'|(?<bare>[^\s>""'/]+))",
        RegexOptions.CultureInvariant)]
    private static partial Regex TagAttributeRegex();
}
