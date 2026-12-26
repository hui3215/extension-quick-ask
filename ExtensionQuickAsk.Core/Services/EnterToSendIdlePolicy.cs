namespace ExtensionQuickAsk.Core.Services;

public enum EnterToSendObservationKind
{
    CmdPalUnfocused = 0,
    ComposerFocused = 1,
    CmdPalSearchBoxFocused = 2,
    CmdPalOtherControlFocused = 3,
}

public enum EnterToSendIdleAction
{
    Poll = 0,
    WaitForForegroundOrTimeout = 1,
    DeactivateComposer = 2,
}

public readonly record struct EnterToSendIdleDecision(
    EnterToSendIdleAction Action,
    int WaitTimeoutMs);

/// <summary>
/// Deterministic idle and auto-deactivation policy for the Enter-to-Send UIA observer.
/// Ensures 0% CPU sleep once Command Palette stays unfocused beyond the grace window or
/// navigates away to a SearchBox page (e.g., CmdPal Home or another extension), while
/// preserving seamless recovery on brief Alt+Tab round-trips and long reading sessions.
/// </summary>
public sealed class EnterToSendIdlePolicy
{
    public const int DefaultFocusedPollIntervalMs = 35;
    public const int DefaultCmdPalIdlePollIntervalMs = 140;
    public const int DefaultBackgroundFallbackPollIntervalMs = 240;
    public const long DefaultUnfocusedDeactivateThresholdMs = 15_000;
    public const long DefaultSearchBoxDeactivateThresholdMs = 1_500;

    private readonly long _unfocusedDeactivateThresholdMs;
    private readonly long _searchBoxDeactivateThresholdMs;
    private long? _unfocusedSinceMs;
    private long? _searchBoxSinceMs;

    public EnterToSendIdlePolicy(
        long unfocusedDeactivateThresholdMs = DefaultUnfocusedDeactivateThresholdMs,
        long searchBoxDeactivateThresholdMs = DefaultSearchBoxDeactivateThresholdMs)
    {
        _unfocusedDeactivateThresholdMs = Math.Max(500, unfocusedDeactivateThresholdMs);
        _searchBoxDeactivateThresholdMs = Math.Max(200, searchBoxDeactivateThresholdMs);
    }

    public void Reset()
    {
        _unfocusedSinceMs = null;
        _searchBoxSinceMs = null;
    }

    public EnterToSendIdleDecision Evaluate(EnterToSendObservationKind observation, long nowMs)
    {
        switch (observation)
        {
            case EnterToSendObservationKind.ComposerFocused:
                _unfocusedSinceMs = null;
                _searchBoxSinceMs = null;
                return new EnterToSendIdleDecision(EnterToSendIdleAction.Poll, DefaultFocusedPollIntervalMs);

            case EnterToSendObservationKind.CmdPalOtherControlFocused:
                _unfocusedSinceMs = null;
                _searchBoxSinceMs = null;
                return new EnterToSendIdleDecision(EnterToSendIdleAction.Poll, DefaultCmdPalIdlePollIntervalMs);

            case EnterToSendObservationKind.CmdPalSearchBoxFocused:
                _unfocusedSinceMs = null;
                _searchBoxSinceMs ??= nowMs;
                if (nowMs - _searchBoxSinceMs.Value >= _searchBoxDeactivateThresholdMs)
                {
                    Reset();
                    return new EnterToSendIdleDecision(EnterToSendIdleAction.DeactivateComposer, 0);
                }

                return new EnterToSendIdleDecision(EnterToSendIdleAction.Poll, DefaultCmdPalIdlePollIntervalMs);

            case EnterToSendObservationKind.CmdPalUnfocused:
            default:
                _searchBoxSinceMs = null;
                _unfocusedSinceMs ??= nowMs;
                var elapsed = nowMs - _unfocusedSinceMs.Value;
                if (elapsed >= _unfocusedDeactivateThresholdMs)
                {
                    Reset();
                    return new EnterToSendIdleDecision(EnterToSendIdleAction.DeactivateComposer, 0);
                }

                var remaining = (int)Math.Clamp(
                    _unfocusedDeactivateThresholdMs - elapsed,
                    50,
                    _unfocusedDeactivateThresholdMs);
                return new EnterToSendIdleDecision(EnterToSendIdleAction.WaitForForegroundOrTimeout, remaining);
        }
    }
}
