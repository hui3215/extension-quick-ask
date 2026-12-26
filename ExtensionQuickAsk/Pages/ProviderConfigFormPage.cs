using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ProviderConfigFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _providerId;
    private readonly ProviderConfig? _newDraft;
    private readonly Action? _onSaved;
    private MarkdownContent? _statusBanner;
    private ProviderConfigForm? _form;
    private bool _isSavedOnce;

    public ProviderConfigFormPage(AppServices services, string providerId, Action? onSaved = null)
        : this(services, providerId, initialConfig: null, isNewCustomProvider: false, onSaved)
    {
    }

    public ProviderConfigFormPage(AppServices services, ProviderConfig initialConfig, bool isNewCustomProvider, Action? onSaved = null)
        : this(services, initialConfig.ProviderId, initialConfig, isNewCustomProvider, onSaved)
    {
    }

    private ProviderConfigFormPage(
        AppServices services,
        string providerId,
        ProviderConfig? initialConfig,
        bool isNewCustomProvider,
        Action? onSaved)
    {
        _services = services;
        _providerId = providerId;
        _newDraft = isNewCustomProvider ? initialConfig : null;
        _isSavedOnce = !isNewCustomProvider;
        _onSaved = onSaved;

        // Zero SQLite reads and zero AdaptiveCard JSON generation in constructor.
        Id = $"quickask.provider.config.{_providerId}";
        var displayName = initialConfig?.DisplayName ?? _providerId;
        Name = isNewCustomProvider ? UiStrings.ProvFormAddName(displayName) : UiStrings.ProvFormConfigName(displayName);
        Title = isNewCustomProvider ? UiStrings.ProvFormAddTitle(displayName) : UiStrings.ProvFormConfigTitle(displayName);
        if (initialConfig is not null)
        {
            Icon = IconCatalog.GetProviderIcon(initialConfig);
            AccentColor = IconCatalog.GetProviderAccentColor(initialConfig);
        }
        else
        {
            Icon = IconCatalog.ProviderConfig;
        }
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var isUnsavedCustom = !_isSavedOnce && _newDraft is not null;
        var cfg = isUnsavedCustom ? _newDraft! : _services.Repository.GetProviderConfig(_providerId);

        Name = isUnsavedCustom ? UiStrings.ProvFormAddName(cfg.DisplayName) : UiStrings.ProvFormConfigName(cfg.DisplayName);
        Title = isUnsavedCustom ? UiStrings.ProvFormAddTitle(cfg.DisplayName) : UiStrings.ProvFormConfigTitle(cfg.DisplayName);
        Icon = IconCatalog.GetProviderIcon(cfg);
        AccentColor = IconCatalog.GetProviderAccentColor(cfg);

        _statusBanner = new MarkdownContent(BuildStatusMarkdown(_services, cfg, null, isUnsavedCustom));
        _form = new ProviderConfigForm(_services, cfg, isUnsavedCustom, OnStatusUpdated, RebuildForm);
        Commands = BuildCommands(cfg, isUnsavedCustom);
        return [_statusBanner, _form];
    }

    private IContextItem[] BuildCommands(ProviderConfig cfg, bool isUnsavedCustom)
    {
        var list = new List<IContextItem>();
        if (!isUnsavedCustom)
        {
            list.Add(new CommandContextItem(new ProviderModelsPage(_services, _providerId, () => RebuildForm(null), initialConfig: cfg))
            {
                Title = UiStrings.ProvFormManageModelsTitle,
                Subtitle = UiStrings.ProvFormManageModelsSubtitle,
                Icon = IconCatalog.ModelList,
                RequestedShortcut = KeyboardShortcuts.SwitchModel,
            });
        }

        list.Add(new CommandContextItem(new AnonymousCommand(RunRefreshCatalogAsync)
        {
            Name = UiStrings.ProvRefreshCatalogTitle,
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = UiStrings.ProvRefreshCatalogTitle,
            Subtitle = UiStrings.ProvFormRefreshCatalogSubtitle(_services.ModelCatalog.CurrentCatalog.CatalogVersion),
            Icon = IconCatalog.Regenerate,
            RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
        });

        if (cfg.IsCustom && !isUnsavedCustom)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(null)
            {
                Name = UiStrings.ProvDeleteCustomName,
                Icon = IconCatalog.Delete,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = UiStrings.ProvDeleteCustomConfirmTitle(cfg.DisplayName),
                    Description = UiStrings.ProvFormDeleteConfirmDesc,
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() =>
                    {
                        _services.Repository.DeleteCustomProvider(_providerId);
                        _services.InvalidateQuickAskMetadataCache();
                        _onSaved?.Invoke();
                    })
                    {
                        Name = UiStrings.ProvConfirmDelete,
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = UiStrings.ProvDeletedCustomToast(cfg.DisplayName),
                            Result = CommandResult.GoBack(),
                        }),
                    },
                }),
            })
            {
                Title = UiStrings.ProvDeleteCustomItemTitle,
                Icon = IconCatalog.Delete,
                IsCritical = true,
                RequestedShortcut = KeyboardShortcuts.DeleteSession,
            });
        }

        return [.. list];
    }

    private void OnStatusUpdated(string markdownMessage, bool isLoading)
    {
        IsLoading = isLoading;
        if (_statusBanner is not null)
        {
            _statusBanner.Body = markdownMessage;
        }
    }

    private void RunRefreshCatalogAsync()
    {
        IsLoading = true;
        var status = new StatusMessage
        {
            Message = UiStrings.ProvRefreshingCatalogStatus,
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(status, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var result = await _services.ModelCatalog.RefreshAsync(force: true, cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(status);
                IsLoading = false;

                if (result.Success)
                {
                    RebuildForm(UiStrings.ProvFormCatalogFeedback(result.Message));
                }

                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Message,
                    State = result.Success ? MessageState.Success : MessageState.Warning,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(status);
                IsLoading = false;
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvFormRefreshFailedToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void RebuildForm(string? feedbackMarkdown)
    {
        _isSavedOnce = true;
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        Title = UiStrings.ProvFormConfigTitle(cfg.DisplayName);
        _statusBanner ??= new MarkdownContent(string.Empty);
        _statusBanner.Body = BuildStatusMarkdown(_services, cfg, feedbackMarkdown, isUnsavedCustom: false);
        _form = new ProviderConfigForm(_services, cfg, isNewCustomProvider: false, OnStatusUpdated, RebuildForm);
        Commands = BuildCommands(cfg, isUnsavedCustom: false);
        _onSaved?.Invoke();
        RaiseItemsChanged();
    }

    private static string BuildStatusMarkdown(AppServices services, ProviderConfig cfg, string? feedback, bool isUnsavedCustom)
    {
        var keyInfo = cfg.HasApiKey
            ? UiStrings.ProvFormKeySavedDpapi(cfg.ApiKeyHint ?? "••••")
            : UiStrings.ProvFormKeyNotSavedHint;
        var aliasInfo = string.IsNullOrWhiteSpace(cfg.Alias) ? string.Empty : UiStrings.ProvFormAliasInfo(cfg.Alias);
        var normalizedProtocol = ProviderProtocols.Normalize(cfg.Protocol, cfg.ProviderId);
        var effectiveProtocol = ProviderProtocols.ResolveEffectiveProtocol(cfg.Protocol, cfg.BaseUrl, cfg.ProviderId);
        var formatTitle = ProviderProtocols.GetDisplayName(normalizedProtocol, cfg.ProviderId);
        var autoDetectedHint = !string.Equals(effectiveProtocol, normalizedProtocol, StringComparison.Ordinal)
            ? UiStrings.ProvFormAutoDetectedHint(ProviderProtocols.GetShortLabel(effectiveProtocol, cfg.ProviderId))
            : string.Empty;
        var endpointPreview = ProviderProtocols.ResolveEndpointPreview(cfg.Protocol, cfg.BaseUrl, cfg.DefaultModel, cfg.ProviderId);
        var revisionNote = effectiveProtocol == ProviderProtocols.GeminiInteractions
            ? UiStrings.ProvFormRevisionNote
            : string.Empty;
        var globalSnapshot = services.SettingsManager.GetSnapshot();
        Uri.TryCreate(cfg.BaseUrl?.Trim(), UriKind.Absolute, out var targetUri);
        var proxyInfo = NetworkProxyResolver.ResolveEffectiveProxy(cfg.ProxyUrl, globalSnapshot.HttpProxy, targetUri);

        var resolvedModels = services.ModelCatalog.ResolveProviderModels(cfg, globalSnapshot);
        var enabledCount = resolvedModels.Count(m => m.IsEnabled);
        var defaultResolved = resolvedModels.FirstOrDefault(m => m.IsDefault);
        var deprecatedHint = defaultResolved?.IsDeprecated == true
            ? UiStrings.ProvFormDeprecatedHint(cfg.DefaultModel, defaultResolved.DeprecatedNote)
            : string.Empty;
        var catalogVer = services.ModelCatalog.CurrentCatalog.CatalogVersion;
        var hint = isUnsavedCustom
            ? UiStrings.ProvFormUnsavedHint
            : UiStrings.ProvFormSavedHint(enabledCount, resolvedModels.Count, catalogVer);

        var baseText = UiStrings.ProvFormStatusMarkdown(
            cfg.DisplayName,
            keyInfo,
            formatTitle,
            autoDetectedHint,
            endpointPreview,
            revisionNote,
            proxyInfo.DisplayLabel,
            cfg.DefaultModel,
            aliasInfo,
            deprecatedHint,
            hint);
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            baseText += $"\n\n{feedback}";
        }

        return baseText;
    }

    private sealed partial class ProviderConfigForm : FormContent
    {
        private readonly AppServices _services;
        private readonly ProviderConfig _initialConfig;
        private readonly bool _isNewCustom;
        private readonly Action<string, bool> _onStatusUpdated;
        private readonly Action<string?> _onRebuildForm;

        public ProviderConfigForm(
            AppServices services,
            ProviderConfig initialConfig,
            bool isNewCustomProvider,
            Action<string, bool> onStatusUpdated,
            Action<string?> onRebuildForm)
        {
            _services = services;
            _initialConfig = initialConfig;
            _isNewCustom = isNewCustomProvider;
            _onStatusUpdated = onStatusUpdated;
            _onRebuildForm = onRebuildForm;

            var cfg = initialConfig;
            var keyPlaceholder = cfg.HasApiKey
                ? UiStrings.ProvFormKeyPlaceholderSaved(cfg.ApiKeyHint ?? "••••")
                : UiStrings.ProvFormKeyPlaceholderEmpty;

            var headersText = FormatHeadersText(cfg.CustomHeaders);
            var normalizedProtocol = ProviderProtocols.Normalize(cfg.Protocol, cfg.ProviderId);
            var baseUrlPlaceholder = UiStrings.ProvFormBaseUrlPlaceholder(ProviderProtocols.GetBaseUrlPlaceholder(normalizedProtocol, cfg.ProviderId));
            var protocolChoicesJson = string.Join(
                ",\n",
                ProviderProtocols.AllFormats.Select(opt =>
                    $$"""                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(opt.Title)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.Value)}}" }"""));

            var customDisplayNameField = cfg.IsCustom
                ? $$"""
                        {
                            "type": "Input.Text",
                            "id": "displayName",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormDisplayNameLabel)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.DisplayName)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormDisplayNameRequired)}}"
                        },
                  """
                : string.Empty;

            var clearKeyAction = !isNewCustomProvider && cfg.HasApiKey
                ? $$"""
                        ,
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormClearKeyTitle)}}",
                            "style": "destructive",
                            "data": { "action": "clearKey" }
                        }
                  """
                : string.Empty;

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Toggle",
                            "id": "enabled",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormEnableToggle)}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(cfg.Enabled ? "true" : "false")}}"
                        },
                        {{customDisplayNameField}}
                        {
                            "type": "Input.ChoiceSet",
                            "id": "protocol",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormProtocolLabel)}}",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(normalizedProtocol)}}",
                            "choices": [
                {{protocolChoicesJson}}
                            ]
                        },
                        {
                            "type": "Input.Text",
                            "id": "apiKey",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormApiKeyLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(keyPlaceholder)}}",
                            "style": "password"
                        },
                        {
                            "type": "Input.Text",
                            "id": "baseUrl",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormBaseUrlLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(baseUrlPlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.BaseUrl)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormBaseUrlRequired)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "proxyUrl",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormProxyLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormProxyPlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.ProxyUrl)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "defaultModel",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormDefaultModelLabel)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.DefaultModel)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormDefaultModelRequired)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "alias",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormAliasLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormAliasPlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.Alias)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "customHeaders",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormHeadersLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormHeadersPlaceholder)}}",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(headersText)}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(isNewCustomProvider ? UiStrings.ProvFormSaveNewButton : UiStrings.ProvFormSaveButton)}}",
                            "style": "positive",
                            "data": { "action": "save" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvTestConnTitle)}}",
                            "data": { "action": "test" }
                        }{{clearKeyAction}}
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var action = "save";
            try
            {
                var dataObj = JsonNode.Parse(data)?.AsObject();
                action = dataObj?["action"]?.ToString() ?? "save";
            }
            catch
            {
            }

            var formObj = JsonNode.Parse(inputs)?.AsObject();
            var existing = _isNewCustom
                ? _initialConfig
                : _services.Repository.GetProviderConfig(_initialConfig.ProviderId);

            if (string.Equals(action, "clearKey", StringComparison.OrdinalIgnoreCase))
            {
                existing.EncryptedApiKey = null;
                existing.ApiKeyHint = null;
                _services.Repository.SaveProviderConfig(existing);
                _services.InvalidateQuickAskMetadataCache();
                _onRebuildForm(UiStrings.ProvFormClearedKeyBanner);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ProvFormClearedKeyToast(existing.DisplayName),
                    Result = CommandResult.KeepOpen(),
                });
            }

            var updated = BuildUpdatedConfig(existing, formObj, out var enteredPlaintextKey);
            if (!string.IsNullOrWhiteSpace(updated.ProxyUrl) &&
                !NetworkProxyResolver.TryNormalizeProxyInput(updated.ProxyUrl, out _, out _))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ProvFormInvalidProxyToast(updated.ProxyUrl),
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "save", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(enteredPlaintextKey))
                {
                    updated.EncryptedApiKey = _services.SecretProtector.Protect(enteredPlaintextKey);
                    updated.ApiKeyHint = _services.SecretProtector.CreateDisplayHint(enteredPlaintextKey);
                }

                _services.Repository.SaveProviderConfig(updated);
                _services.InvalidateQuickAskMetadataCache();
                _onRebuildForm(UiStrings.ProvFormSavedBanner);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ProvFormSavedToast(updated.DisplayName),
                    Result = _isNewCustom ? CommandResult.GoBack() : CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "test", StringComparison.OrdinalIgnoreCase))
            {
                var keyToTest = !string.IsNullOrWhiteSpace(enteredPlaintextKey)
                    ? enteredPlaintextKey!
                    : _services.SecretProtector.Unprotect(existing.EncryptedApiKey ?? string.Empty);

                var formatLabel = ProviderProtocols.GetShortLabel(updated.Protocol, updated.ProviderId);
                _onStatusUpdated(
                    BuildStatusMarkdown(_services, updated, UiStrings.ProvFormTestingBanner(formatLabel, updated.DefaultModel), _isNewCustom),
                    true);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var provider = _services.ProviderFactory.GetProvider(updated);
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                        var result = await provider.TestConnectionAsync(
                            updated,
                            keyToTest,
                            _services.SettingsManager.GetSnapshot(),
                            cts.Token).ConfigureAwait(false);

                        var feedback = result.Success
                            ? UiStrings.ProvFormTestPassedBanner(result.Message)
                            : UiStrings.ProvFormTestFailedBanner(result.Message);
                        _onStatusUpdated(BuildStatusMarkdown(_services, updated, feedback, _isNewCustom), false);
                        new ToastStatusMessage(new StatusMessage
                        {
                            Message = result.Message,
                            State = result.Success ? MessageState.Success : MessageState.Error,
                        }).Show();
                    }
                    catch (Exception ex)
                    {
                        _onStatusUpdated(
                            BuildStatusMarkdown(_services, updated, UiStrings.ProvFormTestExceptionBanner(ex.Message), _isNewCustom),
                            false);
                        new ToastStatusMessage(new StatusMessage
                        {
                            Message = UiStrings.ProvFormTestExceptionToast(ex.Message),
                            State = MessageState.Error,
                        }).Show();
                    }
                });

                return CommandResult.KeepOpen();
            }

            return CommandResult.KeepOpen();
        }

        private static ProviderConfig BuildUpdatedConfig(ProviderConfig existing, JsonObject? formObj, out string? enteredPlaintextKey)
        {
            enteredPlaintextKey = formObj?["apiKey"]?.ToString()?.Trim();
            var enabled = !string.Equals(formObj?["enabled"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
            var displayName = formObj?["displayName"]?.ToString()?.Trim();
            var protocol = formObj?["protocol"]?.ToString()?.Trim();
            var alias = formObj?["alias"]?.ToString()?.Trim().TrimStart('@');
            var baseUrl = formObj?["baseUrl"]?.ToString()?.Trim();
            var proxyUrl = formObj?["proxyUrl"]?.ToString()?.Trim();
            var defaultModel = formObj?["defaultModel"]?.ToString()?.Trim();
            var rawHeaders = formObj?["customHeaders"]?.ToString() ?? string.Empty;

            var finalDefaultModel = string.IsNullOrWhiteSpace(defaultModel) ? existing.DefaultModel : defaultModel;
            var updatedModels = existing.GetEffectiveModels().ToList();
            var defaultEntry = updatedModels.FirstOrDefault(m =>
                string.Equals(m.Id, finalDefaultModel, StringComparison.OrdinalIgnoreCase));
            if (defaultEntry is not null)
            {
                defaultEntry.Enabled = true;
            }
            else if (!string.IsNullOrWhiteSpace(finalDefaultModel))
            {
                updatedModels.Insert(0, new AiModelInfo
                {
                    Id = finalDefaultModel,
                    Enabled = true,
                    OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                });
            }

            return new ProviderConfig
            {
                ProviderId = existing.ProviderId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? existing.DisplayName : displayName,
                Enabled = enabled,
                Protocol = ProviderProtocols.Normalize(
                    string.IsNullOrWhiteSpace(protocol) ? existing.Protocol : protocol,
                    existing.ProviderId),
                Alias = string.IsNullOrWhiteSpace(alias) ? null : alias.ToLowerInvariant(),
                CustomHeaders = ParseHeadersText(rawHeaders),
                IsCustom = existing.IsCustom,
                BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? existing.BaseUrl : baseUrl,
                ProxyUrl = string.IsNullOrWhiteSpace(proxyUrl) ? null : proxyUrl,
                DefaultModel = finalDefaultModel,
                PresetModels = [.. updatedModels.Select(m => m.Id)],
                Models = updatedModels,
                EncryptedApiKey = existing.EncryptedApiKey,
                ApiKeyHint = existing.ApiKeyHint,
                UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
        }

        private static string FormatHeadersText(Dictionary<string, string>? headers)
        {
            if (headers is null || headers.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            foreach (var (k, v) in headers)
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                sb.Append(k).Append(": ").Append(v);
            }

            return sb.ToString();
        }

        private static Dictionary<string, string> ParseHeadersText(string raw)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return dict;
            }

            foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var idx = line.IndexOf(':', StringComparison.Ordinal);
                if (idx <= 0 || idx + 1 >= line.Length)
                {
                    continue;
                }

                var key = line[..idx].Trim();
                var val = line[(idx + 1)..].Trim();
                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
                {
                    dict[key] = val;
                }
            }

            return dict;
        }
    }
}
