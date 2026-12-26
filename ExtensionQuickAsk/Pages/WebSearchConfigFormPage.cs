using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class WebSearchConfigFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _engineId;
    private readonly Action? _onSaved;
    private MarkdownContent? _statusBanner;
    private WebSearchConfigForm? _form;

    public WebSearchConfigFormPage(AppServices services, string engineId, Action? onSaved = null)
    {
        _services = services;
        _engineId = WebSearchEngineMetadata.NormalizeEngineId(engineId);
        _onSaved = onSaved;

        // Zero SQLite reads and zero AdaptiveCard JSON generation in constructor.
        var desc = WebSearchEngineMetadata.GetDescriptor(_engineId);
        Id = $"quickask.websearch.config.{_engineId}";
        Name = UiStrings.ToolFormName(desc.ShortName);
        Title = UiStrings.WebSearchFormTitle(desc.ShortName);
        Icon = IconCatalog.GetWebSearchEngineIcon(_engineId);
        AccentColor = IconCatalog.WebSearchAccent;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var desc = WebSearchEngineMetadata.GetDescriptor(_engineId);
        var cfg = _services.Repository.GetWebSearchEngineConfig(_engineId);
        var isDefault = IsCurrentlyDefault();
        _statusBanner = new MarkdownContent(BuildStatusMarkdown(desc, cfg, isDefault, feedback: null));
        _form = new WebSearchConfigForm(_services, desc, cfg, OnStatusUpdated, RebuildForm);
        return [_statusBanner, _form];
    }

    private bool IsCurrentlyDefault() =>
        string.Equals(
            WebSearchEngineMetadata.NormalizeEngineId(_services.SettingsManager.GetSnapshot().WebSearchEngine),
            _engineId,
            StringComparison.OrdinalIgnoreCase);

    private void OnStatusUpdated(string markdownMessage, bool isLoading)
    {
        IsLoading = isLoading;
        if (_statusBanner is not null)
        {
            _statusBanner.Body = markdownMessage;
        }
    }

    private void RebuildForm(string? feedbackMarkdown)
    {
        var desc = WebSearchEngineMetadata.GetDescriptor(_engineId);
        var cfg = _services.Repository.GetWebSearchEngineConfig(_engineId);
        _statusBanner ??= new MarkdownContent(string.Empty);
        _statusBanner.Body = BuildStatusMarkdown(desc, cfg, IsCurrentlyDefault(), feedbackMarkdown);
        _form = new WebSearchConfigForm(_services, desc, cfg, OnStatusUpdated, RebuildForm);
        _onSaved?.Invoke();
        RaiseItemsChanged();
    }

    private static string BuildStatusMarkdown(
        WebSearchEngineDescriptor desc,
        WebSearchEngineConfig cfg,
        bool isDefault,
        string? feedback)
    {
        var defaultBadge = isDefault ? UiStrings.WebSearchFormDefaultBadge : string.Empty;
        var keyInfo = desc.IsFreeZeroKey
            ? UiStrings.WebSearchFormKeyZeroKey
            : cfg.HasApiKey
                ? UiStrings.ProvFormKeySavedDpapi(cfg.ApiKeyHint ?? "••••")
                : desc.RequiresApiKey
                    ? UiStrings.WebSearchFormKeyNotSaved
                    : UiStrings.WebSearchFormKeyOptionalUnset;

        var endpoint = !string.IsNullOrWhiteSpace(cfg.BaseUrl) ? cfg.BaseUrl : desc.DefaultBaseUrl;
        var endpointLine = string.IsNullOrWhiteSpace(endpoint)
            ? string.Empty
            : UiStrings.WebSearchFormEndpointLine(endpoint);

        var text = UiStrings.WebSearchFormStatusMd(desc.DisplayName, defaultBadge, desc.Description, keyInfo, endpointLine);
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            text += $"\n\n{feedback}";
        }

        return text;
    }

    private sealed partial class WebSearchConfigForm : FormContent
    {
        private readonly AppServices _services;
        private readonly WebSearchEngineDescriptor _descriptor;
        private readonly WebSearchEngineConfig _initialConfig;
        private readonly Action<string, bool> _onStatusUpdated;
        private readonly Action<string?> _onRebuildForm;

        public WebSearchConfigForm(
            AppServices services,
            WebSearchEngineDescriptor descriptor,
            WebSearchEngineConfig initialConfig,
            Action<string, bool> onStatusUpdated,
            Action<string?> onRebuildForm)
        {
            _services = services;
            _descriptor = descriptor;
            _initialConfig = initialConfig;
            _onStatusUpdated = onStatusUpdated;
            _onRebuildForm = onRebuildForm;

            var showApiKeyField = !descriptor.IsFreeZeroKey;
            var showBaseUrlField = !string.Equals(descriptor.EngineId, WebSearchEngineIds.Auto, StringComparison.Ordinal);

            var bodyParts = new System.Collections.Generic.List<string>();

            if (showApiKeyField)
            {
                var keyLabel = descriptor.RequiresApiKey
                    ? UiStrings.ProvFormApiKeyLabel
                    : UiStrings.WebSearchFormKeyOptionalLabel;
                var keyPlaceholder = initialConfig.HasApiKey
                    ? UiStrings.ProvFormKeyPlaceholderSaved(initialConfig.ApiKeyHint ?? "••••")
                    : (descriptor.RequiresApiKey ? UiStrings.WebSearchFormKeyEnterPlaceholder(descriptor.ShortName) : UiStrings.WebSearchFormKeyOptionalPlaceholder);

                bodyParts.Add($$"""
                        {
                            "type": "Input.Text",
                            "id": "apiKey",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(keyLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(keyPlaceholder)}}",
                            "style": "password"
                        }
                    """);
            }

            if (showBaseUrlField)
            {
                var effectiveUrl = !string.IsNullOrWhiteSpace(initialConfig.BaseUrl)
                    ? initialConfig.BaseUrl
                    : descriptor.DefaultBaseUrl;
                var urlLabel = descriptor.RequiresBaseUrl
                    ? UiStrings.WebSearchFormSearxngUrlLabel
                    : UiStrings.WebSearchFormCustomUrlLabel;
                var requiredJson = descriptor.RequiresBaseUrl
                    ? $$"""
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.WebSearchFormUrlRequired)}}",
                      """
                    : string.Empty;

                bodyParts.Add($$"""
                        {
                            "type": "Input.Text",
                            "id": "baseUrl",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(urlLabel)}}",
                            {{requiredJson}}
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(descriptor.DefaultBaseUrl)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(effectiveUrl)}}"
                        }
                    """);
            }

            if (bodyParts.Count == 0)
            {
                bodyParts.Add($$"""
                        {
                            "type": "TextBlock",
                            "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.WebSearchFormAutoExplain)}}",
                            "wrap": true
                        }
                    """);
            }

            var actions = new System.Collections.Generic.List<string>();
            if (showApiKeyField || showBaseUrlField)
            {
                actions.Add($$"""
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormSaveButton)}}",
                            "style": "positive",
                            "data": { "action": "save" }
                        }
                    """);
                actions.Add($$"""
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.WebSearchFormSaveAndDefaultBtn)}}",
                            "data": { "action": "saveAndDefault" }
                        }
                    """);
            }
            else
            {
                actions.Add($$"""
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.WebSearchSetDefaultCmd)}}",
                            "style": "positive",
                            "data": { "action": "setDefault" }
                        }
                    """);
            }

            actions.Add($$"""
                    {
                        "type": "Action.Submit",
                        "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.WebSearchTestCmd)}}",
                        "data": { "action": "test" }
                    }
                """);

            if (showApiKeyField && initialConfig.HasApiKey)
            {
                actions.Add($$"""
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormClearKeyTitle)}}",
                            "style": "destructive",
                            "data": { "action": "clearKey" }
                        }
                    """);
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {{string.Join(",\n", bodyParts)}}
                    ],
                    "actions": [
                        {{string.Join(",\n", actions)}}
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

            JsonObject? formObj = null;
            try
            {
                formObj = string.IsNullOrWhiteSpace(inputs) ? null : JsonNode.Parse(inputs)?.AsObject();
            }
            catch
            {
            }

            var existing = _services.Repository.GetWebSearchEngineConfig(_descriptor.EngineId);

            if (string.Equals(action, "clearKey", StringComparison.OrdinalIgnoreCase))
            {
                existing.EncryptedApiKey = null;
                existing.ApiKeyHint = null;
                _services.Repository.SaveWebSearchEngineConfig(existing);
                _onRebuildForm(UiStrings.WebSearchFormClearedKeyBanner);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ProvFormClearedKeyToast(_descriptor.ShortName),
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "setDefault", StringComparison.OrdinalIgnoreCase))
            {
                _services.SettingsManager.SetWebSearchEngine(_descriptor.EngineId);
                _onRebuildForm(UiStrings.WebSearchFormSetDefaultBanner(_descriptor.ShortName));
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.WebSearchSetDefaultToast(_descriptor.ShortName),
                    Result = CommandResult.KeepOpen(),
                });
            }

            var enteredKey = formObj?["apiKey"]?.ToString()?.Trim();
            var enteredUrl = formObj?["baseUrl"]?.ToString()?.Trim();
            var effectiveUrl = string.IsNullOrWhiteSpace(enteredUrl)
                ? _descriptor.DefaultBaseUrl
                : enteredUrl;

            var updated = new WebSearchEngineConfig
            {
                EngineId = _descriptor.EngineId,
                BaseUrl = effectiveUrl,
                EncryptedApiKey = existing.EncryptedApiKey,
                ApiKeyHint = existing.ApiKeyHint,
                UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };

            if (string.Equals(action, "save", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(action, "saveAndDefault", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(enteredKey))
                {
                    updated.EncryptedApiKey = _services.SecretProtector.Protect(enteredKey);
                    updated.ApiKeyHint = _services.SecretProtector.CreateDisplayHint(enteredKey);
                }

                _services.Repository.SaveWebSearchEngineConfig(updated);
                var alsoDefault = string.Equals(action, "saveAndDefault", StringComparison.OrdinalIgnoreCase);
                if (alsoDefault)
                {
                    _services.SettingsManager.SetWebSearchEngine(_descriptor.EngineId);
                }

                var msg = alsoDefault
                    ? UiStrings.WebSearchFormSavedAndDefaultBanner(_descriptor.ShortName)
                    : UiStrings.WebSearchFormSavedBanner(_descriptor.ShortName);
                _onRebuildForm(msg);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = alsoDefault
                        ? UiStrings.WebSearchFormSavedAndDefaultToast(_descriptor.ShortName)
                        : UiStrings.ProvFormSavedToast(_descriptor.ShortName),
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "test", StringComparison.OrdinalIgnoreCase))
            {
                var keyToTest = !string.IsNullOrWhiteSpace(enteredKey)
                    ? enteredKey!
                    : (!string.IsNullOrWhiteSpace(existing.EncryptedApiKey)
                        ? _services.SecretProtector.Unprotect(existing.EncryptedApiKey)
                        : string.Empty);

                _onStatusUpdated(UiStrings.WebSearchFormTestingBanner(_descriptor.ShortName), true);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                        var result = await _services.WebSearchService.TestEngineAsync(
                            updated,
                            keyToTest,
                            _services.SettingsManager.GetSnapshot(),
                            _services.Repository,
                            cts.Token).ConfigureAwait(false);

                        var feedback = result.Success
                            ? UiStrings.WebSearchFormTestPassedBanner(result.Message)
                            : UiStrings.WebSearchFormTestFailedBanner(result.Message);
                        _onStatusUpdated($"### {_descriptor.DisplayName}\n\n{feedback}", false);
                    }
                    catch (Exception ex)
                    {
                        _onStatusUpdated($"### {_descriptor.DisplayName}\n\n{UiStrings.WebSearchFormTestExceptionBanner(ex.Message)}", false);
                    }
                });

                return CommandResult.KeepOpen();
            }

            return CommandResult.KeepOpen();
        }
    }
}
