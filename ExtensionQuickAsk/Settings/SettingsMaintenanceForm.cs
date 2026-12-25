using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Settings;

/// <summary>
/// Top-of-page Adaptive Card inside the Command Palette Extension Settings page for:
/// 1. One-click redacted export of all extension logs (.zip).
/// 2. Full backup creation (with optional API key inclusion &amp; AES-256-GCM passphrase encryption)
///    and two-step inline preview + confirm restore with automatic rollback &amp; live hot-reload.
/// </summary>
internal sealed partial class SettingsMaintenanceForm : FormContent
{
    private readonly AppServices _services;
    private readonly Action<bool> _onLoadingChanged;
    private readonly Action _onSettingsReloaded;
    private readonly Lock _stateLock = new();

    private int _operationInProgress;
    private bool _includeApiKeys = true;
    private string? _statusMessage;
    private string _statusStyle = "accent";
    private BackupInspectResult? _pendingRestore;
    private string? _stagedPassphrase;

    public SettingsMaintenanceForm(
        AppServices services,
        Action<bool> onLoadingChanged,
        Action onSettingsReloaded)
    {
        _services = services;
        _onLoadingChanged = onLoadingChanged;
        _onSettingsReloaded = onSettingsReloaded;
        RefreshView();
    }

    public void RefreshView()
    {
        string nextTemplate;
        lock (_stateLock)
        {
            nextTemplate = BuildTemplateJsonLocked();
        }

        TemplateJson = nextTemplate;
        DataJson = "{}";
    }

    public void TriggerExportAllLogs() => StartExportLogs();

    public void TriggerCreateBackup(bool? includeApiKeysOverride = null, string? passphrase = null)
    {
        bool effectiveIncludeKeys;
        lock (_stateLock)
        {
            if (includeApiKeysOverride.HasValue)
            {
                _includeApiKeys = includeApiKeysOverride.Value;
            }

            effectiveIncludeKeys = _includeApiKeys;
        }

        StartCreateBackup(effectiveIncludeKeys, passphrase);
    }

    public void TriggerPickRestore(string? initialPassphrase = null) => StartPickRestore(initialPassphrase);

    public override ICommandResult SubmitForm(string inputs, string data)
    {
        var action = ExtractJsonString(data, "action") ?? string.Empty;
        var inputIncludeKeys = ExtractJsonString(inputs, "includeApiKeys");
        var inputPassphrase = ExtractJsonString(inputs, "passphrase");
        var inputRestorePassphrase = ExtractJsonString(inputs, "restorePassphrase");

        if (!string.IsNullOrWhiteSpace(inputIncludeKeys))
        {
            lock (_stateLock)
            {
                _includeApiKeys = !string.Equals(inputIncludeKeys, "false", StringComparison.OrdinalIgnoreCase);
            }
        }

        switch (action)
        {
            case "exportLogs":
                StartExportLogs();
                return CommandResult.KeepOpen();

            case "openLogFolder":
                OpenLogFolder();
                return CommandResult.KeepOpen();

            case "createBackup":
                bool includeKeys;
                lock (_stateLock)
                {
                    includeKeys = _includeApiKeys;
                }

                StartCreateBackup(includeKeys, inputPassphrase);
                return CommandResult.KeepOpen();

            case "pickRestore":
                StartPickRestore(inputPassphrase);
                return CommandResult.KeepOpen();

            case "confirmRestore":
                StartConfirmRestore(inputRestorePassphrase);
                return CommandResult.KeepOpen();

            case "cancelRestore":
                CancelPendingRestore();
                return CommandResult.KeepOpen();

            default:
                return CommandResult.KeepOpen();
        }
    }

