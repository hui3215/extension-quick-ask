using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class StreamAutoScrollTrackerTests
{
    private const double Viewport = 500.0;

    private static ScrollViewportMetrics MakeMetrics(double extentHeight, double verticalOffset, double viewportHeight = Viewport)
    {
        var scrollable = extentHeight - viewportHeight;
        if (scrollable <= 0.0)
        {
            return new ScrollViewportMetrics(
                VerticallyScrollable: false,
                VerticalScrollPercent: -1.0,
                VerticalViewSize: 100.0);
        }

        var clampedOffset = Math.Clamp(verticalOffset, 0.0, scrollable);
        var percent = (clampedOffset / scrollable) * 100.0;
        var viewSize = (viewportHeight / extentHeight) * 100.0;
        return new ScrollViewportMetrics(
            VerticallyScrollable: true,
            VerticalScrollPercent: percent,
            VerticalViewSize: viewSize);
    }

    private static double OffsetFromPercent(double extentHeight, double percent, double viewportHeight = Viewport) =>
        Math.Max(0.0, extentHeight - viewportHeight) * (Math.Clamp(percent, 0.0, 100.0) / 100.0);

    [Fact]
    public void NonScrollableContent_ReturnsNone_AndGlidesSmoothlyOnFirstOverflow()
    {
        var tracker = new StreamAutoScrollTracker();

        // Fits in viewport -> no scroll
        var d0 = tracker.Evaluate("s1", MakeMetrics(420, 0), isPointerDown: false, nowMs: 1000);
        Assert.Equal(AutoScrollAction.None, d0.Action);
        Assert.False(d0.ShouldContinueAnimating);

        // First overflow (extent 1000, scrollable 500, currently at 0) -> must glide smoothly (NOT snap to 100% in 1 frame!)
        var d1 = tracker.Evaluate("s1", MakeMetrics(1000, 0), isPointerDown: false, nowMs: 1050);
        Assert.Equal(AutoScrollAction.ScrollToTarget, d1.Action);
        Assert.InRange(d1.TargetScrollPercent, 1.0, 25.0);
        Assert.True(d1.ShouldContinueAnimating);
        Assert.False(tracker.IsUserPaused("s1"));
    }

    [Fact]
    public void MultiFrameGlide_ProgressesMonotonicallyWithEaseOut_AndSettlesAt100()
    {
        var tracker = new StreamAutoScrollTracker();
        const double extent = 1500.0; // scrollable = 1000px (2 viewports)
        var offset = 0.0;
        long t = 1000;

        var steps = new List<double>();
        var settled = false;

        for (var frame = 0; frame < 80; frame++)
        {
            var decision = tracker.Evaluate("s1", MakeMetrics(extent, offset), isPointerDown: false, nowMs: t);
            Assert.Equal(AutoScrollAction.ScrollToTarget, decision.Action);

            var nextOffset = OffsetFromPercent(extent, decision.TargetScrollPercent);
            var deltaPx = nextOffset - offset;
            Assert.True(deltaPx > 0.0, $"Frame {frame} should advance monotonically.");
            // Velocity ceiling ensures smooth visible scrolling (~44px/frame max at 16ms)
            Assert.True(deltaPx <= 50.0, $"Frame {frame} jumped {deltaPx:F1}px which is too abrupt.");

            steps.Add(deltaPx);
            offset = nextOffset;
            t += 16;

            if (!decision.ShouldContinueAnimating)
            {
                Assert.Equal(100.0, decision.TargetScrollPercent);
                settled = true;
                break;
            }
        }

        Assert.True(settled, "Smooth glide should settle cleanly at 100%.");
        Assert.True(steps.Count >= 20, $"Expected multi-frame smooth glide across 1000px, got {steps.Count} frames.");
        // Ease-out verification: later deceleration frames move less per frame than early frames
        Assert.True(steps[^2] < steps[0], "Glide should decelerate smoothly (ease-out) near bottom.");

        // Next idle frame at 100% produces None
        var idle = tracker.Evaluate("s1", MakeMetrics(extent, offset), isPointerDown: false, nowMs: t);
        Assert.Equal(AutoScrollAction.None, idle.Action);
        Assert.False(idle.ShouldContinueAnimating);
    }

    [Fact]
    public void RapidStreamingGrowth_WithSeverePercentDrop_ContinuesSmoothGlideWithoutFalsePause()
    {
        var tracker = new StreamAutoScrollTracker();

        // Settle at bottom of extent=1000 (offset=500)
        var d0 = tracker.Evaluate("s1", MakeMetrics(1000, 500), isPointerDown: false, nowMs: 1000);
        Assert.Equal(AutoScrollAction.None, d0.Action);

        // Idle gap 200ms later, massive burst adds +1500px (extent=2500, scrollable=2000), physical offset stayed at 500px!
        // VerticalScrollPercent dropped to 25%, yet user did NOT scroll up.
        // Also verifies wake-up dt clamping (doesn't snap on the 200ms gap).
        var burstMetrics = MakeMetrics(2500, 500);
        Assert.Equal(25.0, burstMetrics.VerticalScrollPercent, precision: 3);

        var d1 = tracker.Evaluate("s1", burstMetrics, isPointerDown: false, nowMs: 1200);
        Assert.Equal(AutoScrollAction.ScrollToTarget, d1.Action);
        Assert.True(d1.ShouldContinueAnimating);
        Assert.InRange(d1.TargetScrollPercent, 25.5, 30.0); // Smooth first step from 25%
        Assert.False(tracker.IsUserPaused("s1"));
    }

    [Fact]
    public void UserScrollsUp_DuringActiveAnimationOrInLongConversation_ImmediatelyPauses()
    {
        var tracker = new StreamAutoScrollTracker();

        // Long conversation: extent=5000, scrollable=4500, settled at bottom
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s1", MakeMetrics(5000, 4500), isPointerDown: false, nowMs: 1000).Action);

        // Content grows to 5200 -> starts smooth glide from 4500
        var d1 = tracker.Evaluate("s1", MakeMetrics(5200, 4500), isPointerDown: false, nowMs: 1100);
        Assert.Equal(AutoScrollAction.ScrollToTarget, d1.Action);

        // User scrolls UP by 1 wheel notch (100px -> offset=4400; percent is still ~93.6%, or at 4600 on settled 4700 -> 97.87%)
        var d2 = tracker.Evaluate("s1", MakeMetrics(5200, 4400), isPointerDown: false, nowMs: 1116);
        Assert.Equal(AutoScrollAction.PauseByUser, d2.Action);
        Assert.False(d2.ShouldContinueAnimating);
        Assert.True(tracker.IsUserPaused("s1"));

        // Further streaming growth while user stays at 4400 -> remains paused
        var d3 = tracker.Evaluate("s1", MakeMetrics(5800, 4400), isPointerDown: false, nowMs: 1200);
        Assert.Equal(AutoScrollAction.None, d3.Action);
        Assert.True(tracker.IsUserPaused("s1"));

        // Also test 1-notch up from settled bottom of a 10-page doc (4700 -> 4600, percent = 97.87%)
        tracker.ResetSession("s2");
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s2", MakeMetrics(5200, 4700), isPointerDown: false, nowMs: 1000).Action);
        var notch = MakeMetrics(5200, 4600);
        Assert.True(notch.VerticalScrollPercent > 97.0);
        var dNotch = tracker.Evaluate("s2", notch, isPointerDown: false, nowMs: 1050);
        Assert.Equal(AutoScrollAction.PauseByUser, dNotch.Action);
        Assert.True(tracker.IsUserPaused("s2"));
    }

    [Fact]
    public void UserScrollsBackToBottom_ResumesSmoothAutoScroll()
    {
        var tracker = new StreamAutoScrollTracker();

        // Settled at 1000 (extent 1500), user scrolls up to 200 -> paused
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s1", MakeMetrics(1500, 1000), isPointerDown: false, nowMs: 1000).Action);
        Assert.Equal(AutoScrollAction.PauseByUser, tracker.Evaluate("s1", MakeMetrics(1800, 200), isPointerDown: false, nowMs: 1100).Action);
        Assert.True(tracker.IsUserPaused("s1"));

        // Halfway down -> still paused
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s1", MakeMetrics(1800, 900), isPointerDown: false, nowMs: 1200).Action);
        Assert.True(tracker.IsUserPaused("s1"));

        // Back near bottom (1285 of 1300 scrollable -> 15px from bottom) -> re-engages smoothly
        var reengage = tracker.Evaluate("s1", MakeMetrics(1800, 1285), isPointerDown: false, nowMs: 1300);
        Assert.Equal(AutoScrollAction.ScrollToTarget, reengage.Action);
        Assert.False(tracker.IsUserPaused("s1"));

        // Next chunk arrives -> glides smoothly again
        var next = tracker.Evaluate("s1", MakeMetrics(2100, 1300), isPointerDown: false, nowMs: 1400);
        Assert.Equal(AutoScrollAction.ScrollToTarget, next.Action);
        Assert.True(next.ShouldContinueAnimating);
    }

    [Fact]
    public void CompositorPipelineLag_DoesNotFalselyPauseDuringSmooth60FpsFrames()
    {
        var tracker = new StreamAutoScrollTracker();
        const double extent = 1500.0; // scrollable = 1000px

        // Frame 1 (t=0): at 0px -> commands ~44px
        var f1 = tracker.Evaluate("s1", MakeMetrics(extent, 0), isPointerDown: false, nowMs: 1000);
        Assert.Equal(AutoScrollAction.ScrollToTarget, f1.Action);
        var target1Px = OffsetFromPercent(extent, f1.TargetScrollPercent);

        // Frame 2 (t=16): compositor hasn't committed frame 1 yet (still reads 0px) -> continues smoothly
        var f2 = tracker.Evaluate("s1", MakeMetrics(extent, 0), isPointerDown: false, nowMs: 1016);
        Assert.Equal(AutoScrollAction.ScrollToTarget, f2.Action);
        Assert.False(tracker.IsUserPaused("s1"));

        // Frame 3 (t=32): frame 1's offset finally arrives (strictly between 0 and f2's command) -> must NOT falsely pause!
        var f3 = tracker.Evaluate("s1", MakeMetrics(extent, target1Px), isPointerDown: false, nowMs: 1032);
        Assert.Equal(AutoScrollAction.ScrollToTarget, f3.Action);
        Assert.False(tracker.IsUserPaused("s1"));
    }

    [Fact]
    public void PersistentCompositorRejection_PausesAfterTimeout()
    {
        var tracker = new StreamAutoScrollTracker();
        const double extent = 1500.0;

        // Continuously stuck at 0px across 300ms -> pauses safely instead of fighting
        var paused = false;
        for (long t = 1000; t <= 1400; t += 16)
        {
            var d = tracker.Evaluate("s1", MakeMetrics(extent, 0), isPointerDown: false, nowMs: t);
            if (d.Action == AutoScrollAction.PauseByUser)
            {
                paused = true;
                break;
            }
        }

        Assert.True(paused);
        Assert.True(tracker.IsUserPaused("s1"));
    }

    [Fact]
    public void ContentShrink_WhenReasoningCollapsesAtBottom_DoesNotPause()
    {
        var tracker = new StreamAutoScrollTracker();

        // Settled at bottom of reasoning (extent 2000, offset 1500)
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s1", MakeMetrics(2000, 1500), isPointerDown: false, nowMs: 1000).Action);

        // Reasoning collapses: extent shrinks to 900, WinUI clamps offset to 400 (100%)
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s1", MakeMetrics(900, 400), isPointerDown: false, nowMs: 1100).Action);
        Assert.False(tracker.IsUserPaused("s1"));

        // Answer grows to 1300 -> resumes smooth scrolling
        var next = tracker.Evaluate("s1", MakeMetrics(1300, 400), isPointerDown: false, nowMs: 1200);
        Assert.Equal(AutoScrollAction.ScrollToTarget, next.Action);
        Assert.True(next.ShouldContinueAnimating);
    }

    [Fact]
    public void PointerDown_WaitsForInteraction_AndRespectsDragResult()
    {
        var tracker = new StreamAutoScrollTracker();

        // Settled at bottom (offset 1000 at extent 1500)
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("s1", MakeMetrics(1500, 1000), isPointerDown: false, nowMs: 1000).Action);

        // User drags scrollbar thumb up to 300 while holding mouse button -> wait, never fight
        var waiting = tracker.Evaluate("s1", MakeMetrics(1600, 300), isPointerDown: true, nowMs: 1050);
        Assert.Equal(AutoScrollAction.WaitForInteraction, waiting.Action);
        Assert.False(waiting.ShouldContinueAnimating);
        Assert.False(tracker.IsUserPaused("s1"));

        // User releases mouse at 300 -> pauses immediately
        var released = tracker.Evaluate("s1", MakeMetrics(1700, 300), isPointerDown: false, nowMs: 1150);
        Assert.Equal(AutoScrollAction.PauseByUser, released.Action);
        Assert.True(tracker.IsUserPaused("s1"));
    }

    [Fact]
    public void ResetSession_ClearsUserPause_AndSessionsAreIsolated()
    {
        var tracker = new StreamAutoScrollTracker();

        // Pause session A
        Assert.Equal(AutoScrollAction.None, tracker.Evaluate("a", MakeMetrics(1500, 1000), isPointerDown: false, nowMs: 1000).Action);
        Assert.Equal(AutoScrollAction.PauseByUser, tracker.Evaluate("a", MakeMetrics(1600, 200), isPointerDown: false, nowMs: 1100).Action);
        Assert.True(tracker.IsUserPaused("a"));

        // Session B is unaffected
        Assert.False(tracker.IsUserPaused("b"));
        var b = tracker.Evaluate("b", MakeMetrics(1500, 0), isPointerDown: false, nowMs: 1100);
        Assert.Equal(AutoScrollAction.ScrollToTarget, b.Action);
        Assert.True(b.ShouldContinueAnimating);

        // Reset session A on follow-up -> resumes smooth glide
        tracker.ResetSession("a");
        Assert.False(tracker.IsUserPaused("a"));
        var aNext = tracker.Evaluate("a", MakeMetrics(1800, 200), isPointerDown: false, nowMs: 1200);
        Assert.Equal(AutoScrollAction.ScrollToTarget, aNext.Action);
        Assert.True(aNext.ShouldContinueAnimating);

        tracker.ClearSession("a");
        Assert.False(tracker.IsUserPaused("a"));
    }

    [Fact]
    public void WinUiLayoutSafePacing_GlidesInFewLayoutSafeSteps_AndStillDetectsUserScrollUp()
    {
        var tracker = new StreamAutoScrollTracker(AutoScrollPacingOptions.WinUiLayoutSafe);
        const double extent = 1500.0; // scrollable = 1000px (2 viewports)
        var offset = 0.0;
        long t = 1000;

        var steps = new List<double>();
        var settled = false;

        for (var frame = 0; frame < 30; frame++)
        {
            var decision = tracker.Evaluate("s-safe", MakeMetrics(extent, offset), isPointerDown: false, nowMs: t);
            Assert.Equal(AutoScrollAction.ScrollToTarget, decision.Action);

            var nextOffset = OffsetFromPercent(extent, decision.TargetScrollPercent);
            Assert.True(nextOffset > offset);
            steps.Add(nextOffset - offset);
            offset = nextOffset;
            t += 180;

            if (!decision.ShouldContinueAnimating)
            {
                Assert.Equal(100.0, decision.TargetScrollPercent);
                settled = true;
                break;
            }
        }

        Assert.True(settled, "WinUiLayoutSafe pacing should settle cleanly at 100%.");
        // Smooth multi-step glide without hammering ScrollPresenter at 60fps
        Assert.InRange(steps.Count, 2, 8);

        // User scrolls up by one wheel notch -> immediately pauses
        var paused = tracker.Evaluate("s-safe", MakeMetrics(extent + 200, offset - 100), isPointerDown: false, nowMs: t + 180);
        Assert.Equal(AutoScrollAction.PauseByUser, paused.Action);
        Assert.True(tracker.IsUserPaused("s-safe"));
    }
}
