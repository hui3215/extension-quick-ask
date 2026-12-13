using System;
using System.IO;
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
        var dbPath = Path.Combine(basePath, "quickask.db");
        Repository = new SqliteChatRepository(dbPath);
        Repository.Initialize();
        Repository.RecoverInterruptedStreamingSessions();

        SecretProtector = new DpapiSecretProtector();
        SettingsManager = new GlobalSettingsManager();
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

        AttachmentStorage = new AttachmentStorageService(Path.Combine(basePath, "Attachments"));

        TaskManager = new ChatTaskManager(
            Repository,
            SecretProtector,
            ProviderFactory,
            () => SettingsManager.GetSnapshot(),
            DesktopNotificationService.IsCommandPaletteForeground,
            AttachmentStorage,
            WebSearchService);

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

    public SqliteChatRepository Repository { get; }

    public DpapiSecretProtector SecretProtector { get; }

    public GlobalSettingsManager SettingsManager { get; }

    public AiProviderFactory ProviderFactory { get; }

    public WebSearchService WebSearchService { get; }

    public ChatTaskManager TaskManager { get; }

    public SessionExportService ExportService { get; }

    public AttachmentStorageService AttachmentStorage { get; }

    public MermaidDiagramRenderer MermaidRenderer { get; }

    public TokenUsageChartRenderer TokenChartRenderer { get; }

    public SessionPageRegistry PageRegistry { get; }

    public CommandPaletteAutoScrollService AutoScrollService { get; }

    public void Dispose()
    {
        _todoReminderService.Dispose();
        PageRegistry.Dispose();
        AutoScrollService.Dispose();
        TaskManager.Dispose();
        _webView2MermaidRenderer.Dispose();
        Repository.Dispose();
    }
}
