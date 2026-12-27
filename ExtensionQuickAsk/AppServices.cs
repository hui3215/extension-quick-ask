using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using ExtensionQuickAsk.Commands;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Rendering.Mermaid;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using ExtensionQuickAsk.Settings;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk;

internal sealed partial class AppServices : IDisposable
{
    public AppServices()
    {
        var basePath = Utilities.BaseSettingsPath("ExtensionQuickAsk");
        BaseStorageDirectory = basePath;
        DiagnosticLogger.ConfigureLogDirectory(Path.Combine(basePath, "Logs"));

        var appVersion = typeof(AppServices).Assembly.GetName().Version ?? new Version(0, 5, 1, 0);
        var appVersionText = appVersion.ToString();
        var isPackaged = DetectPackagedProcess();
        DiagnosticLogger.LogInfo("Lifecycle", $"AppServices initializing version={appVersionText} packaged={isPackaged}");

        SettingsManager = new GlobalSettingsManager();
        _lastRenderFlags = SettingsManager.GetSnapshot().GetRenderFeatureFlags();
        RenderCorpusCustomDirectory = Path.Combine(basePath, "RenderCorpusCustom");
        RenderDebugExportDirectory = Path.Combine(basePath, "RenderDebugExports");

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
        RenderTelemetry = new RenderTelemetryService();
        NativeMermaidEngine = new NativeMermaidEngine(RenderTelemetry, maxConcurrency: 2);
        MermaidRenderer = new MermaidDiagramRenderer(
            Path.Combine(basePath, "MermaidCache"),
            httpClientFactory: null,
            localRenderer: null,
            isDarkThemeDetector: SystemThemeDetector.IsSystemDarkTheme,
            nativeEngine: NativeMermaidEngine);

        TokenChartRenderer = new TokenUsageChartRenderer(
            Path.Combine(basePath, "ChartCache"),
            isDarkThemeDetector: SystemThemeDetector.IsSystemDarkTheme);
        FluentIconRenderer = new FluentIconPngRenderer(
            Path.Combine(basePath, "FluentIconCache"),
            isDarkThemeDetector: SystemThemeDetector.IsSystemDarkTheme);
        BrandIconRenderer = new BrandIconPngRenderer(
            Path.Combine(basePath, "BrandIconCache"),
            AppContext.BaseDirectory,
            isDarkThemeDetector: SystemThemeDetector.IsSystemDarkTheme);
        FollowUpComposerAssets = new FollowUpComposerAssetStore(
            Path.Combine(basePath, "FollowUpComposerAssets"));
        ExecutionTraceAssets = new ExecutionTraceAssetStore(
            Path.Combine(basePath, "ExecutionTraceAssets"),
            AppContext.BaseDirectory);
        MathRenderer = new NativeMathRenderer(
            Path.Combine(basePath, "MathCache"),
            isDarkThemeDetector: SystemThemeDetector.IsSystemDarkTheme);
        VitePressAssets = new VitePressNativeAssetStore(Path.Combine(basePath, "VitePressAssets"));

        DataUriImageCache = new DataUriImageCache(Path.Combine(basePath, "ImageCache"));
        RemoteImageCache = new RemoteImageCacheService(
            Path.Combine(basePath, "ImageCache"),
            isDarkThemeDetector: SystemThemeDetector.IsSystemDarkTheme,
            proxyUrlProvider: () => SettingsManager.GetSnapshot().HttpProxy,
            isRemoteLoadingEnabled: () => SettingsManager.GetSnapshot().AllowRemoteImageLoading);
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
        AppLocalization.LanguageChanged += OnLanguageChanged;
        TaskManager.MemoriesChanged += OnHotpathMetadataMutated;
        TaskManager.TodosChanged += OnHotpathMetadataMutated;

        TaskManager.BackgroundNotificationRequested += info =>
            DesktopNotificationService.NotifyBackgroundCompletion(info, SettingsManager.GetSnapshot());
        EnterToSendService = new CommandPaletteEnterToSendService(
            () => TaskManager.CurrentlyViewingSessionId,
            onSessionDeactivated: sessionId => TaskManager.MarkSessionDismissed(sessionId));
        TaskManager.SessionDismissed += dismissedId => EnterToSendService.ClearActiveComposer(dismissedId);
        PageRegistry = new SessionPageRegistry(this);
        _todoReminderService = new TodoReminderService(
            Repository,
            () => SettingsManager.GetSnapshot(),
            () => TaskManager.NotifyTodosChanged());

        LogExportService = new ExtensionLogExportService(
            baseStorageDirectory: basePath,
            settingsFilePath: SettingsManager.FilePath,
            attachmentsDirectory: AttachmentStorage.RootDirectory,
            exportDirectory: ExportService.ExportDirectory,
            repository: Repository,
            renderTelemetry: RenderTelemetry,
            appVersion: appVersionText,
            isPackaged: isPackaged);

        BackupService = new ExtensionBackupService(
            baseStorageDirectory: basePath,
            settingsFilePath: SettingsManager.FilePath,
            attachmentsDirectory: AttachmentStorage.RootDirectory,
            customCorpusDirectory: RenderCorpusCustomDirectory,
            defaultExportDirectory: ExportService.ExportDirectory,
            repository: Repository,
            secretProtector: SecretProtector,
            appVersion: appVersionText);

        SettingsPage = new ExtensionSettingsPage(this);
        CommandSettings = new ExtensionCommandSettings(SettingsPage);
    }

