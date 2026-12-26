using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ExtensionQuickAsk.Services;

/// <summary>
/// Documented Windows UI Automation (<c>IUIAutomation</c>) observer on a dedicated MTA background
/// thread that enables plain Enter-to-send inside the auto-wrapping multiline follow-up TextBox
/// while preserving Shift+Enter manual newlines, multiline paste, and CJK IME composition Enter.
/// Uses an on-demand <c>EVENT_SYSTEM_FOREGROUND</c> hook while unfocused and auto-deactivates
/// cleanly after the unfocused or SearchBox-navigation threshold so it sleeps at 0% CPU.
/// </summary>
internal sealed unsafe partial class CommandPaletteEnterToSendService : IDisposable
{
    private const int DefaultPostSubmitQuietMs = 650;
    private const long MismatchGraceMs = 1_500;
    private const long AccessDeniedBackoffMs = 10_000;
    private const int HrAccessDenied = unchecked((int)0x80070005);

    // CLSID_CUIAutomation {FF48DBA4-60EF-4201-AA87-54103EEF594E}
    private static readonly Guid ClsidCuiAutomation = new(0xFF48DBA4, 0x60EF, 0x4201, 0xAA, 0x87, 0x54, 0x10, 0x3E, 0xEF, 0x59, 0x4E);

    private readonly Func<string?> _currentlyViewingSessionAccessor;
    private readonly Action<string>? _onSessionDeactivated;
    private readonly Lock _registrationLock = new();
    private readonly AutoResetEvent _wakeSignal = new(false);
    private readonly InlineEnterSubmitDetector _detector = new();
    private readonly EnterToSendIdlePolicy _idlePolicy = new();

    private Thread? _workerThread;
    private string? _activeSessionId;
    private Func<string, bool, bool>? _activeSubmitHandler;
    private long _postSubmitQuietUntilTickMs;
    private bool _resetIdlePolicyRequested;
    private bool _disposed;

    // Worker-thread-only state
    private IUIAutomation* _uia;
    private IUIAutomationTreeWalker* _controlWalker;
    private IUIAutomationElement* _cachedFocusedElem;
    private int _cachedFocusedKey;
    private bool _cachedFocusedIsComposer;
    private bool _cachedFocusedIsSearchBox;
    private HWINEVENTHOOK _foregroundHook;
    private long _mismatchSinceTickMs;
    private uint _lastCheckedPid;
    private bool _lastPidIsCmdPal;
    private HWND _deniedHwnd;
    private long _deniedUntilTickMs;

    public CommandPaletteEnterToSendService(
        Func<string?> currentlyViewingSessionAccessor,
        Action<string>? onSessionDeactivated = null)
    {
        _currentlyViewingSessionAccessor = currentlyViewingSessionAccessor;
        _onSessionDeactivated = onSessionDeactivated;
    }

