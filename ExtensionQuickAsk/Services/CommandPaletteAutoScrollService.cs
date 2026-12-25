using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ExtensionQuickAsk.Services;

internal enum StreamScrollEventKind
{
    None = 0,
    StartedOrOpened = 1,
    ContentUpdated = 2,
    Completed = 3,
    ClearSession = 4,
}

internal readonly record struct StreamScrollNotice(
    StreamScrollEventKind Kind,
    string? SessionId = null,
    string? PageTitle = null,
    bool LayoutRebuilt = false);

/// <summary>
/// Follows the bottom of PowerToys Command Palette's active ContentPage ScrollView during AI streaming
/// via Windows UI Automation (IUIAutomationScrollPattern) on a dedicated MTA background thread.
/// Non-focus-stealing, pointer-aware, user scroll-up aware, and fully NativeAOT/Trim safe.
/// </summary>
internal sealed unsafe partial class CommandPaletteAutoScrollService : IDisposable
{
    // Layout-safe WinUI 3 ScrollPresenter cadence: give XAML 11+ VSync frames to finish
    // Measure/Arrange and image decoding after RaiseItemsChanged and between SetScrollPercent calls
    // so we never trigger Microsoft.UI.Xaml.LayoutCycleException (0x802B0014).
    private const int AnimationFrameIntervalMs = 180;
    private const int StreamContentDelayMs = 220;
    private const int InitialPass1DelayMs = 320;
    private const int InitialPass2DelayMs = 680;
    private const int CompletePass1DelayMs = 320;
    private const int CompletePass2DelayMs = 680;
    private const long LayoutRebuildQuietWindowMs = 320;
    private const long TransientErrorBackoffMs = 500;
    private const long AccessDeniedBackoffMs = 10_000;

    private const int HrAccessDenied = unchecked((int)0x80070005);
    private const int HrElementNotAvailable = unchecked((int)0x80040201);
    private const int HrElementNotEnabled = unchecked((int)0x80040200);
    private const int HrInvalidOperation = unchecked((int)0x80131509);
    private const int HrRpcServerUnavailable = unchecked((int)0x800706BA);

    // CLSID_CUIAutomation {FF48DBA4-60EF-4201-AA87-54103EEF594E}
    private static readonly Guid ClsidCuiAutomation = new(0xFF48DBA4, 0x60EF, 0x4201, 0xAA, 0x87, 0x54, 0x10, 0x3E, 0xEF, 0x59, 0x4E);

    private readonly Func<GlobalChatSettings> _settingsAccessor;
    private readonly Func<string?> _currentlyViewingSessionAccessor;
    private readonly StreamAutoScrollTracker _tracker = new(AutoScrollPacingOptions.WinUiLayoutSafe);
    private readonly Lock _scheduleLock = new();
    private readonly AutoResetEvent _signal = new(false);

    private Thread? _workerThread;
    private bool _disposed;

    // Pending scheduled scroll target (coalesced)
    private string? _pendingSessionId;
    private string? _pendingPageTitle;
    private long _primaryDueTickMs;
    private long _secondaryDueTickMs;
    private long _layoutQuietUntilTickMs;
    private bool _forceInvalidateCache;

    // MTA worker thread-only state (never touched outside WorkerLoop)
    private IUIAutomation* _uia;
    private HWND _cachedHwnd;
    private string? _cachedSessionId;
    private IUIAutomationElement* _cachedScrollElement;
    private IUIAutomationScrollPattern* _cachedScrollPattern;
    private IUIAutomationElement* _cachedDetailsElement;
    private uint _lastCheckedPid;
    private bool _lastPidIsCmdPal;
    private HWND _deniedHwnd;
    private long _deniedUntilTickMs;
    private bool _loggedAccessDenied;

    public CommandPaletteAutoScrollService(
        Func<GlobalChatSettings> settingsAccessor,
        Func<string?> currentlyViewingSessionAccessor)
    {
        _settingsAccessor = settingsAccessor;
        _currentlyViewingSessionAccessor = currentlyViewingSessionAccessor;
    }

