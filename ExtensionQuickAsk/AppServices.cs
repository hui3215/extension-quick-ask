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
        MermaidRenderer = new MermaidDiagramRenderer(Path.Combine(basePath, "MermaidCache"));

        TaskManager = new ChatTaskManager(
            Repository,
            SecretProtector,
            ProviderFactory,
            () => SettingsManager.GetSnapshot(),
            DesktopNotificationService.IsCommandPaletteForeground);

        TaskManager.BackgroundNotificationRequested += DesktopNotificationService.NotifyBackgroundCompletion;
        PageRegistry = new SessionPageRegistry(this);
    }

    public SqliteChatRepository Repository { get; }

    public DpapiSecretProtector SecretProtector { get; }

    public GlobalSettingsManager SettingsManager { get; }

    public AiProviderFactory ProviderFactory { get; }

    public ChatTaskManager TaskManager { get; }

    public SessionExportService ExportService { get; }

    public MermaidDiagramRenderer MermaidRenderer { get; }

    public SessionPageRegistry PageRegistry { get; }

    public void Dispose()
    {
        TaskManager.BackgroundNotificationRequested -= DesktopNotificationService.NotifyBackgroundCompletion;
        PageRegistry.Dispose();
        TaskManager.Dispose();
        Repository.Dispose();
    }
}
