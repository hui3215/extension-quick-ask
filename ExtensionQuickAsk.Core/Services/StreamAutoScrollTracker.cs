using System.Collections.Concurrent;

namespace ExtensionQuickAsk.Core.Services;

public readonly record struct ScrollViewportMetrics(
    bool VerticallyScrollable,
    double VerticalScrollPercent,
    double VerticalViewSize);

public enum AutoScrollAction
{
    None = 0,
    ScrollToTarget = 1,
    PauseByUser = 2,
    WaitForInteraction = 3,
}

public readonly record struct AutoScrollDecision(
    AutoScrollAction Action,
    double TargetScrollPercent = 100.0,
    bool ShouldContinueAnimating = false);

/// <summary>
/// Tracks per-session smooth auto-scroll state during AI streaming using viewport-normalized offsets
/// and frame-rate-independent exponential ease-out interpolation so scrolling glides smoothly
/// instead of snapping, while accurately detecting manual upward scrolling.
/// </summary>
public sealed class StreamAutoScrollTracker
{
    private const double BottomReengagePercent = 96.0;
    private const double BottomReengageMaxDistanceViewportUnits = 0.06;
    private const double BottomSettledPercent = 99.6;
    private const double BottomSettledMaxDistanceViewportUnits = 0.008;
    private const double UpwardMoveToleranceViewportUnits = 0.045;
    private const double ForwardProgressEpsilonViewportUnits = 0.004;
    private const double IntermediatePullbackMinGainViewportUnits = 0.015;
    private const double TargetReachedToleranceViewportUnits = 0.055;
    private const double MaxCompositorLeadViewportUnits = 0.28;
    private const long StaleCompositorTimeoutMs = 260;

    // Smooth ease-out physics (in viewport-height units per second)
    private const double DefaultFrameSeconds = 0.016;
    private const double MinFrameSeconds = 0.010;
    private const double MaxFrameSeconds = 0.033;
    private const long IdleFrameResetGapMs = 70;
    private const double EaseOutRatePerSecond = 8.5;
    private const double MinScrollVelocityViewportUnitsPerSecond = 0.38;
    private const double MaxScrollVelocityViewportUnitsPerSecond = 5.5;

    private readonly ConcurrentDictionary<string, SessionScrollState> _states = new(StringComparer.Ordinal);

