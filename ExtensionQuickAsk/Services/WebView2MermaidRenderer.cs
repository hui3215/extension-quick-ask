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
    private const uint WmQuit = 0x0012;

    private readonly string _assetsDirectory;
    private readonly string _userDataDirectory;
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly ConcurrentQueue<Action> _staWorkQueue = new();
    private readonly Lock _initLock = new();

    private Thread? _staThread;
    private uint _staThreadId;
    private IntPtr _hwnd;
    private CoreWebView2Controller? _controller;
    private CoreWebView2? _webView;
    private TaskCompletionSource<bool>? _readyTcs;
    private WndProcDelegate? _wndProcRef;
    private bool _disposed;

    public WebView2MermaidRenderer(string userDataDirectory)
    {
        _userDataDirectory = userDataDirectory;
        _assetsDirectory = Path.Combine(AppContext.BaseDirectory, "Assets", "Mermaid");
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
        if (_disposed ||
            string.IsNullOrWhiteSpace(mermaidCode) ||
            !File.Exists(Path.Combine(_assetsDirectory, "mermaid.min.js")) ||
            !File.Exists(Path.Combine(_assetsDirectory, "render.html")))
        {
            return null;
        }

        await _renderGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ready = await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            if (!ready)
            {
                return null;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var reg = cts.Token.Register(() => tcs.TrySetResult(null));

            PostToSta(() => _ = ExecuteRenderOnStaAsync(mermaidCode, isDarkTheme, tcs));
            return await tcs.Task.ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
        finally
        {
            _renderGate.Release();
        }
    }

    public void Dispose()
    {
        lock (_initLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_staThreadId != 0)
            {
                PostToSta(() =>
                {
                    try
                    {
                        _controller?.Close();
                    }
                    catch
                    {
                    }

                    if (_hwnd != IntPtr.Zero)
                    {
                        _ = DestroyWindow(_hwnd);
                        _hwnd = IntPtr.Zero;
                    }

                    PostQuitMessage(0);
                });
            }
        }

        _renderGate.Dispose();
    }

    private Task<bool> EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        Task<bool> readyTask;
        lock (_initLock)
        {
            if (_disposed)
            {
                return Task.FromResult(false);
            }

            if (_readyTcs is not null)
            {
                readyTask = _readyTcs.Task;
            }
            else
            {
                _readyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                readyTask = _readyTcs.Task;
                _staThread = new Thread(StaMessageLoop)
                {
                    Name = "QuickAsk.WebView2Mermaid",
                    IsBackground = true,
                };
                _staThread.SetApartmentState(ApartmentState.STA);
                _staThread.Start();
            }
        }

        return readyTask.WaitAsync(TimeSpan.FromSeconds(12), cancellationToken);
    }

    private void StaMessageLoop()
    {
        _staThreadId = GetCurrentThreadId();
        SynchronizationContext.SetSynchronizationContext(new StaSynchronizationContext(this));
        try
        {
            _hwnd = CreateHiddenHostWindow();
            if (_hwnd == IntPtr.Zero)
            {
                _readyTcs?.TrySetResult(false);
                return;
            }

            _ = InitializeWebViewOnStaAsync();

            while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WmAppRunWork)
                {
                    while (_staWorkQueue.TryDequeue(out var work))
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
            _readyTcs?.TrySetResult(false);
        }
    }

    private async Task InitializeWebViewOnStaAsync()
    {
        try
        {
            Directory.CreateDirectory(_userDataDirectory);
            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: _userDataDirectory);

            _controller = await env.CreateCoreWebView2ControllerAsync(_hwnd);
            _controller.Bounds = new Rectangle(0, 0, 1000, 700);
            _controller.IsVisible = true;
            _webView = _controller.CoreWebView2;

            _webView.Settings.AreDevToolsEnabled = false;
            _webView.Settings.IsStatusBarEnabled = false;
            _webView.Settings.AreDefaultContextMenusEnabled = false;
            _webView.SetVirtualHostNameToFolderMapping(
                "quickask.local",
                _assetsDirectory,
                CoreWebView2HostResourceAccessKind.Allow);

            var navDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnNavCompleted(object? s, CoreWebView2NavigationCompletedEventArgs e)
            {
                _webView.NavigationCompleted -= OnNavCompleted;
                navDone.TrySetResult(e.IsSuccess);
            }

            _webView.NavigationCompleted += OnNavCompleted;
            var renderHtmlPath = Path.Combine(_assetsDirectory, "render.html");
            var versionTick = File.Exists(renderHtmlPath)
                ? File.GetLastWriteTimeUtc(renderHtmlPath).Ticks
                : DateTimeOffset.UtcNow.Ticks;
            _webView.Navigate($"https://quickask.local/render.html?v={versionTick}");

            var ok = await navDone.Task;
            _readyTcs?.TrySetResult(ok);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[QuickAsk] WebView2 init failed: {ex.Message}");
            _readyTcs?.TrySetResult(false);
        }
    }

    private async Task ExecuteRenderOnStaAsync(string mermaidCode, bool isDarkTheme, TaskCompletionSource<byte[]?> tcs)
    {
        try
        {
            if (_webView is null || _controller is null || _disposed)
            {
                tcs.TrySetResult(null);
                return;
            }

            var encodedCode = JsonEncodedText.Encode(mermaidCode).ToString();
            var darkLiteral = isDarkTheme ? "true" : "false";
            var script = $"window.renderMermaid(\"{encodedCode}\", {darkLiteral});";
            var rawResult = await _webView.ExecuteScriptAsync(script);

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
                _controller.DefaultBackgroundColor = isDarkTheme
                    ? Color.FromArgb(255, 32, 32, 32)
                    : Color.FromArgb(255, 250, 250, 250);
            }
            catch
            {
            }

            _controller.Bounds = new Rectangle(0, 0, width, height);
            await Task.Delay(60);

            using var ms = new MemoryStream();
            await _webView.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            tcs.TrySetResult(ms.ToArray());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[QuickAsk] WebView2 Mermaid capture failed: {ex.Message}");
            tcs.TrySetResult(null);
        }
    }

    private void PostToSta(Action work)
    {
        if (_staThreadId == 0)
        {
            return;
        }

        _staWorkQueue.Enqueue(work);
        _ = PostThreadMessageW(_staThreadId, WmAppRunWork, IntPtr.Zero, IntPtr.Zero);
    }

    private sealed class StaSynchronizationContext(WebView2MermaidRenderer owner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) =>
            owner.PostToSta(() => d(state));
    }

    private IntPtr CreateHiddenHostWindow()
    {
        const string className = "QuickAskMermaidWebViewHost";
        _wndProcRef = DefWindowProcW;
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcRef),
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
