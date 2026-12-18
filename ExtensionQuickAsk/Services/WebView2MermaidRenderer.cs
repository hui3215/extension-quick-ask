using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace ExtensionQuickAsk.Services;

internal sealed partial class WebView2MermaidRenderer : IDisposable
{
    private const uint WmAppRunWork = 0x8001;
    private const int InitTimeoutSeconds = 12;
    private const int RenderTimeoutSeconds = 15;
    private const int InitialRetryBackoffMs = 5_000;
    private const int MaxRetryBackoffMs = 60_000;

    private static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(5);
    private static readonly WndProcDelegate SharedWndProc = DefWindowProcW;
    private static readonly IntPtr SharedWndProcPtr = Marshal.GetFunctionPointerForDelegate(SharedWndProc);

    private readonly string _assetsDirectory;
    private readonly string _userDataDirectory;
    private readonly TimeSpan _idleTimeout;
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly Lock _initLock = new();
    private readonly Timer _idleTimer;

    private StaHostSession? _currentSession;
    private long _lastActivityTickMs;
    private long _nextRetryAllowedTickMs;
    private int _consecutiveInitFailures;
    private bool _disposed;

    public WebView2MermaidRenderer(string userDataDirectory, TimeSpan? idleTimeout = null)
    {
        _userDataDirectory = userDataDirectory;
        _assetsDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Mermaid");
        _idleTimeout = idleTimeout is { TotalSeconds: >= 5 } custom ? custom : DefaultIdleTimeout;
        _idleTimer = new Timer(OnIdleTimerElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int intVal)
            {
                return intVal == 0;
            }
        }
        catch
        {
        }