    private void StartExportLogs()
    {
        if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
        {
            ShowBusyToast();
            return;
        }

        SetStatus(UiStrings.MaintBusyExportingLogs, "accent");
        _onLoadingChanged(true);

        _ = Task.Run(() =>
        {
            try
            {
                var result = _services.LogExportService.ExportAllLogs();
                var fileName = Path.GetFileName(result.ZipFilePath);

                try
                {
                    ClipboardHelper.SetText(result.ZipFilePath);
                }
                catch
                {
                    // Non-fatal if clipboard is busy
                }

                _ = ImageActionService.RevealInExplorer(result.ZipFilePath);

                SetStatus(
                    UiStrings.MaintExportLogsSuccess(result.LogFileCount, result.DiagnosticFileCount, fileName, result.ZipFilePath),
                    "good");
                ShowToast(UiStrings.MaintExportLogsSuccessToast(fileName), MessageState.Success);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError("SettingsMaintenance", "Export all logs failed", ex);
                var safeErr = SecretRedactor.Redact(ex.Message);
                SetStatus(UiStrings.MaintExportLogsFailed(safeErr), "attention");
                ShowToast(UiStrings.MaintExportLogsFailed(safeErr), MessageState.Error);
            }
            finally
            {
                _onLoadingChanged(false);
                Interlocked.Exchange(ref _operationInProgress, 0);
            }
        });
    }

    private void OpenLogFolder()
    {
        try
        {
            var dir = DiagnosticLogger.ActiveLogDirectory;
            Directory.CreateDirectory(dir);
            _ = ImageActionService.OpenDirectory(dir);
        }
        catch (Exception ex)
        {
            var safeErr = SecretRedactor.Redact(ex.Message);
            SetStatus(UiStrings.ImgOpenDirFailed(safeErr), "attention");
            ShowToast(UiStrings.ImgOpenDirFailed(safeErr), MessageState.Error);
        }
    }

    private void StartCreateBackup(bool includeApiKeys, string? passphrase)
    {
        if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
        {
            ShowBusyToast();
            return;
        }

        SetStatus(UiStrings.MaintBusyCreatingBackup, "accent");
        _onLoadingChanged(true);

        _ = Task.Run(() =>
        {
            try
            {
                var effectivePassphrase = string.IsNullOrEmpty(passphrase) ? null : passphrase;
                var result = _services.BackupService.CreateBackup(new BackupOptions(
                    IncludeApiKeys: includeApiKeys,
                    Passphrase: effectivePassphrase));

                var fileName = Path.GetFileName(result.ZipFilePath);
                try
                {
                    ClipboardHelper.SetText(result.ZipFilePath);
                }
                catch
                {
                }

                _ = ImageActionService.RevealInExplorer(result.ZipFilePath);

                var sizeText = FormatByteSize(result.FileSizeBytes);
                var modeLabel = UiStrings.MaintSecretModeLabel(result.SecretMode);
                SetStatus(
                    UiStrings.MaintBackupSuccess(
                        fileName,
                        sizeText,
                        modeLabel,
                        result.Counts.Sessions,
                        result.Counts.AttachmentFiles,
                        result.ZipFilePath),
                    "good");
                ShowToast(UiStrings.MaintBackupSuccessToast(fileName), MessageState.Success);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError("SettingsMaintenance", "Create backup failed", ex);
                var safeErr = SecretRedactor.Redact(ex.Message);
                SetStatus(UiStrings.MaintBackupFailed(safeErr), "attention");
                ShowToast(UiStrings.MaintBackupFailed(safeErr), MessageState.Error);
            }
            finally
            {
                _onLoadingChanged(false);
                Interlocked.Exchange(ref _operationInProgress, 0);
            }
        });
    }

