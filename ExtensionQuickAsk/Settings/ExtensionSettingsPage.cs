using System;
using System.IO;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Settings;

/// <summary>
/// Implements <see cref="ICommandSettings"/> for Command Palette so both the native Command Palette
/// Settings window (Settings → Extensions → AI Chat) and in-extension settings shortcuts share the
/// exact same <see cref="ExtensionSettingsPage"/>.
/// </summary>
internal sealed partial class ExtensionCommandSettings : ICommandSettings
{
    public ExtensionCommandSettings(ExtensionSettingsPage settingsPage)
    {
        SettingsPage = settingsPage ?? throw new ArgumentNullException(nameof(settingsPage));
    }

    public IContentPage SettingsPage { get; }
}

/// <summary>
/// Unified extension settings <see cref="ContentPage"/> placing all Toolkit-managed global settings
/// first, followed by the compact Diagnostics, Logs &amp; Backup/Restore Adaptive Card at the bottom.
/// </summary>
internal sealed partial class ExtensionSettingsPage : ContentPage, IDisposable
{
    private readonly AppServices _services;
    private readonly SettingsMaintenanceForm _maintenanceForm;
    private bool _disposed;

    public ExtensionSettingsPage(AppServices services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Id = "quickask.page.settings";
        Name = UiStrings.SettingsPageName;
        Title = UiStrings.SettingsPageTitle;
        Icon = IconCatalog.Settings;

        _maintenanceForm = new SettingsMaintenanceForm(
            _services,
            onLoadingChanged: loading => IsLoading = loading,
            onSettingsReloaded: OnSettingsReloadedAfterRestore);

        Commands = BuildCommands();

        _services.SettingsManager.Settings.SettingsChanged += OnToolkitSettingsChanged;
        AppLocalization.LanguageChanged += OnLanguageChanged;
    }

    public override IContent[] GetContent()
    {
        _maintenanceForm.RefreshView();
        var toolkitContents = _services.SettingsManager.Settings.ToContent();
        var combined = new IContent[toolkitContents.Length + 1];
        Array.Copy(toolkitContents, 0, combined, 0, toolkitContents.Length);
        combined[^1] = _maintenanceForm;
        return combined;
    }

    public void RefreshLocalizedChrome()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.SettingsPageName;
        Title = UiStrings.SettingsPageTitle;
        Commands = BuildCommands();
        _maintenanceForm.RefreshView();
        RaiseItemsChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _services.SettingsManager.Settings.SettingsChanged -= OnToolkitSettingsChanged;
        AppLocalization.LanguageChanged -= OnLanguageChanged;
    }

    private void OnToolkitSettingsChanged(object sender, Microsoft.CommandPalette.Extensions.Toolkit.Settings args)
    {
        if (!_disposed)
        {
            RaiseItemsChanged();
        }
    }

    private void OnLanguageChanged(AppLanguage _) => RefreshLocalizedChrome();

    private void OnSettingsReloadedAfterRestore()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.SettingsPageName;
        Title = UiStrings.SettingsPageTitle;
        Commands = BuildCommands();
        RaiseItemsChanged();
    }

    private IContextItem[] BuildCommands() =>
    [
        new CommandContextItem(new AnonymousCommand(() => _maintenanceForm.TriggerExportAllLogs())
        {
            Name = UiStrings.MaintBtnExportLogs,
            Icon = IconCatalog.Export,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = UiStrings.MaintBtnExportLogs,
            Icon = IconCatalog.Export,
        },
        new CommandContextItem(new AnonymousCommand(() => _maintenanceForm.TriggerCreateBackup())
        {
            Name = UiStrings.MaintBtnCreateBackup,
            Icon = IconCatalog.Export,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = UiStrings.MaintBtnCreateBackup,
            Icon = IconCatalog.Export,
        },
        new CommandContextItem(new AnonymousCommand(() => _maintenanceForm.TriggerPickRestore())
        {
            Name = UiStrings.MaintBtnPickRestore,
            Icon = IconCatalog.Import,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = UiStrings.MaintBtnPickRestore,
            Icon = IconCatalog.Import,
        },
        new Separator(),
        new CommandContextItem(new AnonymousCommand(() =>
        {
            try
            {
                var dir = _services.BackupService.DefaultExportDirectory;
                Directory.CreateDirectory(dir);
                _ = ImageActionService.OpenDirectory(dir);
            }
            catch
            {
            }
        })
        {
            Name = UiStrings.MaintBtnOpenExportFolder,
            Icon = IconCatalog.AttachFile,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = UiStrings.MaintBtnOpenExportFolder,
            Icon = IconCatalog.AttachFile,
        },
    ];
}
