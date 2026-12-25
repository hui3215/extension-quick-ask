namespace ExtensionQuickAsk.Core.Services;

public enum InlineEnterActionKind
{
    None = 0,
    Submit = 1,
    ClearEmptyNewline = 2,
}

public readonly record struct InlineEnterDecision(
    InlineEnterActionKind Action,
    string? PromptToSend = null)
{
    public static InlineEnterDecision None => new(InlineEnterActionKind.None);

    public static InlineEnterDecision ClearEmptyNewline => new(InlineEnterActionKind.ClearEmptyNewline);

    public static InlineEnterDecision Submit(string prompt) => new(InlineEnterActionKind.Submit, prompt);
}

/// <summary>
/// Pure, deterministic state machine that detects when a user presses plain Enter (without Shift/Ctrl/Alt)
/// inside a multiline auto-wrapping follow-up TextBox, distinguishing a single Enter-inserted newline from:
/// - Shift+Enter intentional manual line breaks,
/// - CJK IME composition Enter (which commits text without inserting a newline),
/// - Multi-line clipboard pastes (which insert more than a single newline),
/// - Focus transitions and post-submit cooldown windows.
/// </summary>
public sealed class InlineEnterSubmitDetector
{
    public const long EnterLatchWindowMs = 300;
    public const long ShiftLatchWindowMs = 220;
    public const long PostSubmitCooldownMs = 450;

    private int _lastElementKey = -1;
    private string _lastText = string.Empty;
    private long _lastEnterTickMs = long.MinValue / 4;
    private long _lastShiftTickMs = long.MinValue / 4;
    private long _cooldownUntilMs;

    public void Reset()
    {
        _lastElementKey = -1;
        _lastText = string.Empty;
        _lastEnterTickMs = long.MinValue / 4;
        _lastShiftTickMs = long.MinValue / 4;
        _cooldownUntilMs = 0;
    }

    public InlineEnterDecision Evaluate(
        int elementKey,
        string? currentText,
        bool enterKeyActiveOrPressed,
        bool shiftDown,
        bool ctrlDown,
        bool altDown,
        long nowMs)
    {
        var text = currentText ?? string.Empty;

        if (shiftDown)
        {
            _lastShiftTickMs = nowMs;
        }

        if (enterKeyActiveOrPressed)
        {
            _lastEnterTickMs = nowMs;
        }

        if (elementKey != _lastElementKey)
        {
            _lastElementKey = elementKey;
            _lastText = text;
            return InlineEnterDecision.None;
        }

        if (nowMs < _cooldownUntilMs)
        {
            _lastText = text;
            return InlineEnterDecision.None;
        }

        if (string.Equals(text, _lastText, StringComparison.Ordinal))
        {
            return InlineEnterDecision.None;
        }

        var previous = _lastText;
        var isSingleNewline = TryFindSingleInsertedNewline(previous, text, out _, out _);
        if (isSingleNewline)
        {
            var enterRecent = nowMs - _lastEnterTickMs <= EnterLatchWindowMs;
            var shiftRecent = shiftDown || (nowMs - _lastShiftTickMs <= ShiftLatchWindowMs);

            if (enterRecent && !shiftRecent && !ctrlDown && !altDown)
            {
                var cleaned = NormalizeNewlines(previous).Trim();
                if (string.IsNullOrWhiteSpace(cleaned))
                {
                    _lastText = string.Empty;
                    return InlineEnterDecision.ClearEmptyNewline;
                }

                _lastText = string.Empty;
                _cooldownUntilMs = nowMs + PostSubmitCooldownMs;
                return InlineEnterDecision.Submit(cleaned);
            }
        }

        _lastText = text;
        return InlineEnterDecision.None;
    }

    /// <summary>
    /// Returns true if and only if <paramref name="current"/> equals <paramref name="previous"/>
    /// with exactly one newline sequence (<c>"\r"</c>, <c>"\n"</c>, or <c>"\r\n"</c>) inserted
    /// at a single index.
    /// </summary>
    public static bool TryFindSingleInsertedNewline(
        string previous,
        string current,
        out int insertIndex,
        out int newlineLength)
    {
        insertIndex = -1;
        newlineLength = 0;

        var delta = current.Length - previous.Length;
        if (delta is not (1 or 2))
        {
            return false;
        }

        var prefixLen = 0;
        while (prefixLen < previous.Length && previous[prefixLen] == current[prefixLen])
        {
            prefixLen++;
        }

        var inserted = current.AsSpan(prefixLen, delta);
        var validNewline = delta == 1
            ? (inserted[0] is '\r' or '\n')
            : (inserted[0] == '\r' && inserted[1] == '\n');

        if (!validNewline)
        {
            return false;
        }

        if (!previous.AsSpan(prefixLen).SequenceEqual(current.AsSpan(prefixLen + delta)))
        {
            return false;
        }

        insertIndex = prefixLen;
        newlineLength = delta;
        return true;
    }

    private static string NormalizeNewlines(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
