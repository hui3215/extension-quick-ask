namespace ExtensionQuickAsk.Core.Rendering;

public readonly record struct StreamingCadenceDecision(
    bool ShouldRenderNow,
    int RetryAfterMs);

/// <summary>
/// Adaptive pacing controller for in-place streaming <c>MarkdownContent.Body</c> updates.
/// Keeps short replies snappy (~6.6 Hz), progressively relaxes cadence on long replies to
/// avoid WinUI 3 <c>MarkdownTextBlock</c> layout storms, flushes immediately on semantic
/// boundaries (first token, tool status transitions, newly closed code fences, async media),
/// and provides exact trailing-edge retry delays so paused streams never strand buffered text.
/// </summary>
public sealed class StreamingMarkdownCadence
{
    public const int ShortContentThresholdChars = 2_000;
    public const int MediumContentThresholdChars = 6_000;

    public const int ShortIntervalMs = 180;
    public const int MediumIntervalMs = 260;
    public const int LongIntervalMs = 360;

    private long _lastRenderTickMs;
    private bool _hasRendered;
    private int _lastClosedFenceCount;
    private string? _lastToolStatus;

    public void Reset()
    {
        _lastRenderTickMs = 0;
        _hasRendered = false;
        _lastClosedFenceCount = 0;
        _lastToolStatus = null;
    }

    public static int GetMinIntervalMs(int contentLength)
    {
        if (contentLength < ShortContentThresholdChars)
        {
            return ShortIntervalMs;
        }

        if (contentLength <= MediumContentThresholdChars)
        {
            return MediumIntervalMs;
        }

        return LongIntervalMs;
    }

    public StreamingCadenceDecision Evaluate(
        int contentLength,
        int closedFenceCount,
        string? activeToolStatus,
        long nowTickMs,
        bool forceImmediate = false)
    {
        var toolChanged = !string.Equals(_lastToolStatus, activeToolStatus, StringComparison.Ordinal);
        var fenceClosed = closedFenceCount > _lastClosedFenceCount;

        if (!_hasRendered || forceImmediate || toolChanged || fenceClosed)
        {
            return new StreamingCadenceDecision(ShouldRenderNow: true, RetryAfterMs: 0);
        }

        var minInterval = GetMinIntervalMs(contentLength);
        var elapsed = nowTickMs - _lastRenderTickMs;
        if (elapsed < 0 || elapsed >= minInterval)
        {
            return new StreamingCadenceDecision(ShouldRenderNow: true, RetryAfterMs: 0);
        }

        var remaining = (int)Math.Clamp(minInterval - elapsed, 16, minInterval);
        return new StreamingCadenceDecision(ShouldRenderNow: false, RetryAfterMs: remaining);
    }

    public void MarkRendered(int closedFenceCount, string? activeToolStatus, long nowTickMs)
    {
        _hasRendered = true;
        _lastRenderTickMs = nowTickMs;
        _lastClosedFenceCount = closedFenceCount;
        _lastToolStatus = activeToolStatus;
    }

    public static int CountClosedFences(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown) ||
            (!markdown.Contains("```", StringComparison.Ordinal) && !markdown.Contains("~~~", StringComparison.Ordinal)))
        {
            return 0;
        }

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var len = normalized.Length;
        var pos = 0;
        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;
        var closed = 0;

        while (pos < len)
        {
            var nl = normalized.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : len;
            var nextPos = nl >= 0 ? nl + 1 : len;
            var line = normalized.AsSpan(pos, lineEnd - pos);

            var scan = 0;
            var spaces = 0;
            while (scan < line.Length && line[scan] == ' ' && spaces < 4)
            {
                scan++;
                spaces++;
            }

            if (spaces <= 3 && scan < line.Length)
            {
                if (!inFence && line[scan] is '`' or '~')
                {
                    var ch = line[scan];
                    var count = 0;
                    while (scan + count < line.Length && line[scan + count] == ch)
                    {
                        count++;
                    }

                    if (count >= 3 && (ch != '`' || line[(scan + count)..].IndexOf('`') < 0))
                    {
                        inFence = true;
                        fenceChar = ch;
                        fenceLen = count;
                    }
                }
                else if (inFence && line[scan] == fenceChar)
                {
                    var count = 0;
                    while (scan + count < line.Length && line[scan + count] == fenceChar)
                    {
                        count++;
                    }

                    if (count >= fenceLen && line[(scan + count)..].IsWhiteSpace())
                    {
                        inFence = false;
                        fenceChar = '\0';
                        fenceLen = 0;
                        closed++;
                    }
                }
            }

            pos = nextPos;
        }

        return closed;
    }
}