    private readonly TodoReminderService _todoReminderService;
    private RenderFeatureFlags _lastRenderFlags;
    private QuickAskLauncherPage? _sharedLauncherPage;
    private QuickAskPage? _sharedQuickAskFormPage;
    private NewSessionPage? _sharedNewSessionPage;

    public event Action<RenderFeatureFlags>? RenderSettingsChanged;

    public event Action? DataRestored;

    public string BaseStorageDirectory { get; }

    public string RenderCorpusCustomDirectory { get; }

    public string RenderDebugExportDirectory { get; }

    public ExtensionLogExportService LogExportService { get; }

    public ExtensionBackupService BackupService { get; }

    public ExtensionSettingsPage SettingsPage { get; }

    public ExtensionCommandSettings CommandSettings { get; }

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

    public RenderTelemetryService RenderTelemetry { get; }

    public NativeMermaidEngine NativeMermaidEngine { get; }

    public MermaidDiagramRenderer MermaidRenderer { get; }

    public TokenUsageChartRenderer TokenChartRenderer { get; }

    public FluentIconPngRenderer FluentIconRenderer { get; }

    public BrandIconPngRenderer BrandIconRenderer { get; }

    public FollowUpComposerAssetStore FollowUpComposerAssets { get; }

    public ExecutionTraceAssetStore ExecutionTraceAssets { get; }

    public NativeMathRenderer MathRenderer { get; }

    public VitePressNativeAssetStore VitePressAssets { get; }

    public string? GetFluentIconUri(string iconName) => FluentIconRenderer.GetOrRenderIconUri(iconName);

    public string? GetBrandIconUri(BrandIconKey key) => BrandIconRenderer.GetOrRenderBrandIconUri(key);

    public DataUriImageCache DataUriImageCache { get; }

    public RemoteImageCacheService RemoteImageCache { get; }

    public SessionPageRegistry PageRegistry { get; }

    public CommandPaletteEnterToSendService EnterToSendService { get; }

    internal void RegisterSharedPages(
        QuickAskLauncherPage launcherPage,
        QuickAskPage quickAskFormPage,
        NewSessionPage newSessionPage)
    {
        _sharedLauncherPage = launcherPage;
        _sharedQuickAskFormPage = quickAskFormPage;
        _sharedNewSessionPage = newSessionPage;
    }

    internal QuickAskLauncherPage GetSharedLauncherPage() =>
        _sharedLauncherPage ?? new QuickAskLauncherPage(this, subscribeLiveEvents: false);

