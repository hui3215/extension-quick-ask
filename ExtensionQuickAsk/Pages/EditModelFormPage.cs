using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditModelFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _providerId;
    private readonly Action? _onSaved;
    private string? _modelId;
    private MarkdownContent? _headerBanner;
    private EditModelForm? _form;

    public EditModelFormPage(AppServices services, string providerId, string? originalModelId, Action? onSaved = null)
    {
        _services = services;
        _providerId = providerId;
        _modelId = string.IsNullOrWhiteSpace(originalModelId) ? null : originalModelId.Trim();
        _onSaved = onSaved;

        // Zero SQLite reads and zero AdaptiveCard JSON generation in constructor.
        var isNew = _modelId is null;
        Id = isNew ? $"quickask.model.add.{providerId}" : $"quickask.model.edit.{providerId}.{_modelId}";
        Name = isNew ? UiStrings.ModelsAddManualTitle : UiStrings.EditModelConfigName(_modelId!);
        Title = isNew ? UiStrings.EditModelAddTitle : UiStrings.EditModelEditTitle(_modelId!);
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        _headerBanner = new MarkdownContent(BuildHeaderMarkdown());
        _form = new EditModelForm(_services, _providerId, _modelId, OnModelUpdated);
        return [_headerBanner, _form];
    }

    private void OnModelUpdated(string savedModelId)
    {
        _modelId = savedModelId;
        Title = UiStrings.EditModelEditTitle(savedModelId);
        _headerBanner ??= new MarkdownContent(string.Empty);
        _headerBanner.Body = BuildHeaderMarkdown();
        _form = new EditModelForm(_services, _providerId, _modelId, OnModelUpdated);
        _onSaved?.Invoke();
        RaiseItemsChanged();
    }

    private string BuildHeaderMarkdown()
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        var catalogVer = _services.ModelCatalog.CurrentCatalog.CatalogVersion;
        if (_modelId is null)
        {
            return UiStrings.EditModelNewHeader(cfg.DisplayName, catalogVer);
        }

        var resolved = _services.ModelCatalog.ResolveModel(cfg, _modelId, _services.SettingsManager.GetSnapshot());
        var origin = resolved.IsBuiltInCatalogModel
            ? UiStrings.EditModelOriginBuiltInReadOnly
            : (resolved.IsFromRemoteApi ? UiStrings.ModelsOriginRemote : UiStrings.ModelsOriginManual);
        var overrideSummary = resolved.HasAnyUserOverride ? UiStrings.EditModelHasOverrides : UiStrings.EditModelAllSmartDefaults;
        var deprecatedLine = resolved.IsDeprecated
            ? UiStrings.EditModelDeprecatedBanner(resolved.DeprecatedNote)
            : string.Empty;

        return UiStrings.EditModelExistingHeader(resolved.DisplayName.Value, cfg.DisplayName, origin, overrideSummary, catalogVer, deprecatedLine);
    }

    private sealed partial class EditModelForm : FormContent
    {
        private readonly AppServices _services;
        private readonly string _providerId;
        private readonly string? _originalModelId;
        private readonly Action<string> _onModelUpdated;

        public EditModelForm(AppServices services, string providerId, string? originalModelId, Action<string> onModelUpdated)
        {
            _services = services;
            _providerId = providerId;
            _originalModelId = originalModelId;
            _onModelUpdated = onModelUpdated;

            var cfg = _services.Repository.GetProviderConfig(_providerId);
            var global = _services.SettingsManager.GetSnapshot();
            var isNew = string.IsNullOrWhiteSpace(originalModelId);
            var resolved = isNew
                ? null
                : _services.ModelCatalog.ResolveModel(cfg, originalModelId!, global);
            var userOverride = resolved?.UserOverride;
            var isBuiltInReadOnly = resolved?.IsBuiltInCatalogModel == true;

            var bodyItems = new List<string>();

            // 1. Model ID (read-only for built-in catalog models)
            if (isBuiltInReadOnly)
            {
                bodyItems.Add($$"""
                    {
                        "type": "TextBlock",
                        "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelReadOnlyIdText(resolved!.Id))}}",
                        "weight": "Bolder",
                        "wrap": true
                    }
                    """);
            }
            else
            {
                bodyItems.Add($$"""
                    {
                        "type": "Input.Text",
                        "id": "modelId",
                        "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelIdLabel)}}",
                        "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelIdPlaceholder)}}",
                        "value": "{{AdaptiveCardHelpers.EscapeJsonString(originalModelId ?? string.Empty)}}",
                        "isRequired": true,
                        "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelIdRequired)}}"
                    }
                    """);
            }

            // 2. Display Name
            var displayNamePlaceholder = resolved is not null
                ? UiStrings.EditModelAutoWithSource(resolved.SmartDefaultDisplayName.Value, ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultDisplayName.Source))
                : UiStrings.EditModelDisplayNamePlaceholderDefault;
            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "displayName",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelDisplayNameLabel)}}",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(displayNamePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.DisplayName ?? string.Empty)}}"
                }
                """);

            // 3. Context Window
            var ctxPlaceholder = resolved is not null
                ? UiStrings.EditModelAutoWithSource(AiModelInfo.FormatTokensBadge(resolved.SmartDefaultContextWindowTokens.Value), ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultContextWindowTokens.Source))
                : UiStrings.EditModelCtxPlaceholderDefault;
            var ctxValue = userOverride?.ContextWindowTokens is > 0
                ? AiModelInfo.FormatTokensBadge(userOverride.ContextWindowTokens.Value)
                : string.Empty;
            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "contextWindow",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelCtxLabel)}}",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(ctxPlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(ctxValue)}}"
                }
                """);

            // 4. Max Output Tokens
            var maxOutPlaceholder = resolved is not null
                ? UiStrings.EditModelAutoWithSource(AiModelInfo.FormatTokensBadge(resolved.SmartDefaultMaxOutputTokens.Value), ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultMaxOutputTokens.Source))
                : UiStrings.EditModelMaxOutPlaceholderDefault;
            var maxOutValue = userOverride?.MaxOutputTokens is > 0
                ? AiModelInfo.FormatTokensBadge(userOverride.MaxOutputTokens.Value)
                : string.Empty;
            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "maxOutputTokens",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelMaxOutLabel)}}",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(maxOutPlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(maxOutValue)}}"
                }
                """);

            // 5. Reasoning Effort (only shown when model supports reasoning)
            if (resolved is not null && resolved.SupportsReasoning.Value)
            {
                var smartLevelLabel = ModelCatalogDisplayHelpers.GetReasoningLevelLabel(resolved.SmartDefaultReasoningEffort.Value);
                var smartLevelSrc = ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultReasoningEffort.Source);
                var choices = new List<string>
                {
                    $$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelReasoningAutoChoice(smartLevelLabel, smartLevelSrc))}}", "value": "auto" }""",
                };

                var levels = resolved.SupportedReasoningLevels.Count > 0
                    ? resolved.SupportedReasoningLevels
                    : ["off", "low", "medium", "high"];
                foreach (var lvl in levels)
                {
                    var label = $"{ModelCatalogDisplayHelpers.GetReasoningLevelLabel(lvl)} ({lvl})";
                    choices.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(label)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(lvl)}}" }""");
                }

                var selectedEffort = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(userOverride?.ReasoningEffort) ?? "auto";
                bodyItems.Add($$"""
                    {
                        "type": "Input.ChoiceSet",
                        "id": "reasoningEffort",
                        "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelReasoningLabel(ModelCatalogDisplayHelpers.GetStrategyLabel(resolved.ReasoningStrategy)))}}",
                        "style": "compact",
                        "value": "{{AdaptiveCardHelpers.EscapeJsonString(selectedEffort)}}",
                        "choices": [{{string.Join(",", choices)}}]
                    }
                    """);
            }

            // 6. Temperature (hidden for reasoning models that do not support temperature)
            if (resolved is null || resolved.SupportsTemperature.Value)
            {
                var tempPlaceholder = UiStrings.EditModelTempPlaceholder(global.Temperature);
                var tempValue = userOverride?.Temperature.HasValue == true
                    ? userOverride.Temperature.Value.ToString("0.##", CultureInfo.InvariantCulture)
                    : string.Empty;
                bodyItems.Add($$"""
                    {
                        "type": "Input.Text",
                        "id": "temperature",
                        "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelTempLabel)}}",
                        "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(tempPlaceholder)}}",
                        "value": "{{AdaptiveCardHelpers.EscapeJsonString(tempValue)}}"
                    }
                    """);
            }
            else
            {
                bodyItems.Add($$"""
                    {
                        "type": "TextBlock",
                        "text": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelTempUnsupportedNote)}}",
                        "isSubtle": true,
                        "size": "Small",
                        "wrap": true
                    }
                    """);
            }

            // 7. Capability Switches (3-state ChoiceSet so unedited fields remain null / smart default)
            bodyItems.Add(BuildTriStateCapabilityChoice(
                id: "supportsVision",
                label: UiStrings.EditModelCapVisionLabel,
                currentOverride: userOverride?.SupportsVision,
                smartDefault: resolved?.SmartDefaultSupportsVision));

            bodyItems.Add(BuildTriStateCapabilityChoice(
                id: "supportsReasoning",
                label: UiStrings.EditModelCapReasoningLabel,
                currentOverride: userOverride?.SupportsReasoning,
                smartDefault: resolved?.SmartDefaultSupportsReasoning));

            bodyItems.Add(BuildTriStateCapabilityChoice(
                id: "supportsToolCalling",
                label: UiStrings.EditModelCapToolsLabel,
                currentOverride: userOverride?.SupportsToolCalling,
                smartDefault: resolved?.SmartDefaultSupportsToolCalling));

            // 8. Reference Pricing
            var smartPrice = resolved?.SmartDefaultPricing;
            var inPricePlaceholder = FormatPricePlaceholder(smartPrice, p => p.InputPricePerMillionUsd, "0.40");
            var outPricePlaceholder = FormatPricePlaceholder(smartPrice, p => p.OutputPricePerMillionUsd, "1.60");
            var cachePricePlaceholder = FormatPricePlaceholder(smartPrice, p => p.CachedInputPricePerMillionUsd, "0.10");

            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "inputPrice",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelInputPriceLabel)}}",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(inPricePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.InputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty)}}"
                }
                """);

            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "outputPrice",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelOutputPriceLabel)}}",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(outPricePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.OutputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty)}}"
                }
                """);

            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "cachedPrice",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelCachedPriceLabel)}}",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(cachePricePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.CachedInputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty)}}"
                }
                """);

            var actions = new List<string>
            {
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelSaveButton)}}",
                    "style": "positive",
                    "data": { "action": "save" }
                }
                """,
            };

            if (!isNew)
            {
                actions.Add($$"""
                    {
                        "type": "Action.Submit",
                        "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelResetButton)}}",
                        "data": { "action": "reset" }
                    }
                    """);
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [{{string.Join(",", bodyItems)}}],
                    "actions": [{{string.Join(",", actions)}}]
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

            var cfg = _services.Repository.GetProviderConfig(_providerId);

            if (string.Equals(action, "reset", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(_originalModelId))
            {
                var models = cfg.GetEffectiveModels().ToList();
                var target = models.FirstOrDefault(m => string.Equals(m.Id, _originalModelId, StringComparison.OrdinalIgnoreCase));
                if (target is not null)
                {
                    target.ClearUserOverrides();
                    cfg.Models = models;
                    cfg.SyncPresetsFromModels();
                    _services.Repository.SaveProviderConfig(cfg);
                    _services.InvalidateQuickAskMetadataCache();
                }

                _onModelUpdated(_originalModelId);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.EditModelResetToast(_originalModelId),
                    Result = CommandResult.KeepOpen(),
                });
            }

            var obj = JsonNode.Parse(inputs)?.AsObject();
            var isBuiltInReadOnly = !string.IsNullOrWhiteSpace(_originalModelId) &&
                                    _services.ModelCatalog.CurrentCatalog.IsCatalogModelForProvider(_providerId, _originalModelId);
            var modelId = isBuiltInReadOnly
                ? _originalModelId!
                : (obj?["modelId"]?.ToString()?.Trim() ?? _originalModelId ?? string.Empty);

            if (string.IsNullOrWhiteSpace(modelId))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.EditModelIdRequired,
                    Result = CommandResult.KeepOpen(),
                });
            }

            var rawCtx = obj?["contextWindow"]?.ToString()?.Trim();
            int? overrideCtx = null;
            if (!string.IsNullOrWhiteSpace(rawCtx))
            {
                overrideCtx = AiModelInfo.ParseNullableTokenCount(rawCtx, treatSmallIntAsK: true);
                if (!overrideCtx.HasValue)
                {
                    return CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.EditModelInvalidCtxToast,
                        Result = CommandResult.KeepOpen(),
                    });
                }
            }

            var rawMaxOut = obj?["maxOutputTokens"]?.ToString()?.Trim();
            int? overrideMaxOut = null;
            if (!string.IsNullOrWhiteSpace(rawMaxOut))
            {
                overrideMaxOut = AiModelInfo.ParseNullableTokenCount(rawMaxOut, treatSmallIntAsK: false);
                if (!overrideMaxOut.HasValue)
                {
                    return CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.EditModelInvalidMaxOutToast,
                        Result = CommandResult.KeepOpen(),
                    });
                }
            }

            var rawTemp = obj?["temperature"]?.ToString()?.Trim();
            double? overrideTemp = null;
            if (!string.IsNullOrWhiteSpace(rawTemp))
            {
                if (!double.TryParse(rawTemp, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedTemp) ||
                    double.IsNaN(parsedTemp) || double.IsInfinity(parsedTemp) || parsedTemp < 0.0 || parsedTemp > 2.0)
                {
                    return CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.EditModelInvalidTempToast,
                        Result = CommandResult.KeepOpen(),
                    });
                }

                overrideTemp = parsedTemp;
            }

            var displayName = obj?["displayName"]?.ToString()?.Trim();
            var overrideDisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName;
            var overrideEffort = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(obj?["reasoningEffort"]?.ToString());
            var overrideVision = ParseTriStateBool(obj?["supportsVision"]?.ToString());
            var overrideReasoning = ParseTriStateBool(obj?["supportsReasoning"]?.ToString());
            var overrideTools = ParseTriStateBool(obj?["supportsToolCalling"]?.ToString());
            var inputPrice = ModelPricingCatalog.ParseNullablePrice(obj?["inputPrice"]?.ToString());
            var outputPrice = ModelPricingCatalog.ParseNullablePrice(obj?["outputPrice"]?.ToString());
            var cachedPrice = ModelPricingCatalog.ParseNullablePrice(obj?["cachedPrice"]?.ToString());

            var modelsList = cfg.GetEffectiveModels().ToList();
            var lookupId = string.IsNullOrWhiteSpace(_originalModelId) ? modelId : _originalModelId;
            var existingIdx = modelsList.FindIndex(m => string.Equals(m.Id, lookupId, StringComparison.OrdinalIgnoreCase));
            var existing = existingIdx >= 0 ? modelsList[existingIdx] : null;
            var isCatalogModel = _services.ModelCatalog.CurrentCatalog.IsCatalogModelForProvider(_providerId, modelId);

            // Preserve existing Enabled state (new manually-added models start enabled; unenabled catalog models stay unenabled unless toggled)
            var previousResolved = string.IsNullOrWhiteSpace(_originalModelId)
                ? null
                : _services.ModelCatalog.ResolveModel(cfg, _originalModelId, _services.SettingsManager.GetSnapshot());

            var updated = new AiModelInfo
            {
                Id = modelId,
                DisplayName = overrideDisplayName,
                ContextWindowTokens = overrideCtx,
                MaxOutputTokens = overrideMaxOut,
                SupportsVision = overrideVision,
                SupportsReasoning = overrideReasoning,
                SupportsToolCalling = overrideTools,
                ReasoningEffort = overrideEffort,
                Temperature = overrideTemp,
                Enabled = existing?.Enabled ?? (previousResolved?.IsEnabled ?? true),
                InputPricePerMillionUsd = inputPrice,
                OutputPricePerMillionUsd = outputPrice,
                CachedInputPricePerMillionUsd = cachedPrice,
                IsUserAdded = existing?.IsUserAdded ?? !isCatalogModel,
                IsFromRemoteApi = existing?.IsFromRemoteApi ?? false,
                ApiDisplayName = existing?.ApiDisplayName,
                ApiContextWindowTokens = existing?.ApiContextWindowTokens,
                ApiMaxOutputTokens = existing?.ApiMaxOutputTokens,
                ApiSupportsVision = existing?.ApiSupportsVision,
                ApiSupportsReasoning = existing?.ApiSupportsReasoning,
                ApiSupportsToolCalling = existing?.ApiSupportsToolCalling,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            };

            if (existingIdx >= 0)
            {
                modelsList[existingIdx] = updated;
                if (string.Equals(cfg.DefaultModel, lookupId, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.DefaultModel = modelId;
                }
            }
            else
            {
                modelsList.Insert(0, updated);
            }

            cfg.Models = modelsList;
            cfg.SyncPresetsFromModels();
            _services.Repository.SaveProviderConfig(cfg);
            _services.InvalidateQuickAskMetadataCache();

            var resolvedAfter = _services.ModelCatalog.ResolveModel(cfg, modelId, _services.SettingsManager.GetSnapshot());
            _onModelUpdated(modelId);

            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.EditModelSavedToast(resolvedAfter.DisplayName.Value, resolvedAfter.ContextBadge),
                Result = CommandResult.KeepOpen(),
            });
        }

        private static string BuildTriStateCapabilityChoice(
            string id,
            string label,
            bool? currentOverride,
            ResolvedValue<bool>? smartDefault)
        {
            var autoTitle = smartDefault.HasValue
                ? UiStrings.EditModelCapAutoKnown(smartDefault.Value.Value, ModelCatalogDisplayHelpers.GetSourceLabel(smartDefault.Value.Source))
                : UiStrings.EditModelCapAutoFallback;

            var value = currentOverride switch
            {
                true => "true",
                false => "false",
                null => "auto",
            };

            return $$"""
                {
                    "type": "Input.ChoiceSet",
                    "id": "{{id}}",
                    "label": "{{AdaptiveCardHelpers.EscapeJsonString(label)}}",
                    "style": "compact",
                    "value": "{{value}}",
                    "choices": [
                        { "title": "{{AdaptiveCardHelpers.EscapeJsonString(autoTitle)}}", "value": "auto" },
                        { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelCapOverrideOn)}}", "value": "true" },
                        { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditModelCapOverrideOff)}}", "value": "false" }
                    ]
                }
                """;
        }

        private static string FormatPricePlaceholder(
            ResolvedValue<ModelPricing?>? smartPrice,
            Func<ModelPricing, double?> selector,
            string example)
        {
            if (smartPrice.HasValue && smartPrice.Value.Value is { } pricing)
            {
                var val = selector(pricing);
                if (val.HasValue)
                {
                    return UiStrings.EditModelPricePlaceholderAuto(val.Value.ToString("0.####", CultureInfo.InvariantCulture), ModelCatalogDisplayHelpers.GetSourceLabel(smartPrice.Value.Source));
                }
            }

            return UiStrings.EditModelPricePlaceholderNone(example);
        }

        private static bool? ParseTriStateBool(string? raw)
        {
            if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return null;
        }
    }
}