    public void NotifyStreamStartedOrOpened(string? sessionId, string? expectedPageTitle, bool layoutRebuilt = true)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_settingsAccessor().AutoScrollDuringStreaming)
        {
            return;
        }

        _tracker.ResetSession(sessionId);
        SchedulePasses(
            sessionId,
            expectedPageTitle,
            InitialPass1DelayMs,
            InitialPass2DelayMs,
            overwriteExistingDue: true,
            layoutRebuilt: layoutRebuilt);
    }

    public void NotifyStreamContentUpdated(string? sessionId, string? expectedPageTitle, bool layoutRebuilt = false)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_settingsAccessor().AutoScrollDuringStreaming)
        {
            return;
        }

        // Coalesce without starving during continuous streaming: keep earliest armed pass if already queued.
        SchedulePasses(
            sessionId,
            expectedPageTitle,
            layoutRebuilt ? InitialPass1DelayMs : StreamContentDelayMs,
            secondaryDelayMs: layoutRebuilt ? InitialPass2DelayMs : 0,
            overwriteExistingDue: layoutRebuilt,
            layoutRebuilt: layoutRebuilt);
    }

    public void NotifyStreamCompleted(string? sessionId, string? expectedPageTitle, bool layoutRebuilt)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_settingsAccessor().AutoScrollDuringStreaming)
        {
            return;
        }

        if (_tracker.IsUserPaused(sessionId))
        {
            return;
        }

        SchedulePasses(
            sessionId,
            expectedPageTitle,
            CompletePass1DelayMs,
            layoutRebuilt ? CompletePass2DelayMs : 0,
            overwriteExistingDue: true,
            layoutRebuilt: layoutRebuilt);
    }

    public void ClearSession(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        _tracker.ClearSession(sessionId);
        lock (_scheduleLock)
        {
            if (string.Equals(_pendingSessionId, sessionId, StringComparison.Ordinal))
            {
                _pendingSessionId = null;
                _pendingPageTitle = null;
                _primaryDueTickMs = 0;
                _secondaryDueTickMs = 0;
            }
        }
    }

    public void Dispatch(StreamScrollNotice notice)
    {
        switch (notice.Kind)
        {
            case StreamScrollEventKind.StartedOrOpened:
                NotifyStreamStartedOrOpened(notice.SessionId, notice.PageTitle, notice.LayoutRebuilt);
                break;
            case StreamScrollEventKind.ContentUpdated:
                NotifyStreamContentUpdated(notice.SessionId, notice.PageTitle, notice.LayoutRebuilt);
                break;
            case StreamScrollEventKind.Completed:
                NotifyStreamCompleted(notice.SessionId, notice.PageTitle, notice.LayoutRebuilt);
                break;
            case StreamScrollEventKind.ClearSession:
                ClearSession(notice.SessionId);
                break;
        }
    }

    public void Dispose()
    {
        Thread? threadToJoin;
        lock (_scheduleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _pendingSessionId = null;
            _pendingPageTitle = null;
            _primaryDueTickMs = 0;
            _secondaryDueTickMs = 0;
            threadToJoin = _workerThread;
        }

        try
        {
            _signal.Set();
        }
        catch
        {
        }

        if (threadToJoin is not null && threadToJoin.IsAlive)
        {
            try
            {
                threadToJoin.Join(millisecondsTimeout: 1000);
            }
            catch
            {
            }
        }

        _signal.Dispose();
    }

    private void SchedulePasses(
        string sessionId,
        string? expectedPageTitle,
        int primaryDelayMs,
        int secondaryDelayMs,
        bool overwriteExistingDue,
        bool layoutRebuilt)
    {
        var now = Environment.TickCount64;

        lock (_scheduleLock)
        {
            if (_disposed)
            {
                return;
            }

            EnsureWorkerStartedLocked();

            if (layoutRebuilt)
            {
                _layoutQuietUntilTickMs = Math.Max(_layoutQuietUntilTickMs, now + LayoutRebuildQuietWindowMs);
                _forceInvalidateCache = true;
            }

            var primaryDue = Math.Max(now + Math.Max(0, primaryDelayMs), _layoutQuietUntilTickMs);
            var secondaryDue = secondaryDelayMs > 0
                ? Math.Max(now + secondaryDelayMs, primaryDue + 260)
                : 0;

            var sameSession = string.Equals(_pendingSessionId, sessionId, StringComparison.Ordinal);
            _pendingSessionId = sessionId;
            _pendingPageTitle = expectedPageTitle;

            if (overwriteExistingDue || !sameSession || _primaryDueTickMs == 0)
            {
                _primaryDueTickMs = primaryDue;
            }
            else if (primaryDue < _primaryDueTickMs)
            {
                _primaryDueTickMs = primaryDue;
            }
            else
            {
                // An earlier animation frame is already armed; preserve a post-layout check for this new chunk.
                _secondaryDueTickMs = Math.Max(_secondaryDueTickMs, primaryDue);
            }

            if (secondaryDue > 0)
            {
                _secondaryDueTickMs = Math.Max(_secondaryDueTickMs, secondaryDue);
            }
            else if (!sameSession || overwriteExistingDue)
            {
                _secondaryDueTickMs = 0;
            }
        }

        try
        {
            _signal.Set();
        }
        catch
        {
        }
    }

    private void EnsureWorkerStartedLocked()
    {
        if (_workerThread is not null)
        {
            return;
        }

        _workerThread = new Thread(WorkerLoop)
        {
            Name = "QuickAsk.AutoScrollUia",
            IsBackground = true,
        };
        _workerThread.SetApartmentState(ApartmentState.MTA);
        _workerThread.Start();
    }

    private void WorkerLoop()
    {
        var comInitHr = PInvoke.CoInitializeEx(COINIT.COINIT_MULTITHREADED);
        var comInitialized = comInitHr.Succeeded;

        try
        {
            var createHr = PInvoke.CoCreateInstance(
                ClsidCuiAutomation,
                null,
                CLSCTX.CLSCTX_INPROC_SERVER,
                IUIAutomation.IID_Guid,
                out var rawUia);

            if (createHr.Failed || rawUia is null)
            {
                DiagnosticLogger.LogWarning("AutoScroll", $"UIA init failed: 0x{createHr.Value:X8}");
                return;
            }

            _uia = (IUIAutomation*)rawUia;

            while (true)
            {
                string? sessionId;
                string? pageTitle;
                bool invalidateCache;
                int waitMs;

                lock (_scheduleLock)
                {
                    if (_disposed)
                    {
                        break;
                    }

                    invalidateCache = _forceInvalidateCache;
                    if (_primaryDueTickMs == 0 || string.IsNullOrWhiteSpace(_pendingSessionId))
                    {
                        sessionId = null;
                        pageTitle = null;
                        waitMs = Timeout.Infinite;
                    }
                    else
                    {
                        var now = Environment.TickCount64;
                        var effectiveDue = Math.Max(_primaryDueTickMs, _layoutQuietUntilTickMs);
                        var remaining = effectiveDue - now;
                        if (remaining > 0)
                        {
                            sessionId = null;
                            pageTitle = null;
                            waitMs = (int)Math.Min(remaining, 60_000);
                        }
                        else
                        {
                            sessionId = _pendingSessionId;
                            pageTitle = _pendingPageTitle;
                            _forceInvalidateCache = false;
                            if (_secondaryDueTickMs > 0)
                            {
                                _primaryDueTickMs = _secondaryDueTickMs;
                                _secondaryDueTickMs = 0;
                            }
                            else
                            {
                                _primaryDueTickMs = 0;
                            }

                            waitMs = 0;
                        }
                    }
                }

                if (sessionId is not null)
                {
                    if (invalidateCache)
                    {
                        InvalidateCachedTarget();
                    }

                    var continueAnimating = TryAutoScrollPass(sessionId, pageTitle);
                    if (continueAnimating)
                    {
                        var nextFrameDue = Environment.TickCount64 + AnimationFrameIntervalMs;
                        lock (_scheduleLock)
                        {
                            if (!_disposed && string.Equals(_pendingSessionId, sessionId, StringComparison.Ordinal))
                            {
                                var safeDue = Math.Max(nextFrameDue, _layoutQuietUntilTickMs);
                                if (_primaryDueTickMs > safeDue)
                                {
                                    _secondaryDueTickMs = Math.Max(_secondaryDueTickMs, _primaryDueTickMs);
                                    _primaryDueTickMs = safeDue;
                                }
                                else if (_primaryDueTickMs == 0)
                                {
                                    _primaryDueTickMs = safeDue;
                                }
                            }
                        }
                    }

                    continue;
                }

                _signal.WaitOne(waitMs);
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogWarning("AutoScroll", $"Worker stopped: {ex.Message}");
        }
        finally
        {
            InvalidateCachedTarget();
            if (_uia is not null)
            {
                _uia->Release();
                _uia = null;
            }

            if (comInitialized)
            {
                PInvoke.CoUninitialize();
            }
        }
    }

    private bool TryAutoScrollPass(string sessionId, string? expectedPageTitle)
    {
        if (_uia is null || !_settingsAccessor().AutoScrollDuringStreaming)
        {
            return false;
        }

        if (!string.Equals(_currentlyViewingSessionAccessor(), sessionId, StringComparison.Ordinal))
        {
            return false;
        }

        var fgHwnd = PInvoke.GetForegroundWindow();
        if (fgHwnd.IsNull || !IsCommandPaletteWindow(fgHwnd))
        {
            return false;
        }

        var now = Environment.TickCount64;
        if (fgHwnd == _deniedHwnd && now < _deniedUntilTickMs)
        {
            return false;
        }

        // Skip while any mouse button is held down so we never fight scrollbar dragging, context menus, or text selection.
        var isPointerDown = (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_LBUTTON) & 0x8000) != 0 ||
                            (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_RBUTTON) & 0x8000) != 0 ||
                            (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_MBUTTON) & 0x8000) != 0;
        if (isPointerDown)
        {
            _ = _tracker.Evaluate(sessionId, default, isPointerDown: true, nowMs: now);
            return false;
        }

        var usedCached = _cachedScrollPattern is not null &&
                         _cachedHwnd == fgHwnd &&
                         string.Equals(_cachedSessionId, sessionId, StringComparison.Ordinal);

        try
        {
            if (!usedCached)
            {
                InvalidateCachedTarget();
                if (!ResolveScrollTarget(fgHwnd, sessionId, expectedPageTitle))
                {
                    return false;
                }
            }
            else if (!VerifyCachedDetailsMatch(expectedPageTitle))
            {
                InvalidateCachedTarget();
                if (!ResolveScrollTarget(fgHwnd, sessionId, expectedPageTitle))
                {
                    return false;
                }
            }

            if (_cachedScrollPattern is null)
            {
                return false;
            }

            var verticallyScrollable = (bool)_cachedScrollPattern->CurrentVerticallyScrollable;
            var verticalPercent = _cachedScrollPattern->CurrentVerticalScrollPercent;
            var verticalViewSize = _cachedScrollPattern->CurrentVerticalViewSize;

            var metrics = new ScrollViewportMetrics(
                verticallyScrollable,
                verticalPercent,
                verticalViewSize);

            var decision = _tracker.Evaluate(sessionId, metrics, isPointerDown: false, nowMs: now);
            if (decision.Action == AutoScrollAction.ScrollToTarget)
            {
                _cachedScrollPattern->SetScrollPercent(PInvoke.UIA_ScrollPatternNoScroll, decision.TargetScrollPercent);
                return decision.ShouldContinueAnimating;
            }

            if (decision.Action == AutoScrollAction.PauseByUser)
            {
                CancelPendingScheduleForSession(sessionId);
            }

            return false;
        }
        catch (COMException ex)
        {
            if (ex.HResult == HrAccessDenied)
            {
                InvalidateCachedTarget();
                _deniedHwnd = fgHwnd;
                _deniedUntilTickMs = now + AccessDeniedBackoffMs;
                if (!_loggedAccessDenied)
                {
                    _loggedAccessDenied = true;
                    DiagnosticLogger.LogWarning("AutoScroll", "UIA access denied (Command Palette may be running elevated).");
                }

                return false;
            }

            if (ex.HResult == HrInvalidOperation)
            {
                // Content transiently became non-scrollable between read and SetScrollPercent.
                ExtendLayoutQuietWindow(now + TransientErrorBackoffMs);
                return false;
            }

            InvalidateCachedTarget();
            ExtendLayoutQuietWindow(now + TransientErrorBackoffMs);
            if (usedCached &&
                (ex.HResult == HrElementNotAvailable ||
                 ex.HResult == HrElementNotEnabled ||
                 ex.HResult == HrRpcServerUnavailable))
            {
                // Cached ContentPage element was recycled/navigated; defer one retry until after quiet window.
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            InvalidateCachedTarget();
            ExtendLayoutQuietWindow(now + TransientErrorBackoffMs);
            DiagnosticLogger.LogWarning("AutoScroll", $"Pass error: {ex.Message}");
            return false;
        }
    }

    private void ExtendLayoutQuietWindow(long untilTickMs)
    {
        lock (_scheduleLock)
        {
            if (untilTickMs > _layoutQuietUntilTickMs)
            {
                _layoutQuietUntilTickMs = untilTickMs;
            }
        }
    }

    private void CancelPendingScheduleForSession(string sessionId)
    {
        lock (_scheduleLock)
        {
            if (string.Equals(_pendingSessionId, sessionId, StringComparison.Ordinal))
            {
                _primaryDueTickMs = 0;
                _secondaryDueTickMs = 0;
            }
        }
    }

    private bool VerifyCachedDetailsMatch(string? expectedPageTitle)
    {
        if (string.IsNullOrWhiteSpace(expectedPageTitle) || _cachedDetailsElement is null)
        {
            return true;
        }

        var detailsName = ReadAndFreeBstr(_cachedDetailsElement->CurrentName);
        return string.IsNullOrWhiteSpace(detailsName) ||
               string.Equals(detailsName, expectedPageTitle, StringComparison.Ordinal);
    }

    private bool ResolveScrollTarget(HWND hwnd, string sessionId, string? expectedPageTitle)
    {
        if (_uia is null)
        {
            return false;
        }

        IUIAutomationElement* windowElem = null;
        IUIAutomationElement* detailsElem = null;
        IUIAutomationElement* rootFrameElem = null;
        IUIAutomationElement* scrollElem = null;
        IUIAutomationScrollPattern* scrollPattern = null;

        try
        {
            windowElem = _uia->ElementFromHandle(hwnd);
            if (windowElem is null)
            {
                return false;
            }

            // Guard 1: Verify page identity via ShellPage's DetailsContent pane when present.
            detailsElem = FindFirstByAutomationId(windowElem, "DetailsContent");
            if (detailsElem is not null && !string.IsNullOrWhiteSpace(expectedPageTitle))
            {
                var detailsName = ReadAndFreeBstr(detailsElem->CurrentName);
                if (!string.IsNullOrWhiteSpace(detailsName) &&
                    !string.Equals(detailsName, expectedPageTitle, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            // Guard 2: Restrict search to ShellPage's RootFrame (never touch DetailsContent or Error bar).
            rootFrameElem = FindFirstByAutomationId(windowElem, "RootFrame");
            if (rootFrameElem is not null)
            {
                scrollElem = FindScrollPresenterInRootFrame(rootFrameElem);
            }
            else
            {
                // Fallback if a future Command Palette version renames RootFrame:
                // still strictly require WinUI 3 ScrollView's PART_ScrollPresenter with main content height.
                scrollElem = FindPrimaryScrollPresenterFallback(windowElem);
            }

            if (scrollElem is null)
            {
                return false;
            }

            var rawPattern = scrollElem->GetCurrentPatternAs(
                UIA_PATTERN_ID.UIA_ScrollPatternId,
                IUIAutomationScrollPattern.IID_Guid);
            if (rawPattern is null)
            {
                return false;
            }

            scrollPattern = (IUIAutomationScrollPattern*)rawPattern;

            // Transfer ownership into cache
            _cachedHwnd = hwnd;
            _cachedSessionId = sessionId;
            _cachedScrollElement = scrollElem;
            _cachedScrollPattern = scrollPattern;
            _cachedDetailsElement = detailsElem;
            scrollElem = null;
            scrollPattern = null;
            detailsElem = null;
            return true;
        }
        finally
        {
            if (scrollPattern is not null)
            {
                scrollPattern->Release();
            }

            if (scrollElem is not null)
            {
                scrollElem->Release();
            }

            if (rootFrameElem is not null)
            {
                rootFrameElem->Release();
            }

            if (detailsElem is not null)
            {
                detailsElem->Release();
            }

            if (windowElem is not null)
            {
                windowElem->Release();
            }
        }
    }

    private IUIAutomationElement* FindScrollPresenterInRootFrame(IUIAutomationElement* rootFrame)
    {
        // Primary match: WinUI 3 ContentPage <ScrollView> -> PART_ScrollPresenter + ScrollPattern
        var byPart = FindFirstByAutomationIdAndScrollable(rootFrame, "PART_ScrollPresenter");
        if (byPart is not null)
        {
            return byPart;
        }

        // Secondary fallback inside RootFrame: largest Pane supporting ScrollPattern
        // (excludes ListView/List controls and multiline Edit controls).
        return FindLargestScrollablePane(rootFrame, minHeightPx: 140);
    }

    private IUIAutomationElement* FindPrimaryScrollPresenterFallback(IUIAutomationElement* windowElem)
    {
        var candidate = FindFirstByAutomationIdAndScrollable(windowElem, "PART_ScrollPresenter");
        if (candidate is null)
        {
            return null;
        }

        var rect = candidate->CurrentBoundingRectangle;
        var height = rect.bottom - rect.top;
        if (height <= 140)
        {
            // Skip ShellPage's MaxHeight=120 error ScrollView
            candidate->Release();
            return null;
        }

        return candidate;
    }

    private IUIAutomationElement* FindFirstByAutomationId(IUIAutomationElement* scopeRoot, string automationId)
    {
        if (_uia is null)
        {
            return null;
        }

        IUIAutomationCondition* cond = null;
        try
        {
            cond = CreateStringPropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId);
            return cond is not null
                ? scopeRoot->FindFirst(TreeScope.TreeScope_Descendants, cond)
                : null;
        }
        finally
        {
            if (cond is not null)
            {
                cond->Release();
            }
        }
    }

    private IUIAutomationElement* FindFirstByAutomationIdAndScrollable(IUIAutomationElement* scopeRoot, string automationId)
    {
        if (_uia is null)
        {
            return null;
        }

        IUIAutomationCondition* idCond = null;
        IUIAutomationCondition* scrollCond = null;
        IUIAutomationCondition* andCond = null;
        try
        {
            idCond = CreateStringPropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId);
            scrollCond = CreateBoolPropertyCondition(UIA_PROPERTY_ID.UIA_IsScrollPatternAvailablePropertyId, true);
            if (idCond is null || scrollCond is null)
            {
                return null;
            }

            andCond = _uia->CreateAndCondition(idCond, scrollCond);
            return andCond is not null
                ? scopeRoot->FindFirst(TreeScope.TreeScope_Descendants, andCond)
                : null;
        }
        finally
        {
            if (andCond is not null)
            {
                andCond->Release();
            }

            if (scrollCond is not null)
            {
                scrollCond->Release();
            }

            if (idCond is not null)
            {
                idCond->Release();
            }
        }
    }

    private IUIAutomationElement* FindLargestScrollablePane(IUIAutomationElement* scopeRoot, int minHeightPx)
    {
        if (_uia is null)
        {
            return null;
        }

        IUIAutomationCondition* paneCond = null;
        IUIAutomationCondition* scrollCond = null;
        IUIAutomationCondition* andCond = null;
        IUIAutomationElementArray* matches = null;
        IUIAutomationElement* best = null;
        long bestArea = 0;

        try
        {
            paneCond = CreateIntPropertyCondition(
                UIA_PROPERTY_ID.UIA_ControlTypePropertyId,
                (int)UIA_CONTROLTYPE_ID.UIA_PaneControlTypeId);
            scrollCond = CreateBoolPropertyCondition(UIA_PROPERTY_ID.UIA_IsScrollPatternAvailablePropertyId, true);
            if (paneCond is null || scrollCond is null)
            {
                return null;
            }

            andCond = _uia->CreateAndCondition(paneCond, scrollCond);
            if (andCond is null)
            {
                return null;
            }

            matches = scopeRoot->FindAll(TreeScope.TreeScope_Descendants, andCond);
            if (matches is null)
            {
                return null;
            }

            var length = matches->Length;
            for (var i = 0; i < length; i++)
            {
                var item = matches->GetElement(i);
                if (item is null)
                {
                    continue;
                }

                var autoId = ReadAndFreeBstr(item->CurrentAutomationId);
                if (string.Equals(autoId, "DetailsContent", StringComparison.Ordinal))
                {
                    item->Release();
                    continue;
                }

                var rect = item->CurrentBoundingRectangle;
                var width = rect.right - rect.left;
                var height = rect.bottom - rect.top;
                var area = (long)Math.Max(0, width) * Math.Max(0, height);

                if (height >= minHeightPx && area > bestArea)
                {
                    if (best is not null)
                    {
                        best->Release();
                    }

                    best = item;
                    bestArea = area;
                }
                else
                {
                    item->Release();
                }
            }

            var result = best;
            best = null;
            return result;
        }
        finally
        {
            if (best is not null)
            {
                best->Release();
            }

            if (matches is not null)
            {
                matches->Release();
            }

            if (andCond is not null)
            {
                andCond->Release();
            }

            if (scrollCond is not null)
            {
                scrollCond->Release();
            }

            if (paneCond is not null)
            {
                paneCond->Release();
            }
        }
    }

    private IUIAutomationCondition* CreateStringPropertyCondition(UIA_PROPERTY_ID propertyId, string value)
    {
        if (_uia is null)
        {
            return null;
        }

        var bstrPtr = Marshal.StringToBSTR(value);
        try
        {
            var variant = default(VARIANT);
            variant.Anonymous.Anonymous.vt = VARENUM.VT_BSTR;
            variant.Anonymous.Anonymous.Anonymous.bstrVal = new BSTR(bstrPtr);
            return _uia->CreatePropertyCondition(propertyId, variant);
        }
        finally
        {
            Marshal.FreeBSTR(bstrPtr);
        }
    }

    private IUIAutomationCondition* CreateBoolPropertyCondition(UIA_PROPERTY_ID propertyId, bool value)
    {
        if (_uia is null)
        {
            return null;
        }

        var variant = default(VARIANT);
        variant.Anonymous.Anonymous.vt = VARENUM.VT_BOOL;
        variant.Anonymous.Anonymous.Anonymous.boolVal = new VARIANT_BOOL(value ? (short)-1 : (short)0);
        return _uia->CreatePropertyCondition(propertyId, variant);
    }

    private IUIAutomationCondition* CreateIntPropertyCondition(UIA_PROPERTY_ID propertyId, int value)
    {
        if (_uia is null)
        {
            return null;
        }

        var variant = default(VARIANT);
        variant.Anonymous.Anonymous.vt = VARENUM.VT_I4;
        variant.Anonymous.Anonymous.Anonymous.lVal = value;
        return _uia->CreatePropertyCondition(propertyId, variant);
    }

    private bool IsCommandPaletteWindow(HWND hwnd)
    {
        uint pid = 0;
        _ = PInvoke.GetWindowThreadProcessId(hwnd, &pid);
        if (pid == 0)
        {
            return false;
        }

        if (pid == _lastCheckedPid)
        {
            return _lastPidIsCmdPal;
        }

        var isCmdPal = false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            var name = proc.ProcessName;
            isCmdPal = name.Contains("CmdPal", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CommandPalette", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            isCmdPal = false;
        }

        _lastCheckedPid = pid;
        _lastPidIsCmdPal = isCmdPal;
        return isCmdPal;
    }

    private void InvalidateCachedTarget()
    {
        if (_cachedScrollPattern is not null)
        {
            _cachedScrollPattern->Release();
            _cachedScrollPattern = null;
        }

        if (_cachedScrollElement is not null)
        {
            _cachedScrollElement->Release();
            _cachedScrollElement = null;
        }

        if (_cachedDetailsElement is not null)
        {
            _cachedDetailsElement->Release();
            _cachedDetailsElement = null;
        }

        _cachedHwnd = default;
        _cachedSessionId = null;
    }

    private static string? ReadAndFreeBstr(BSTR bstr)
    {
        if (bstr.Value is null)
        {
            return null;
        }

        try
        {
            return bstr.ToString();
        }
        finally
        {
            Marshal.FreeBSTR((IntPtr)bstr.Value);
        }
    }
}