    public void ResetSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        var state = _states.GetOrAdd(sessionId, static _ => new SessionScrollState());
        lock (state.SyncRoot)
        {
            state.ResetTracking(clearUserPaused: true);
        }
    }

    public bool IsUserPaused(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_states.TryGetValue(sessionId, out var state))
        {
            return false;
        }

        lock (state.SyncRoot)
        {
            return state.UserPaused;
        }
    }

    public void ClearSession(string sessionId)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            _states.TryRemove(sessionId, out _);
        }
    }

    public AutoScrollDecision Evaluate(
        string sessionId,
        ScrollViewportMetrics metrics,
        bool isPointerDown,
        long nowMs)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return new AutoScrollDecision(AutoScrollAction.None);
        }

        if (isPointerDown)
        {
            if (_states.TryGetValue(sessionId, out var activeState))
            {
                lock (activeState.SyncRoot)
                {
                    activeState.LastEvaluateMs = 0;
                }
            }

            return new AutoScrollDecision(AutoScrollAction.WaitForInteraction);
        }

        var state = _states.GetOrAdd(sessionId, static _ => new SessionScrollState());
        lock (state.SyncRoot)
        {
            if (!metrics.VerticallyScrollable ||
                double.IsNaN(metrics.VerticalViewSize) ||
                double.IsInfinity(metrics.VerticalViewSize) ||
                metrics.VerticalViewSize <= 0.0 ||
                metrics.VerticalViewSize >= 99.9)
            {
                state.ResetTracking(clearUserPaused: true);
                return new AutoScrollDecision(AutoScrollAction.None);
            }

            if (double.IsNaN(metrics.VerticalScrollPercent) ||
                double.IsInfinity(metrics.VerticalScrollPercent) ||
                metrics.VerticalScrollPercent < 0.0)
            {
                return new AutoScrollDecision(AutoScrollAction.None);
            }

            var clampedPercent = Math.Clamp(metrics.VerticalScrollPercent, 0.0, 100.0);
            var maxU = (100.0 / metrics.VerticalViewSize) - 1.0;
            if (maxU <= 0.0001)
            {
                state.ResetTracking(clearUserPaused: true);
                return new AutoScrollDecision(AutoScrollAction.None);
            }

            var currentU = (clampedPercent / 100.0) * maxU;
            var distanceFromBottomU = maxU - currentU;

            var isNearBottom = clampedPercent >= BottomReengagePercent &&
                               distanceFromBottomU <= BottomReengageMaxDistanceViewportUnits;
            var isStrictlyAtBottom = clampedPercent >= BottomSettledPercent ||
                                     (clampedPercent >= BottomReengagePercent &&
                                      distanceFromBottomU <= BottomSettledMaxDistanceViewportUnits);

            if (isStrictlyAtBottom)
            {
                state.UserPaused = false;
                state.HasAutoScrolled = true;
                state.LastObservedU = currentU;
                state.LastCommandedU = maxU;
                state.AnimatedU = maxU;
                state.LastProgressMs = nowMs;
                state.LastEvaluateMs = nowMs;
                return new AutoScrollDecision(AutoScrollAction.None, 100.0, ShouldContinueAnimating: false);
            }

            if (isNearBottom)
            {
                state.UserPaused = false;
                state.HasAutoScrolled = true;
                var dt = ComputeFrameDeltaSeconds(state, nowMs);
                state.LastObservedU = currentU;
                state.LastProgressMs = nowMs;
                state.LastEvaluateMs = nowMs;
                return AdvanceSmoothStepLocked(state, currentU, maxU, dt);
            }

            if (state.UserPaused)
            {
                state.LastObservedU = currentU;
                state.LastEvaluateMs = nowMs;
                return new AutoScrollDecision(AutoScrollAction.None);
            }

            var isWakingFromIdle = state.LastEvaluateMs <= 0 || (nowMs - state.LastEvaluateMs) > IdleFrameResetGapMs;
            var frameDt = ComputeFrameDeltaSeconds(state, nowMs);

            if (!state.HasAutoScrolled)
            {
                state.HasAutoScrolled = true;
                state.LastObservedU = currentU;
                state.AnimatedU = currentU;
                state.LastCommandedU = currentU;
                state.LastProgressMs = nowMs;
                state.LastEvaluateMs = nowMs;
                return AdvanceSmoothStepLocked(state, currentU, maxU, frameDt);
            }

            // Case A: Viewport physically moved upward relative to last observed offset.
            if (currentU < state.LastObservedU - UpwardMoveToleranceViewportUnits)
            {
                state.UserPaused = true;
                state.LastObservedU = currentU;
                state.AnimatedU = currentU;
                state.LastCommandedU = currentU;
                state.LastEvaluateMs = nowMs;
                return new AutoScrollDecision(AutoScrollAction.PauseByUser);
            }

            // Case B: When waking from idle (previous command had ample time to commit), landing strictly
            // between LastObservedU and LastCommandedU indicates user scrolled back up.
            // During active 16ms frames, a 1-2 frame compositor pipeline naturally reports intermediate values.
            if (isWakingFromIdle &&
                currentU > state.LastObservedU + IntermediatePullbackMinGainViewportUnits &&
                currentU < state.LastCommandedU - TargetReachedToleranceViewportUnits)
            {
                state.UserPaused = true;
                state.LastObservedU = currentU;
                state.AnimatedU = currentU;
                state.LastCommandedU = currentU;
                state.LastEvaluateMs = nowMs;
                return new AutoScrollDecision(AutoScrollAction.PauseByUser);
            }

            // Track forward progress vs compositor/UIA commit lag.
            var reachedCommandedTarget = currentU >= state.LastCommandedU - TargetReachedToleranceViewportUnits;
            var movedForward = currentU > state.LastObservedU + ForwardProgressEpsilonViewportUnits;

            if (reachedCommandedTarget || movedForward)
            {
                state.LastProgressMs = nowMs;
            }
            else if (nowMs - state.LastProgressMs >= StaleCompositorTimeoutMs)
            {
                // No forward progress for an extended window -> pause safely instead of fighting user or host.
                state.UserPaused = true;
                state.LastObservedU = currentU;
                state.AnimatedU = currentU;
                state.LastCommandedU = currentU;
                state.LastEvaluateMs = nowMs;
                return new AutoScrollDecision(AutoScrollAction.PauseByUser);
            }

            state.LastObservedU = currentU;
            state.LastEvaluateMs = nowMs;

            // Keep animation cursor synced if user manually scrolled downward or compositor caught up.
            var baseU = reachedCommandedTarget
                ? Math.Max(currentU, state.AnimatedU)
                : Math.Min(Math.Max(state.AnimatedU, currentU), currentU + MaxCompositorLeadViewportUnits);

            if (baseU > maxU)
            {
                baseU = maxU;
            }

            state.AnimatedU = baseU;
            return AdvanceSmoothStepLocked(state, baseU, maxU, frameDt);
        }
    }

    private static double ComputeFrameDeltaSeconds(SessionScrollState state, long nowMs)
    {
        if (state.LastEvaluateMs <= 0)
        {
            return DefaultFrameSeconds;
        }

        var elapsedMs = nowMs - state.LastEvaluateMs;
        if (elapsedMs <= 0 || elapsedMs > IdleFrameResetGapMs)
        {
            return DefaultFrameSeconds;
        }

        return Math.Clamp(elapsedMs / 1000.0, MinFrameSeconds, MaxFrameSeconds);
    }

    private static AutoScrollDecision AdvanceSmoothStepLocked(
        SessionScrollState state,
        double baseU,
        double maxU,
        double dtSeconds)
    {
        var remainingU = maxU - baseU;
        if (remainingU <= BottomSettledMaxDistanceViewportUnits)
        {
            state.AnimatedU = maxU;
            state.LastCommandedU = maxU;
            return new AutoScrollDecision(
                AutoScrollAction.ScrollToTarget,
                TargetScrollPercent: 100.0,
                ShouldContinueAnimating: false);
        }

        // Frame-rate-independent exponential ease-out with velocity floor & ceiling
        var alpha = 1.0 - Math.Exp(-EaseOutRatePerSecond * dtSeconds);
        var minStepU = MinScrollVelocityViewportUnitsPerSecond * dtSeconds;
        var maxStepU = MaxScrollVelocityViewportUnitsPerSecond * dtSeconds;
        var stepU = Math.Clamp(remainingU * alpha, minStepU, maxStepU);

        var nextU = baseU + stepU;
        if (maxU - nextU <= BottomSettledMaxDistanceViewportUnits || nextU >= maxU)
        {
            state.AnimatedU = maxU;
            state.LastCommandedU = maxU;
            return new AutoScrollDecision(
                AutoScrollAction.ScrollToTarget,
                TargetScrollPercent: 100.0,
                ShouldContinueAnimating: false);
        }

        state.AnimatedU = nextU;
        state.LastCommandedU = nextU;
        var targetPercent = Math.Clamp((nextU / maxU) * 100.0, 0.0, 100.0);
        return new AutoScrollDecision(
            AutoScrollAction.ScrollToTarget,
            TargetScrollPercent: targetPercent,
            ShouldContinueAnimating: true);
    }

    private sealed class SessionScrollState
    {
        public Lock SyncRoot { get; } = new();

        public bool HasAutoScrolled { get; set; }

        public bool UserPaused { get; set; }

        public double LastObservedU { get; set; }

        public double LastCommandedU { get; set; }

        public double AnimatedU { get; set; }

        public long LastProgressMs { get; set; }

        public long LastEvaluateMs { get; set; }

        public void ResetTracking(bool clearUserPaused)
        {
            HasAutoScrolled = false;
            if (clearUserPaused)
            {
                UserPaused = false;
            }

            LastObservedU = 0.0;
            LastCommandedU = 0.0;
            AnimatedU = 0.0;
            LastProgressMs = 0;
            LastEvaluateMs = 0;
        }
    }
}