    private void StartPickRestore(string? initialPassphrase)
    {
        if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
        {
            ShowBusyToast();
            return;
        }

        SetStatus(UiStrings.MaintBusyPickingBackup, "accent");
        _onLoadingChanged(true);

        _ = Task.Run(() =>
        {
            try
            {
                var zipPath = NativeFilePicker.PickZipFile(
                    UiStrings.FilePickerDefaultZipTitle,
                    _services.BackupService.DefaultExportDirectory);

                if (string.IsNullOrWhiteSpace(zipPath))
                {
                    lock (_stateLock)
                    {
                        _statusMessage = null;
                    }

                    RefreshView();
                    return;
                }

                var inspection = Core.Services.ExtensionBackupService.InspectBackup(zipPath);
                if (!inspection.IsValid || inspection.Manifest is null)
                {
                    var err = inspection.ErrorMessage ?? Core.Localization.CoreStrings.BackupInvalidManifest;
                    lock (_stateLock)
                    {
                        _pendingRestore = null;
                        _stagedPassphrase = null;
                        _statusMessage = UiStrings.MaintRestoreInspectFailed(err);
                        _statusStyle = "attention";
                    }

                    RefreshView();
                    ShowToast(UiStrings.MaintRestoreInspectFailed(err), MessageState.Error);
                    return;
                }

                lock (_stateLock)
                {
                    _pendingRestore = inspection;
                    _stagedPassphrase = string.IsNullOrEmpty(initialPassphrase) ? null : initialPassphrase;
                    _statusMessage = null;
                }

                RefreshView();
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError("SettingsMaintenance", "Pick backup file failed", ex);
                var safeErr = SecretRedactor.Redact(ex.Message);
                SetStatus(UiStrings.MaintRestoreInspectFailed(safeErr), "attention");
                ShowToast(UiStrings.MaintRestoreInspectFailed(safeErr), MessageState.Error);
            }
            finally
            {
                _onLoadingChanged(false);
                Interlocked.Exchange(ref _operationInProgress, 0);
            }
        });
    }