    internal QuickAskPage GetSharedQuickAskFormPage() =>
        _sharedQuickAskFormPage ?? new QuickAskPage(this, subscribeLiveEvents: false);

    internal NewSessionPage GetSharedNewSessionPage() =>
        _sharedNewSessionPage ?? new NewSessionPage(this, subscribeLiveEvents: false);

    public void InvalidateQuickAskMetadataCache() => FallbackMetadataCache.Invalidate();

    public async Task<BackupRestoreResult> RestoreFromBackupAsync(string zipPath, string? passphrase)
    {
        await TaskManager.StopAllTasksAsync().ConfigureAwait(false);
        var result = BackupService.RestoreBackup(zipPath, passphrase);

        // Clear all cached session pages and regenerable render caches
        PageRegistry.ClearAll();
        MermaidRenderer.ClearCache();
        MathRenderer.ClearCache();

        // Reload global settings from restored settings.json with restored provider catalog
        var restoredProviders = Repository.GetAllProviderConfigs();
        SettingsManager.ReloadFromDisk(restoredProviders);
        FallbackMetadataCache.WarmUpSync();

        // Notify all live UI subscribers without requiring a Command Palette restart
        TaskManager.NotifyAllDataRestored();
        DataRestored?.Invoke();
        return result;
    }

    public RemoteImagePathMetadata? TryLookupRemoteImageMetadata(string localPath) =>
        RemoteImageCache.TryGetPathMetadata(localPath, out var meta) ? meta : null;

    public void Dispose()
    {
        DiagnosticLogger.LogInfo("Lifecycle", "AppServices disposing");
        AppLocalization.LanguageChanged -= OnLanguageChanged;
        SettingsManager.Changed -= OnHotpathMetadataMutated;
        TaskManager.MemoriesChanged -= OnHotpathMetadataMutated;
        TaskManager.TodosChanged -= OnHotpathMetadataMutated;
        SettingsPage.Dispose();
        FallbackMetadataCache.Dispose();
        _todoReminderService.Dispose();
        PageRegistry.Dispose();
        EnterToSendService.Dispose();
        TaskManager.Dispose();
        RemoteImageCache.Dispose();
        NativeMermaidEngine.Dispose();
        Repository.Dispose();
        ModelCatalog.Dispose();
    }

    private void OnHotpathMetadataMutated()
    {
        FallbackMetadataCache.Invalidate();

        var nextFlags = SettingsManager.GetSnapshot().GetRenderFeatureFlags();
        var prevFlags = _lastRenderFlags;
        if (nextFlags == prevFlags)
        {
            return;
        }

        _lastRenderFlags = nextFlags;
        if (nextFlags.DiffersInMermaidFrom(prevFlags))
        {
            MermaidRenderer.ClearCache();
        }

        if (nextFlags.EnableNativeMathRendering != prevFlags.EnableNativeMathRendering)
        {
            MathRenderer.ClearCache();
        }

        if (nextFlags.DiffersInRenderOutputFrom(prevFlags))
        {
            PageRegistry.RefreshAllForRenderSettingsChange();
        }

        RenderSettingsChanged?.Invoke(nextFlags);
    }

    private void OnLanguageChanged(AppLanguage _)
    {
        FallbackMetadataCache.WarmUpSync();
        PageRegistry.RefreshAllForLanguageChange();
    }

    private HttpClient CreateCatalogHttpClient()
    {
        var proxyUrl = SettingsManager.GetSnapshot().HttpProxy?.Trim();
        var proxyInfo = NetworkProxyResolver.ResolveEffectiveProxy(null, proxyUrl);
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        if (proxyInfo.Mode == ProxyResolutionMode.ForceDirect)
        {
            handler.UseProxy = false;
        }
        else if (proxyInfo.ProxyUri is not null)
        {
            handler.Proxy = new LocalBypassWebProxy(proxyInfo.ProxyUri);
            handler.UseProxy = true;
        }

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
    }

    private static bool DetectPackagedProcess()
    {
        try
        {
            _ = Windows.ApplicationModel.Package.Current;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