        return true;
    }

    public async Task<byte[]?> RenderPngAsync(string mermaidCode, bool isDarkTheme, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposed) ||
            string.IsNullOrWhiteSpace(mermaidCode) ||
            !File.Exists(Path.Combine(_assetsDirectory, "mermaid.min.js")) ||
            !File.Exists(Path.Combine(_assetsDirectory, "render.html")))
        {
            return null;
        }

        var acquired = false;
        try
        {
            await _renderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;

            if (Volatile.Read(ref _disposed))
            {
                return null;
            }

            var session = await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return null;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(RenderTimeoutSeconds));

            var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reg = cts.Token.Register(() => tcs.TrySetResult(null));

            if (!PostToSta(session, () => _ = ExecuteRenderOnStaAsync(session, mermaidCode, isDarkTheme, tcs)))
            {
                return null;
            }

            var png = await tcs.Task.ConfigureAwait(false);
            if (png is not null)
            {
                TouchActivityAndArmIdleTimer();
            }
            else if (Volatile.Read(ref session.ShutdownRequested) != 0)
            {
                DetachIfCurrent(session);
            }
            else
            {
                TouchActivityAndArmIdleTimer();
            }

            return png;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _renderGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    public void Dispose()
    {
        StaHostSession? sessionToClose;
        lock (_initLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            sessionToClose = _currentSession;
            _currentSession = null;
        }

        try
        {
            _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _idleTimer.Dispose();
        }
        catch
        {
        }

        if (sessionToClose is not null)
        {
            ShutdownSession(sessionToClose, waitMs: 1500);
        }

        try
        {
            _renderGate.Dispose();
        }
        catch
        {
        }
    }

    private async Task<StaHostSession?> EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        StaHostSession? session;
        lock (_initLock)
        {
            if (_disposed)
            {
                return null;
            }

            if (_currentSession is not null)
            {
                if (_currentSession.ReadyTcs.Task.IsCompleted)
                {
                    if (_currentSession.ReadyTcs.Task.IsCompletedSuccessfully &&
                        _currentSession.ReadyTcs.Task.Result &&
                        Volatile.Read(ref _currentSession.ShutdownRequested) == 0)
                    {
                        return _currentSession;
                    }

                    // Stale/failed session: clear so backoff retry can rebuild
                    var stale = _currentSession;
                    _currentSession = null;
                    _ = Task.Run(() => ShutdownSession(stale, waitMs: 500), CancellationToken.None);
                }
                else
                {
                    session = _currentSession;
                    goto WaitReady;
                }
            }

            var now = Environment.TickCount64;
            if (now < _nextRetryAllowedTickMs)
            {
                return null;
            }

            session = new StaHostSession();
            _currentSession = session;
            var staThread = new Thread(() => StaMessageLoop(session))
            {
                Name = "QuickAsk.WebView2Mermaid",
                IsBackground = true,
            };
            staThread.SetApartmentState(ApartmentState.STA);
            session.Thread = staThread;
            staThread.Start();
        }

    WaitReady:
        bool ready;
        try
        {
            ready = await session.ReadyTcs.Task
                .WaitAsync(TimeSpan.FromSeconds(InitTimeoutSeconds), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Caller cancelled while initializing; clear failed/incomplete session without heavy backoff
            HandleInitializationFailure(session, applyBackoff: false);
            return null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[QuickAsk] WebView2 init wait failed: {ex.Message}");
            HandleInitializationFailure(session, applyBackoff: true);
            return null;
        }

        if (!ready || Volatile.Read(ref session.ShutdownRequested) != 0)
        {
            HandleInitializationFailure(session, applyBackoff: true);
            return null;
        }

        lock (_initLock)
        {
            if (_disposed || !ReferenceEquals(_currentSession, session))
            {
                return null;
            }

            _consecutiveInitFailures = 0;
            _nextRetryAllowedTickMs = 0;
        }

        TouchActivityAndArmIdleTimer();
        return session;
    }

    private void HandleInitializationFailure(StaHostSession failedSession, bool applyBackoff)
    {
        lock (_initLock)
        {
            if (ReferenceEquals(_currentSession, failedSession))
            {
                _currentSession = null;
            }

            if (applyBackoff)
            {
                _consecutiveInitFailures = Math.Min(_consecutiveInitFailures + 1, 6);
                var backoffMs = Math.Min(
                    MaxRetryBackoffMs,
                    InitialRetryBackoffMs * (1 << Math.Max(0, _consecutiveInitFailures - 1)));
                _nextRetryAllowedTickMs = Environment.TickCount64 + backoffMs;
            }
        }

        ShutdownSession(failedSession, waitMs: 1000);
    }

    private void DetachIfCurrent(StaHostSession session)
    {
        lock (_initLock)
        {
            if (ReferenceEquals(_currentSession, session))
            {
                _currentSession = null;
            }
        }
    }

    private void TouchActivityAndArmIdleTimer()
    {
        Volatile.Write(ref _lastActivityTickMs, Environment.TickCount64);
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        try
        {
            _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OnIdleTimerElapsed(object? state)
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        var acquired = false;
        try
        {
            acquired = _renderGate.Wait(0);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!acquired)
        {
            // A render is actively running; its finally block will re-arm the idle timer.
            return;
        }

        try
        {
            if (Volatile.Read(ref _disposed))
            {
                return;
            }

            var elapsedMs = Environment.TickCount64 - Volatile.Read(ref _lastActivityTickMs);
            var idleThresholdMs = (long)_idleTimeout.TotalMilliseconds;
            if (elapsedMs < idleThresholdMs)
            {
                var remainingMs = Math.Max(1000, idleThresholdMs - elapsedMs);
                try
                {
                    _idleTimer.Change(TimeSpan.FromMilliseconds(remainingMs), Timeout.InfiniteTimeSpan);
                }
                catch (ObjectDisposedException)
                {
                }

                return;
            }

            StaHostSession? sessionToReclaim;
            lock (_initLock)
            {
                if (_disposed || _currentSession is null)
                {
                    return;
                }

                sessionToReclaim = _currentSession;
                _currentSession = null;
            }

            Debug.WriteLine("[QuickAsk] Reclaiming idle headless WebView2 Mermaid host to save memory.");
            ShutdownSession(sessionToReclaim, waitMs: 2500);
        }
        finally
        {
            try
            {
                _renderGate.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private static void ShutdownSession(StaHostSession session, int waitMs)
    {
        if (Interlocked.Exchange(ref session.ShutdownRequested, 1) != 0)
        {
            return;
        }

        session.ReadyTcs.TrySetResult(false);

        var tid = Volatile.Read(ref session.ThreadId);
        if (tid != 0)
        {
            session.WorkQueue.Enqueue(() => CleanupSessionResourcesOnSta(session));
            _ = PostThreadMessageW(tid, WmAppRunWork, IntPtr.Zero, IntPtr.Zero);
        }

        if (waitMs > 0 && session.Thread is { IsAlive: true } t && t != Thread.CurrentThread)
        {
            try
            {
                _ = t.Join(waitMs);
            }
            catch
            {
            }
        }
    }

    private static void CleanupSessionResourcesOnSta(StaHostSession session)
    {
        try
        {
            session.WebView = null;
            session.Controller?.Close();
            session.Controller = null;
        }
        catch
        {
        }

        if (session.Hwnd != IntPtr.Zero)
        {
            _ = DestroyWindow(session.Hwnd);
            session.Hwnd = IntPtr.Zero;
        }

        PostQuitMessage(0);
    }

    private void StaMessageLoop(StaHostSession session)
    {
        Volatile.Write(ref session.ThreadId, GetCurrentThreadId());
        SynchronizationContext.SetSynchronizationContext(new StaSynchronizationContext(session));
        try
        {
            if (Volatile.Read(ref session.ShutdownRequested) != 0 || Volatile.Read(ref _disposed))
            {
                session.ReadyTcs.TrySetResult(false);
                return;
            }

            session.Hwnd = CreateHiddenHostWindow();
            if (session.Hwnd == IntPtr.Zero)
            {
                session.ReadyTcs.TrySetResult(false);
                return;
            }

            _ = InitializeWebViewOnStaAsync(session);

            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WmAppRunWork)
                {
                    while (session.WorkQueue.TryDequeue(out var work))
                    {
                        try
                        {
                            work();
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[QuickAsk] WebView2 STA work error: {ex.Message}");
                        }
                    }

                    continue;
                }

                _ = TranslateMessage(ref msg);
                _ = DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[QuickAsk] WebView2 STA thread error: {ex.Message}");
            session.ReadyTcs.TrySetResult(false);
        }
        finally
        {
            try
            {
                session.WebView = null;
                session.Controller?.Close();
                session.Controller = null;
            }
            catch
            {
            }

            if (session.Hwnd != IntPtr.Zero)
            {
                _ = DestroyWindow(session.Hwnd);
                session.Hwnd = IntPtr.Zero;
            }

            Volatile.Write(ref session.ThreadId, 0);
            session.ReadyTcs.TrySetResult(false);
        }
    }

    private async Task InitializeWebViewOnStaAsync(StaHostSession session)
    {
        try
        {
            if (Volatile.Read(ref session.ShutdownRequested) != 0 || Volatile.Read(ref _disposed))
            {
                session.ReadyTcs.TrySetResult(false);
                PostQuitMessage(0);
                return;
            }

            Directory.CreateDirectory(_userDataDirectory);
            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: _userDataDirectory);

            if (Volatile.Read(ref session.ShutdownRequested) != 0 || session.Hwnd == IntPtr.Zero)
            {
                session.ReadyTcs.TrySetResult(false);
                CleanupSessionResourcesOnSta(session);
                return;
            }

            session.Controller = await env.CreateCoreWebView2ControllerAsync(session.Hwnd);
            session.Controller.Bounds = new Rectangle(0, 0, 1000, 700);
            session.Controller.IsVisible = true;
            session.WebView = session.Controller.CoreWebView2;

            session.WebView.Settings.AreDevToolsEnabled = false;
            session.WebView.Settings.IsStatusBarEnabled = false;
            session.WebView.Settings.AreDefaultContextMenusEnabled = false;
            session.WebView.SetVirtualHostNameToFolderMapping(
                "quickask.local",
                _assetsDirectory,
                CoreWebView2HostResourceAccessKind.Allow);

            session.WebView.ProcessFailed += (_, _) =>
            {
                Debug.WriteLine("[QuickAsk] WebView2 Mermaid browser process exited; scheduling recreation on next render.");
                DetachIfCurrent(session);
                _ = Task.Run(() => ShutdownSession(session, waitMs: 500));
            };

            var navDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNavCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (session.WebView is not null)
                {
                    session.WebView.NavigationCompleted -= OnNavCompleted;
                }

                navDone.TrySetResult(e.IsSuccess);
            }

            session.WebView.NavigationCompleted += OnNavCompleted;
            var renderHtmlPath = Path.Combine(_assetsDirectory, "render.html");
            var versionTick = File.Exists(renderHtmlPath)
                ? File.GetLastWriteTimeUtc(renderHtmlPath).Ticks
                : DateTimeOffset.UtcNow.Ticks;
            session.WebView.Navigate($"https://quickask.local/render.html?v={versionTick}");

            var ok = await navDone.Task;
            if (!ok || Volatile.Read(ref session.ShutdownRequested) != 0)
            {
                session.ReadyTcs.TrySetResult(false);
                CleanupSessionResourcesOnSta(session);
                return;
            }

            session.ReadyTcs.TrySetResult(true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[QuickAsk] WebView2 init failed: {ex.Message}");
            session.ReadyTcs.TrySetResult(false);
            CleanupSessionResourcesOnSta(session);
        }
    }

    private async Task ExecuteRenderOnStaAsync(
        StaHostSession session,
        string mermaidCode,
        bool isDarkTheme,
        TaskCompletionSource<byte[]?> tcs)
    {
        try
        {
            if (session.WebView is null ||
                session.Controller is null ||
                Volatile.Read(ref session.ShutdownRequested) != 0 ||
                Volatile.Read(ref _disposed))
            {
                tcs.TrySetResult(null);
                return;
            }

            var encodedCode = JsonEncodedText.Encode(mermaidCode).ToString();
            var darkLiteral = isDarkTheme ? "true" : "false";
            var script = $"window.renderMermaid(\"{encodedCode}\", {darkLiteral});";
            var rawResult = await session.WebView.ExecuteScriptAsync(script);

            var width = 900;
            var height = 560;
            var ok = false;

            if (!string.IsNullOrWhiteSpace(rawResult))
            {
                using var outerDoc = JsonDocument.Parse(rawResult);
                var innerJson = outerDoc.RootElement.ValueKind == JsonValueKind.String
                    ? outerDoc.RootElement.GetString()
                    : rawResult;

                if (!string.IsNullOrWhiteSpace(innerJson))
                {
                    using var doc = JsonDocument.Parse(innerJson);
                    var root = doc.RootElement;
                    ok = root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.True;
                    if (root.TryGetProperty("width", out var wProp) && wProp.TryGetInt32(out var w) && w > 0)
                    {
                        width = Math.Clamp(w, 260, 1600);
                    }

                    if (root.TryGetProperty("height", out var hProp) && hProp.TryGetInt32(out var h) && h > 0)
                    {
                        height = Math.Clamp(h, 140, 1400);
                    }
                }
            }

            if (!ok)
            {
                tcs.TrySetResult(null);
                return;
            }

            try
            {
                session.Controller.DefaultBackgroundColor = isDarkTheme
                    ? Color.FromArgb(255, 32, 32, 32)
                    : Color.FromArgb(255, 250, 250, 250);
            }
            catch
            {
            }

            session.Controller.Bounds = new Rectangle(0, 0, width, height);
            await Task.Delay(60);

            using var ms = new MemoryStream();
            await session.WebView.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            tcs.TrySetResult(ms.ToArray());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[QuickAsk] WebView2 Mermaid capture failed: {ex.Message}");
            tcs.TrySetResult(null);
        }
    }

    private static bool PostToSta(StaHostSession session, Action work)
    {
        var tid = Volatile.Read(ref session.ThreadId);
        if (tid == 0 || Volatile.Read(ref session.ShutdownRequested) != 0)
        {
            return false;
        }

        session.WorkQueue.Enqueue(work);
        return PostThreadMessageW(tid, WmAppRunWork, IntPtr.Zero, IntPtr.Zero);
    }

    private sealed class StaHostSession
    {
        public ConcurrentQueue<Action> WorkQueue { get; } = new();

        public TaskCompletionSource<bool> ReadyTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Thread? Thread { get; set; }

        public uint ThreadId;

        public IntPtr Hwnd { get; set; }

        public CoreWebView2Controller? Controller { get; set; }

        public CoreWebView2? WebView { get; set; }

        public int ShutdownRequested;
    }

    private sealed class StaSynchronizationContext(StaHostSession session) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) =>
            _ = PostToSta(session, () => d(state));
    }

    private static IntPtr CreateHiddenHostWindow()
    {
        const string className = "QuickAskMermaidWebViewHost";
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = SharedWndProcPtr,
            hInstance = GetModuleHandleW(null),
            lpszClassName = className,
        };

        _ = RegisterClassExW(ref wc);

        // Off-screen hidden top-level host window (not WS_VISIBLE) so WebView2 can render & capture PNGs
        const uint wsPopup = 0x80000000;
        const uint wsExToolWindow = 0x00000080;
        return CreateWindowExW(
            wsExToolWindow,
            className,
            "QuickAskMermaidHost",
            wsPopup,
            -32000,
            -32000,
            1000,
            700,
            IntPtr.Zero,
            IntPtr.Zero,
            wc.hInstance,
            IntPtr.Zero);
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetMessageW(out NativeMsg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool TranslateMessage(ref NativeMsg lpMsg);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr DispatchMessageW(ref NativeMsg lpMsg);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCurrentThreadId();
}