    public void RegisterActiveComposer(string sessionId, Func<string, bool, bool> onEnterSubmit)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || onEnterSubmit is null)
        {
            return;
        }

        lock (_registrationLock)
        {
            if (_disposed)
            {
                return;
            }

            _activeSessionId = sessionId;
            _activeSubmitHandler = onEnterSubmit;
            _resetIdlePolicyRequested = true;
            EnsureWorkerStartedLocked();
        }

        try
        {
            _wakeSignal.Set();
        }
        catch
        {
        }
    }

    /// <summary>
    /// Temporarily pauses UIA polling after a prompt submission so Command Palette can finish
    /// its ContentPage visual tree rebuild and initial streaming layout pass with zero concurrent
    /// cross-process UIA queries.
    /// </summary>
    public void NotifyPromptSubmitted(string? sessionId = null, int quietMs = DefaultPostSubmitQuietMs)
    {
        var until = Environment.TickCount64 + Math.Max(100, quietMs);
        lock (_registrationLock)
        {
            if (_disposed)
            {
                return;
            }

            if (sessionId is null || string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal))
            {
                if (until > _postSubmitQuietUntilTickMs)
                {
                    _postSubmitQuietUntilTickMs = until;
                }
            }
        }
    }

    public void ClearActiveComposer(string? sessionId = null)
    {
        lock (_registrationLock)
        {
            if (sessionId is null || string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal))
            {
                _activeSessionId = null;
                _activeSubmitHandler = null;
            }
        }

        try
        {
            _wakeSignal.Set();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        Thread? threadToJoin;
        lock (_registrationLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _activeSessionId = null;
            _activeSubmitHandler = null;
            threadToJoin = _workerThread;
        }

        try
        {
            _wakeSignal.Set();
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

        _wakeSignal.Dispose();
    }

    private void EnsureWorkerStartedLocked()
    {
        if (_workerThread is not null)
        {
            return;
        }

        _workerThread = new Thread(WorkerLoop)
        {
            Name = "QuickAsk.EnterToSendUia",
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
                DiagnosticLogger.LogWarning("EnterToSend", $"UIA init failed: 0x{createHr.Value:X8}");
                return;
            }

            _uia = (IUIAutomation*)rawUia;
            _controlWalker = _uia->ControlViewWalker;

            while (true)
            {
                string? activeSession;
                Func<string, bool, bool>? submitHandler;
                long quietUntil;
                bool resetPolicy;
                lock (_registrationLock)
                {
                    if (_disposed)
                    {
                        break;
                    }

                    activeSession = _activeSessionId;
                    submitHandler = _activeSubmitHandler;
                    quietUntil = _postSubmitQuietUntilTickMs;
                    resetPolicy = _resetIdlePolicyRequested;
                    _resetIdlePolicyRequested = false;
                }

                if (resetPolicy)
                {
                    _idlePolicy.Reset();
                    _mismatchSinceTickMs = 0;
                }

                if (string.IsNullOrWhiteSpace(activeSession) || submitHandler is null)
                {
                    UninstallForegroundHook();
                    ResetFocusTracking();
                    _idlePolicy.Reset();
                    _mismatchSinceTickMs = 0;
                    _wakeSignal.WaitOne(Timeout.Infinite);
                    continue;
                }

                var nowMs = Environment.TickCount64;
                var viewingSession = _currentlyViewingSessionAccessor();
                if (!string.Equals(viewingSession, activeSession, StringComparison.Ordinal))
                {
                    UninstallForegroundHook();
                    ResetFocusTracking();
                    _idlePolicy.Reset();

                    if (_mismatchSinceTickMs == 0)
                    {
                        _mismatchSinceTickMs = nowMs;
                    }
                    else if (nowMs - _mismatchSinceTickMs >= MismatchGraceMs)
                    {
                        // Viewing state moved away without clearing composer; clear locally and return to 0% CPU sleep.
                        ClearActiveComposer(activeSession);
                        _mismatchSinceTickMs = 0;
                        continue;
                    }

                    _wakeSignal.WaitOne(EnterToSendIdlePolicy.DefaultBackgroundFallbackPollIntervalMs);
                    continue;
                }

                _mismatchSinceTickMs = 0;

                if (nowMs < quietUntil)
                {
                    UninstallForegroundHook();
                    ResetFocusTracking();
                    var remainingQuiet = (int)Math.Min(quietUntil - nowMs, EnterToSendIdlePolicy.DefaultBackgroundFallbackPollIntervalMs);
                    _wakeSignal.WaitOne(Math.Max(25, remainingQuiet));
                    continue;
                }

                var fgHwnd = PInvoke.GetForegroundWindow();
                if (fgHwnd.IsNull || !PInvoke.IsWindowVisible(fgHwnd) || !IsCommandPaletteWindow(fgHwnd, out var cmdPalPid))
                {
                    ResetFocusTracking();
                    var unfocusedDecision = _idlePolicy.Evaluate(EnterToSendObservationKind.CmdPalUnfocused, nowMs);
                    if (unfocusedDecision.Action == EnterToSendIdleAction.DeactivateComposer)
                    {
                        DeactivateComposerAndSyncViewing(activeSession);
                        continue;
                    }

                    EnsureForegroundHookInstalled();
                    if (!_foregroundHook.IsNull)
                    {
                        // Event-driven 0% CPU sleep until either CmdPal regains foreground or threshold expires.
                        WaitForWakeOrForegroundEvent(unfocusedDecision.WaitTimeoutMs);
                    }
                    else
                    {
                        _wakeSignal.WaitOne(Math.Min(unfocusedDecision.WaitTimeoutMs, EnterToSendIdlePolicy.DefaultBackgroundFallbackPollIntervalMs));
                    }

                    continue;
                }

                // CmdPal is foreground and visible; unhook foreground watcher while actively observing.
                UninstallForegroundHook();

                if (fgHwnd == _deniedHwnd && nowMs < _deniedUntilTickMs)
                {
                    ResetFocusTracking();
                    _wakeSignal.WaitOne(EnterToSendIdlePolicy.DefaultBackgroundFallbackPollIntervalMs);
                    continue;
                }

                var observation = PollFocusedElement(fgHwnd, cmdPalPid, activeSession, submitHandler, nowMs);
                var fgDecision = _idlePolicy.Evaluate(observation, nowMs);
                if (fgDecision.Action == EnterToSendIdleAction.DeactivateComposer)
                {
                    DeactivateComposerAndSyncViewing(activeSession);
                    continue;
                }

                _wakeSignal.WaitOne(fgDecision.WaitTimeoutMs);
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogWarning("EnterToSend", $"Worker stopped: {ex.Message}");
        }
        finally
        {
            UninstallForegroundHook();
            ResetFocusTracking();
            if (_controlWalker is not null)
            {
                _controlWalker->Release();
                _controlWalker = null;
            }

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

    private void DeactivateComposerAndSyncViewing(string sessionId)
    {
        UninstallForegroundHook();
        ResetFocusTracking();
        _idlePolicy.Reset();
        _mismatchSinceTickMs = 0;

        bool cleared;
        lock (_registrationLock)
        {
            if (string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal))
            {
                _activeSessionId = null;
                _activeSubmitHandler = null;
                cleared = true;
            }
            else
            {
                cleared = false;
            }
        }

        if (cleared)
        {
            try
            {
                _onSessionDeactivated?.Invoke(sessionId);
            }
            catch
            {
            }
        }
    }

    private void EnsureForegroundHookInstalled()
    {
        if (!_foregroundHook.IsNull)
        {
            return;
        }

        _foregroundHook = PInvoke.SetWinEventHook(
            PInvoke.EVENT_SYSTEM_FOREGROUND,
            PInvoke.EVENT_SYSTEM_FOREGROUND,
            HMODULE.Null,
            &OnForegroundWinEvent,
            0,
            0,
            PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
    }

    private void UninstallForegroundHook()
    {
        if (!_foregroundHook.IsNull)
        {
            _ = PInvoke.UnhookWinEvent(_foregroundHook);
            _foregroundHook = default;
        }
    }

    private void WaitForWakeOrForegroundEvent(int timeoutMs)
    {
        var safeHandle = _wakeSignal.SafeWaitHandle;
        var addedRef = false;
        try
        {
            safeHandle.DangerousAddRef(ref addedRef);
            var handle = new HANDLE(safeHandle.DangerousGetHandle());
            var waitResult = PInvoke.MsgWaitForMultipleObjectsEx(
                1,
                &handle,
                (uint)Math.Max(1, timeoutMs),
                QUEUE_STATUS_FLAGS.QS_ALLINPUT,
                MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_INPUTAVAILABLE);

            // AutoResetEvent is automatically reset when signaled (WAIT_OBJECT_0 == 0).
            if ((uint)waitResult == 1u)
            {
                // Drain queued WinEvent messages so the OS delivers OnForegroundWinEvent cleanly.
                MSG msg;
                while (PInvoke.PeekMessage(&msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
                {
                    _ = PInvoke.TranslateMessage(&msg);
                    _ = PInvoke.DispatchMessage(&msg);
                }
            }
        }
        catch
        {
            _wakeSignal.WaitOne(Math.Min(timeoutMs, EnterToSendIdlePolicy.DefaultBackgroundFallbackPollIntervalMs));
        }
        finally
        {
            if (addedRef)
            {
                safeHandle.DangerousRelease();
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnForegroundWinEvent(
        HWINEVENTHOOK hWinEventHook,
        uint @event,
        HWND hwnd,
        int idObject,
        int idChild,
        uint idEventThread,
        uint dwmsEventTime)
    {
        // Delivery itself wakes MsgWaitForMultipleObjectsEx; WorkerLoop immediately re-checks foreground HWND.
    }

    private EnterToSendObservationKind PollFocusedElement(
        HWND fgHwnd,
        uint cmdPalPid,
        string activeSessionId,
        Func<string, bool, bool> submitHandler,
        long nowMs)
    {
        if (_uia is null)
        {
            return EnterToSendObservationKind.CmdPalOtherControlFocused;
        }

        // Sample key states before reading UIA text so quick Enter taps are always latched.
        var enterState = PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_RETURN);
        var enterActiveOrPressed = (enterState & 0x8001) != 0;
        var shiftDown = (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_SHIFT) & 0x8000) != 0;
        var ctrlDown = (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_CONTROL) & 0x8000) != 0;
        var altDown = (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_MENU) & 0x8000) != 0;

        IUIAutomationElement* focused = null;
        try
        {
            focused = _uia->GetFocusedElement();
            if (focused is null)
            {
                ResetFocusTracking();
                return EnterToSendObservationKind.CmdPalOtherControlFocused;
            }

            var sameAsCached = _cachedFocusedElem is not null &&
                               _uia->CompareElements(_cachedFocusedElem, focused) != 0;
            if (!sameAsCached)
            {
                ReleaseCachedFocusedElement();
                _cachedFocusedElem = focused;
                focused = null; // ownership transferred
                _cachedFocusedKey++;
                _cachedFocusedIsComposer = ClassifyFocusedElement(_cachedFocusedElem, cmdPalPid, out _cachedFocusedIsSearchBox);

                if (!_cachedFocusedIsComposer)
                {
                    _detector.Reset();
                    return _cachedFocusedIsSearchBox
                        ? EnterToSendObservationKind.CmdPalSearchBoxFocused
                        : EnterToSendObservationKind.CmdPalOtherControlFocused;
                }

                // Clear any stale Enter latch from before focusing the input box
                _ = PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_RETURN);
                enterActiveOrPressed = false;
            }

            if (!_cachedFocusedIsComposer || _cachedFocusedElem is null)
            {
                return _cachedFocusedIsSearchBox
                    ? EnterToSendObservationKind.CmdPalSearchBoxFocused
                    : EnterToSendObservationKind.CmdPalOtherControlFocused;
            }

            var text = TryReadElementText(_cachedFocusedElem);
            if (text is null)
            {
                return EnterToSendObservationKind.ComposerFocused;
            }

            var decision = _detector.Evaluate(
                _cachedFocusedKey,
                text,
                enterActiveOrPressed,
                shiftDown,
                ctrlDown,
                altDown,
                nowMs);

            if (decision.Action == InlineEnterActionKind.ClearEmptyNewline)
            {
                _ = TryClearElementValue(_cachedFocusedElem);
            }
            else if (decision.Action == InlineEnterActionKind.Submit && !string.IsNullOrWhiteSpace(decision.PromptToSend))
            {
                var clearedViaUia = TryClearElementValue(_cachedFocusedElem);
                // Release UIA element and enter post-submit quiet window BEFORE starting the turn
                // so no concurrent UIA polling collides with CmdPal's ContentPage layout pass.
                ResetFocusTracking();
                NotifyPromptSubmitted(activeSessionId);
                _ = submitHandler(decision.PromptToSend, clearedViaUia);
            }

            return EnterToSendObservationKind.ComposerFocused;
        }
        catch (COMException ex)
        {
            if (ex.HResult == HrAccessDenied)
            {
                _deniedHwnd = fgHwnd;
                _deniedUntilTickMs = nowMs + AccessDeniedBackoffMs;
            }

            ResetFocusTracking();
            return EnterToSendObservationKind.CmdPalOtherControlFocused;
        }
        catch
        {
            ResetFocusTracking();
            return EnterToSendObservationKind.CmdPalOtherControlFocused;
        }
        finally
        {
            if (focused is not null)
            {
                focused->Release();
            }
        }
    }

    private bool ClassifyFocusedElement(IUIAutomationElement* element, uint cmdPalPid, out bool isSearchBox)
    {
        isSearchBox = false;
        if (element is null || _uia is null)
        {
            return false;
        }

        if ((uint)element->CurrentProcessId != cmdPalPid)
        {
            return false;
        }

        if (element->CurrentControlType != UIA_CONTROLTYPE_ID.UIA_EditControlTypeId)
        {
            return false;
        }

        var autoId = ReadAndFreeBstr(element->CurrentAutomationId);
        if (string.Equals(autoId, "SearchBox", StringComparison.OrdinalIgnoreCase))
        {
            isSearchBox = true;
            return false;
        }

        var name = ReadAndFreeBstr(element->CurrentName);
        if (string.Equals(name, UiStrings.FollowUpFormLabel, StringComparison.Ordinal))
        {
            return false;
        }

        var placeholder = UiStrings.InlineFollowUpPlaceholder;
        var helpText = ReadAndFreeBstr(element->CurrentHelpText);
        if (string.Equals(name, placeholder, StringComparison.Ordinal) ||
            string.Equals(helpText, placeholder, StringComparison.Ordinal))
        {
            return true;
        }

        // Fallback when WinUI replaces Name with typed text: verify our sibling circular Send button
        // lives in the same inline Adaptive Card container (within 5 ancestor levels, never crossing RootFrame).
        return HasInlineComposerSendSibling(element);
    }

    private bool HasInlineComposerSendSibling(IUIAutomationElement* editElement)
    {
        if (_uia is null || _controlWalker is null)
        {
            return false;
        }

        var expectedTitle = CoreStrings.ComposerSendTitle;
        var expectedTooltip = CoreStrings.ComposerSendTooltip;
        IUIAutomationElement* current = editElement;
        current->AddRef();

        try
        {
            for (var hop = 0; hop < 5; hop++)
            {
                IUIAutomationElement* parent = _controlWalker->GetParentElement(current);
                current->Release();
                current = parent;

                if (current is null)
                {
                    return false;
                }

                var parentControlType = current->CurrentControlType;
                if (parentControlType == UIA_CONTROLTYPE_ID.UIA_WindowControlTypeId)
                {
                    return false;
                }

                var parentAutoId = ReadAndFreeBstr(current->CurrentAutomationId);
                if (string.Equals(parentAutoId, "RootFrame", StringComparison.Ordinal))
                {
                    return false;
                }

                if (ContainsMatchingSendButton(current, expectedTitle, expectedTooltip))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            if (current is not null)
            {
                current->Release();
            }
        }
    }

    private bool ContainsMatchingSendButton(IUIAutomationElement* container, string expectedTitle, string expectedTooltip)
    {
        if (_uia is null)
        {
            return false;
        }

        IUIAutomationCondition* btnCond = null;
        IUIAutomationElementArray* buttons = null;
        try
        {
            btnCond = CreateIntPropertyCondition(
                UIA_PROPERTY_ID.UIA_ControlTypePropertyId,
                (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId);
            if (btnCond is null)
            {
                return false;
            }

            buttons = container->FindAll(TreeScope.TreeScope_Descendants, btnCond);
            if (buttons is null)
            {
                return false;
            }

            var count = buttons->Length;
            for (var i = 0; i < count; i++)
            {
                IUIAutomationElement* btn = buttons->GetElement(i);
                if (btn is null)
                {
                    continue;
                }

                try
                {
                    var btnName = ReadAndFreeBstr(btn->CurrentName);
                    var btnHelp = ReadAndFreeBstr(btn->CurrentHelpText);
                    if (string.Equals(btnHelp, expectedTooltip, StringComparison.Ordinal) ||
                        string.Equals(btnName, expectedTitle, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                finally
                {
                    btn->Release();
                }
            }

            return false;
        }
        finally
        {
            if (buttons is not null)
            {
                buttons->Release();
            }

            if (btnCond is not null)
            {
                btnCond->Release();
            }
        }
    }

    private static string? TryReadElementText(IUIAutomationElement* element)
    {
        IUIAutomationValuePattern* valuePattern = null;
        try
        {
            var rawVal = element->GetCurrentPatternAs(
                UIA_PATTERN_ID.UIA_ValuePatternId,
                IUIAutomationValuePattern.IID_Guid);
            if (rawVal is not null)
            {
                valuePattern = (IUIAutomationValuePattern*)rawVal;
                return ReadAndFreeBstr(valuePattern->CurrentValue) ?? string.Empty;
            }
        }
        catch
        {
        }
        finally
        {
            if (valuePattern is not null)
            {
                valuePattern->Release();
            }
        }

        IUIAutomationTextPattern* textPattern = null;
        IUIAutomationTextRange* docRange = null;
        try
        {
            var rawTxt = element->GetCurrentPatternAs(
                UIA_PATTERN_ID.UIA_TextPatternId,
                IUIAutomationTextPattern.IID_Guid);
            if (rawTxt is not null)
            {
                textPattern = (IUIAutomationTextPattern*)rawTxt;
                docRange = textPattern->DocumentRange;
                if (docRange is not null)
                {
                    return ReadAndFreeBstr(docRange->GetText(-1)) ?? string.Empty;
                }
            }
        }
        catch
        {
        }
        finally
        {
            if (docRange is not null)
            {
                docRange->Release();
            }

            if (textPattern is not null)
            {
                textPattern->Release();
            }
        }

        return null;
    }

    private static bool TryClearElementValue(IUIAutomationElement* element)
    {
        IUIAutomationValuePattern* valuePattern = null;
        try
        {
            var rawVal = element->GetCurrentPatternAs(
                UIA_PATTERN_ID.UIA_ValuePatternId,
                IUIAutomationValuePattern.IID_Guid);
            if (rawVal is null)
            {
                return false;
            }

            valuePattern = (IUIAutomationValuePattern*)rawVal;
            if ((bool)valuePattern->CurrentIsReadOnly)
            {
                return false;
            }

            var emptyBstr = Marshal.StringToBSTR(string.Empty);
            try
            {
                valuePattern->SetValue(new BSTR(emptyBstr));
                return true;
            }
            finally
            {
                Marshal.FreeBSTR(emptyBstr);
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            if (valuePattern is not null)
            {
                valuePattern->Release();
            }
        }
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

    private bool IsCommandPaletteWindow(HWND hwnd, out uint pid)
    {
        uint localPid = 0;
        _ = PInvoke.GetWindowThreadProcessId(hwnd, &localPid);
        pid = localPid;
        if (localPid == 0)
        {
            return false;
        }

        if (localPid == _lastCheckedPid)
        {
            return _lastPidIsCmdPal;
        }

        var isCmdPal = false;
        try
        {
            using var proc = Process.GetProcessById((int)localPid);
            var name = proc.ProcessName;
            isCmdPal = name.Contains("CmdPal", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CommandPalette", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            isCmdPal = false;
        }

        _lastCheckedPid = localPid;
        _lastPidIsCmdPal = isCmdPal;
        return isCmdPal;
    }

    private void ResetFocusTracking()
    {
        ReleaseCachedFocusedElement();
        _cachedFocusedIsComposer = false;
        _cachedFocusedIsSearchBox = false;
        _detector.Reset();
    }

    private void ReleaseCachedFocusedElement()
    {
        if (_cachedFocusedElem is not null)
        {
            _cachedFocusedElem->Release();
            _cachedFocusedElem = null;
        }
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
