using System;
using System.IO;
using System.Net;
using System.Net.Http;
using ExtensionQuickAsk.Commands;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Services;
using ExtensionQuickAsk.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk;

internal sealed partial class AppServices : IDisposable
{
    public AppServices()
    {
        var basePath = Utilities.BaseSettingsPath("ExtensionQuickAsk");
        SettingsManager = new GlobalSettingsManager();

        var appVersion = typeof(AppServices).Assembly.GetName().Version ?? new Version(0, 4, 1, 0);
        ModelCatalog = new ModelCatalogService(
            cacheDirectory: Path.Combine(basePath, "ModelCatalog"),
            httpClientFactory: CreateCatalogHttpClient,
            currentAppVersion: appVersion);
        ModelCatalogService.SetDefault(ModelCatalog);

        var dbPath = Path.Combine(basePath, "quickask.db");
        Repository = new SqliteChatRepository(dbPath);
        Repository.Initialize();
        Repository.RecoverInterruptedStreamingSessions();

        // Warm up fallback metadata cache and sync enabled custom providers into GlobalSettingsManager
        FallbackMetadataCache = new QuickAskHotpathCache(
            Repository,
            ModelCatalog,
            onProvidersRefreshed: SettingsManager.SyncAvailableProviders);
        FallbackMetadataCache.WarmUpSync();

        // Trigger non-blocking stale-while-revalidate refresh after local initialization
        ModelCatalog.EnsureFreshInBackground();

        SecretProtector = new DpapiSecretProtector();
        ProviderFactory = new AiProviderFactory();
        WebSearchService = new WebSearchService();
        ExportService = new SessionExportService();
        _webView2MermaidRenderer = new WebView2MermaidRenderer(Path.Combine(basePath, "WebView2Cache"));
        MermaidRenderer = new MermaidDiagramRenderer(
            Path.Combine(basePath, "MermaidCache"),
            httpClientFactory: null,
            localRenderer: _webView2MermaidRenderer.RenderPngAsync,
            isDarkThemeDetector: WebView2MermaidRenderer.IsSystemDarkTheme);

        TokenChartRenderer = new TokenUsageChartRenderer(
            Path.Combine(basePath, "ChartCache"),
            isDarkThemeDetector: WebView2MermaidRenderer.IsSystemDarkTheme);

        DataUriImageCache = new DataUriImageCache(Path.Combine(basePath, "ImageCache"));
        RemoteImageCache = new RemoteImageCacheService(
            Path.Combine(basePath, "ImageCache"),
            isDarkThemeDetector: WebView2MermaidRenderer.IsSystemDarkTheme,
            proxyUrlProvider: () => SettingsManager.GetSnapshot().HttpProxy);
        AttachmentStorage = new AttachmentStorageService(Path.Combine(basePath, "Attachments"));

        TaskManager = new ChatTaskManager(
            Repository,
            SecretProtector,
            ProviderFactory,
            () => SettingsManager.GetSnapshot(),
            DesktopNotificationService.IsCommandPaletteForeground,
            AttachmentStorage,
            WebSearchService,
            overrideWebFetchClient: null,
            modelCatalog: ModelCatalog);

        SettingsManager.Changed += OnHotpathMetadataMutated;
        TaskManager.MemoriesChanged += OnHotpathMetadataMutated;
        TaskManager.TodosChanged += OnHotpathMetadataMutated;

        TaskManager.BackgroundNotificationRequested += info =>
            DesktopNotificationService.NotifyBackgroundCompletion(info, SettingsManager.GetSnapshot());
        AutoScrollService = new CommandPaletteAutoScrollService(
            () => SettingsManager.GetSnapshot(),
            () => TaskManager.CurrentlyViewingSessionId);
        PageRegistry = new SessionPageRegistry(this);
        _todoReminderService = new TodoReminderService(
            Repository,
            () => SettingsManager.GetSnapshot(),
            () => TaskManager.NotifyTodosChanged());
    }

    private readonly WebView2MermaidRenderer _webView2MermaidRenderer;
    private readonly TodoReminderService _todoReminderService;

    public ModelCatalogService ModelCatalog { get; }

    public SqliteChatRepository Repository { get; }

    public DpapiSecretProtector SecretProtector { get; }

    public GlobalSettingsManager SettingsManager { get; }

    public QuickAskHotpathCache FallbackMetadataCache { get; }

    public AiProviderFactory ProviderFactory { get; }

    public WebSearchService WebSearchService { get; }

    public ChatTaskManager TaskManager { get; }

    public SessionExportService ExportService { get; }

    public AttachmentStorageService AttachmentStorage { get; }

    public MermaidDiagramRenderer MermaidRenderer { get; }

    public TokenUsageChartRenderer TokenChartRenderer { get; }

    public DataUriImageCache DataUriImageCache { get; }

    public RemoteImageCacheService RemoteImageCache { get; }

    public SessionPageRegistry PageRegistry { get; }

    public CommandPaletteAutoScrollService AutoScrollService { get; }

    public void InvalidateQuickAskMetadataCache() => FallbackMetadataCache.Invalidate();

    public RemoteImagePathMetadata? TryLookupRemoteImageMetadata(string localPath) =>
        RemoteImageCache.TryGetPathMetadata(localPath, out var meta) ? meta : null;

    public void Dispose()
    {
        SettingsManager.Changed -= OnHotpathMetadataMutated;
        TaskManager.MemoriesChanged -= OnHotpathMetadataMutated;
        TaskManager.TodosChanged -= OnHotpathMetadataMutated;
        FallbackMetadataCache.Dispose();
        _todoReminderService.Dispose();
        PageRegistry.Dispose();
        AutoScrollService.Dispose();
        TaskManager.Dispose();
        RemoteImageCache.Dispose();
        _webView2MermaidRenderer.Dispose();
        Repository.Dispose();
        ModelCatalog.Dispose();
    }

    private void OnHotpathMetadataMutated() => FallbackMetadataCache.Invalidate();

    private HttpClient CreateCatalogHttpClient()
    {
        var proxyUrl = SettingsManager.GetSnapshot().HttpProxy?.Trim();
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        if (!string.IsNullOrWhiteSpace(proxyUrl) && Uri.TryCreate(proxyUrl, UriKind.Absolute, out var proxyUri))
        {
            handler.Proxy = new LoopbackBypassWebProxy(proxyUri);
            handler.UseProxy = true;
        }

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
    }

    private sealed class LoopbackBypassWebProxy(Uri proxyUri) : IWebProxy
    {
        private readonly WebProxy _inner = new(proxyUri, BypassOnLocal: true);

        public ICredentials? Credentials
        {
            get => _inner.Credentials;
            set => _inner.Credentials = value;
        }

        public Uri? GetProxy(Uri destination) =>
            IsBypassed(destination) ? destination : _inner.GetProxy(destination);

        public bool IsBypassed(Uri host)
        {
            if (host is null || host.IsLoopback)
            {
                return true;
            }

            var hostName = host.IdnHost;
            if (string.Equals(hostName, "localhost", StringComparison.OrdinalIgnoreCase) ||
                hostName.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (IPAddress.TryParse(hostName, out var ip) &&
                (IPAddress.IsLoopback(ip) ||
                 ip.Equals(IPAddress.Any) ||
                 ip.Equals(IPAddress.IPv6Any) ||
                 (ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4()))))
            {
                return true;
            }

            return _inner.IsBypassed(host);
        }
    }
}
