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
        ExportService = new SessionExportService();
        _webView2MermaidRenderer = new WebView2MermaidRenderer(Path.Combine(basePath, "WebView2Cache"));
        MermaidRenderer = new MermaidDiagramRenderer(
            Path.Combine(basePath, "MermaidCache"),
            httpClientFactory: null,
            localRenderer: _webView2MermaidRenderer.RenderPngAsync,
            isDarkThemeDetector: WebView2MermaidRenderer.IsSystemDarkTheme);

        AttachmentStorage = new AttachmentStorageService(Path.Combine(basePath, "Attachments"));

        TaskManager = new ChatTaskManager(
            Repository,
            SecretProtector,
            ProviderFactory,
            () => SettingsManager.GetSnapshot(),
            DesktopNotificationService.IsCommandPaletteForeground,
            AttachmentStorage);

        TaskManager.BackgroundNotificationRequested += info =>
            DesktopNotificationService.NotifyBackgroundCompletion(info, SettingsManager.GetSnapshot());
        PageRegistry = new SessionPageRegistry(this);
    }

    private readonly WebView2MermaidRenderer _webView2MermaidRenderer;

    public SqliteChatRepository Repository { get; }

    public DpapiSecretProtector SecretProtector { get; }

    public GlobalSettingsManager SettingsManager { get; }

    public AiProviderFactory ProviderFactory { get; }

    public ChatTaskManager TaskManager { get; }

    public SessionExportService ExportService { get; }

    public AttachmentStorageService AttachmentStorage { get; }

    public MermaidDiagramRenderer MermaidRenderer { get; }

    public SessionPageRegistry PageRegistry { get; }

    public void Dispose()
    {
        PageRegistry.Dispose();
        TaskManager.Dispose();
        _webView2MermaidRenderer.Dispose();
        Repository.Dispose();
    }
}