    private void StartConfirmRestore(string? inputRestorePassphrase)
    {
        BackupInspectResult? pending;
        string? effectivePassphrase;
        lock (_stateLock)
        {
            pending = _pendingRestore;
            effectivePassphrase = !string.IsNullOrEmpty(inputRestorePassphrase)
                ? inputRestorePassphrase
                : _stagedPassphrase;
        }

        if (pending is null || !pending.IsValid || pending.Manifest is null)
        {
            CancelPendingRestore();
            return;
        }

        if (pending.RequiresPassphrase && string.IsNullOrEmpty(effectivePassphrase))
        {
            var err = Core.Localization.CoreStrings.BackupPassphraseRequired;
            SetStatus(UiStrings.MaintRestoreFailed(err), "warning");
            ShowToast(err, MessageState.Warning);
            return;
        }

        if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
        {
            ShowBusyToast();
            return;
        }

        SetStatus(UiStrings.MaintBusyRestoring, "accent");
        _onLoadingChanged(true);

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _services.RestoreFromBackupAsync(pending.ZipFilePath, effectivePassphrase).ConfigureAwait(false);

                string? warningDetail = null;
                var unreadableAll = new List<string>(result.UnreadableSecretProviders.Count + result.UnreadableSecretSearchEngines.Count);
                unreadableAll.AddRange(result.UnreadableSecretProviders);
                unreadableAll.AddRange(result.UnreadableSecretSearchEngines);
                if (unreadableAll.Count > 0)
                {
                    warningDetail = UiStrings.MaintRestoreUnreadableKeysWarning(string.Join(", ", unreadableAll));
                }

                lock (_stateLock)
                {
                    _pendingRestore = null;
                    _stagedPassphrase = null;
                    _statusMessage = UiStrings.MaintRestoreSuccess(
                        result.Manifest.Counts.Sessions,
                        result.Manifest.Counts.Memories,
                        result.Manifest.Counts.Todos,
                        result.RestoredSecretCount,
                        result.RemappedAttachmentCount,
                        warningDetail);
                    _statusStyle = warningDetail is null ? "good" : "warning";
                }

                RefreshView();
                _onSettingsReloaded();
                ShowToast(UiStrings.MaintRestoreSuccessToast, warningDetail is null ? MessageState.Success : MessageState.Warning);
            }
            catch (BackupPassphraseException bpEx)
            {
                // Keep confirmation panel open so user can retry entering the passphrase immediately
                lock (_stateLock)
                {
                    _stagedPassphrase = null;
                    _statusMessage = UiStrings.MaintRestoreFailed(bpEx.Message);
                    _statusStyle = "warning";
                }

                RefreshView();
                ShowToast(bpEx.Message, MessageState.Warning);
            }
            catch (Exception ex)
            {
                DiagnosticLogger.LogError("SettingsMaintenance", "Restore failed", ex);
                var safeErr = SecretRedactor.Redact(ex.Message);
                lock (_stateLock)
                {
                    _pendingRestore = null;
                    _stagedPassphrase = null;
                    _statusMessage = UiStrings.MaintRestoreFailed(safeErr);
                    _statusStyle = "attention";
                }

                RefreshView();
                ShowToast(UiStrings.MaintRestoreFailed(safeErr), MessageState.Error);
            }
            finally
            {
                _onLoadingChanged(false);
                Interlocked.Exchange(ref _operationInProgress, 0);
            }
        });
    }

    private void CancelPendingRestore()
    {
        lock (_stateLock)
        {
            _pendingRestore = null;
            _stagedPassphrase = null;
            _statusMessage = UiStrings.MaintRestoreCanceled;
            _statusStyle = "accent";
        }

        RefreshView();
    }

    private void SetStatus(string message, string style)
    {
        lock (_stateLock)
        {
            _statusMessage = message;
            _statusStyle = style;
        }

        RefreshView();
    }

    private string BuildTemplateJsonLocked()
    {
        var (sessions, memories, todos, logFiles, logSizeText) = ReadOverviewStats();
        var summaryText = UiStrings.MaintCardSummary(sessions, memories, todos, logFiles, logSizeText);

        var bodyElements = new List<string>(6)
        {
            $$"""
            {
              "type": "TextBlock",
              "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintCardTitle)}}",
              "weight": "Bolder",
              "size": "Medium",
              "wrap": true
            }
            """,
            $$"""
            {
              "type": "TextBlock",
              "text": "{{AdaptiveCardHelpers.EscapeJsonString(summaryText)}}",
              "isSubtle": true,
              "size": "Small",
              "spacing": "Small",
              "wrap": true
            }
            """,
        };

        string actionsJson;

        if (_pendingRestore is { IsValid: true, Manifest: not null } pending)
        {
            bodyElements.Add(BuildPendingRestoreContainerJson(pending));
            actionsJson = $$"""
                {
                  "type": "Action.Submit",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintBtnConfirmRestore)}}",
                  "style": "destructive",
                  "data": { "action": "confirmRestore" }
                },
                {
                  "type": "Action.Submit",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintBtnCancelRestore)}}",
                  "data": { "action": "cancelRestore" }
                }
                """;
        }
        else
        {
            bodyElements.Add($$"""
                {
                  "type": "Input.Toggle",
                  "id": "includeApiKeys",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintIncludeKeysToggle)}}",
                  "valueOn": "true",
                  "valueOff": "false",
                  "value": "{{(_includeApiKeys ? "true" : "false")}}",
                  "spacing": "Medium"
                }
                """);
            bodyElements.Add($$"""
                {
                  "type": "Input.Text",
                  "id": "passphrase",
                  "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintPassphraseLabel)}}",
                  "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintPassphrasePlaceholder)}}",
                  "style": "password",
                  "value": ""
                }
                """);

            actionsJson = $$"""
                {
                  "type": "Action.Submit",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintBtnExportLogs)}}",
                  "style": "positive",
                  "data": { "action": "exportLogs" }
                },
                {
                  "type": "Action.Submit",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintBtnCreateBackup)}}",
                  "data": { "action": "createBackup" }
                },
                {
                  "type": "Action.Submit",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintBtnPickRestore)}}",
                  "data": { "action": "pickRestore" }
                },
                {
                  "type": "Action.Submit",
                  "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintBtnOpenLogFolder)}}",
                  "data": { "action": "openLogFolder" }
                }
                """;
        }

        if (!string.IsNullOrWhiteSpace(_statusMessage))
        {
            bodyElements.Add($$"""
                {
                  "type": "Container",
                  "style": "{{AdaptiveCardHelpers.EscapeJsonString(_statusStyle)}}",
                  "spacing": "Medium",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "{{AdaptiveCardHelpers.EscapeJsonString(_statusMessage)}}",
                      "size": "Small",
                      "wrap": true
                    }
                  ]
                }
                """);
        }

        var bodyJson = string.Join(",\n", bodyElements);
        return $$"""
            {
              "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
              "type": "AdaptiveCard",
              "version": "1.5",
              "body": [
            {{bodyJson}}
              ],
              "actions": [
            {{actionsJson}}
              ]
            }
            """;
    }

    private static string BuildPendingRestoreContainerJson(BackupInspectResult pending)
    {
        var manifest = pending.Manifest!;
        var fileName = Path.GetFileName(pending.ZipFilePath);
        var createdDisplay = FormatCreatedTime(manifest.CreatedAtUtc);
        var sizeDisplay = FormatByteSize(pending.FileSizeBytes);
        var contentsDisplay = UiStrings.MaintRestoreContentsValue(
            manifest.Counts.Sessions,
            manifest.Counts.Messages,
            manifest.Counts.Providers,
            manifest.Counts.Memories,
            manifest.Counts.Todos,
            manifest.Counts.PromptTemplates,
            manifest.Counts.AttachmentFiles);
        var secretModeDisplay = UiStrings.MaintSecretModeLabel(manifest.SecretMode);

        var items = new List<string>(5)
        {
            $$"""
            {
              "type": "TextBlock",
              "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreConfirmHeading(fileName))}}",
              "weight": "Bolder",
              "color": "Attention",
              "wrap": true
            }
            """,
            $$"""
            {
              "type": "FactSet",
              "spacing": "Small",
              "facts": [
                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreFactTime)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(createdDisplay)}}" },
                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreFactVersion)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(manifest.AppVersion)}}" },
                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreFactSize)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(sizeDisplay)}}" },
                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreFactContents)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(contentsDisplay)}}" },
                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreFactSecrets)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(secretModeDisplay)}}" }
              ]
            }
            """,
            $$"""
            {
              "type": "TextBlock",
              "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreOverwriteNotice)}}",
              "size": "Small",
              "isSubtle": true,
              "wrap": true,
              "spacing": "Small"
            }
            """,
        };

        if (string.Equals(manifest.SecretMode, BackupSecretModes.None, StringComparison.OrdinalIgnoreCase))
        {
            items.Add($$"""
                {
                  "type": "TextBlock",
                  "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestoreNoKeysNotice)}}",
                  "size": "Small",
                  "color": "Warning",
                  "wrap": true,
                  "spacing": "Small"
                }
                """);
        }

        if (pending.RequiresPassphrase)
        {
            items.Add($$"""
                {
                  "type": "Input.Text",
                  "id": "restorePassphrase",
                  "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestorePassphraseLabel)}}",
                  "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.MaintRestorePassphrasePlaceholder)}}",
                  "style": "password",
                  "value": "",
                  "spacing": "Small"
                }
                """);
        }

        return $$"""
            {
              "type": "Container",
              "style": "emphasis",
              "spacing": "Medium",
              "items": [
            {{string.Join(",\n", items)}}
              ]
            }
            """;
    }

    private (int Sessions, int Memories, int Todos, int LogFiles, string LogSizeText) ReadOverviewStats()
    {
        var sessions = 0;
        var memories = 0;
        var todos = 0;
        try
        {
            sessions = _services.Repository.GetSessionCount();
            memories = _services.Repository.GetMemorySummaryCounts().Total;
            var todoCounts = _services.Repository.GetTodoSummaryCounts();
            todos = todoCounts.OpenCount + todoCounts.CompletedCount;
        }
        catch
        {
        }

        var (logFiles, logBytes) = DiagnosticLogger.GetLogStorageStats(includeLegacyDirectory: true);
        return (sessions, memories, todos, logFiles, FormatByteSize(logBytes));
    }

    private static string? ExtractJsonString(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty(propertyName, out var prop))
            {
                return prop.ValueKind switch
                {
                    JsonValueKind.String => prop.GetString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Number => prop.GetRawText(),
                    _ => null,
                };
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string FormatCreatedTime(string? isoUtc)
    {
        if (!string.IsNullOrWhiteSpace(isoUtc) &&
            DateTimeOffset.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return isoUtc ?? "-";
    }

    private static string FormatByteSize(long bytes)
    {
        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        if (bytes < 1024L * 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.0} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):0.00} MB");
    }

    private static void ShowBusyToast() =>
        ShowToast(UiStrings.MaintBusyOperationInProgress, MessageState.Warning);

    private static void ShowToast(string message, MessageState state)
    {
        try
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = message,
                State = state,
            }).Show();
        }
        catch
        {
        }
    }
}
