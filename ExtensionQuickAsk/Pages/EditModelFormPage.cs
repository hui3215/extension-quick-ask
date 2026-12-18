using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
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
    private readonly MarkdownContent _headerBanner;
    private EditModelForm _form;

    public EditModelFormPage(AppServices services, string providerId, string? originalModelId, Action? onSaved = null)
    {
        _services = services;
        _providerId = providerId;
        _modelId = string.IsNullOrWhiteSpace(originalModelId) ? null : originalModelId.Trim();
        _onSaved = onSaved;

        var isNew = _modelId is null;
        Id = isNew ? $"quickask.model.add.{providerId}" : $"quickask.model.edit.{providerId}.{_modelId}";
        Name = isNew ? "手动添加模型" : $"配置模型 {_modelId}";
        Title = isNew ? "添加自定义模型" : $"模型配置 · {_modelId}";
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;

        _headerBanner = new MarkdownContent(BuildHeaderMarkdown());
        _form = new EditModelForm(_services, _providerId, _modelId, OnModelUpdated);
    }

    public override IContent[] GetContent() => [_headerBanner, _form];

    private void OnModelUpdated(string savedModelId)
    {
        _modelId = savedModelId;
        Title = $"模型配置 · {savedModelId}";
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
            return $"### 添加自定义模型 · {cfg.DisplayName}\n\n留空或选择「自动」的字段将跟随智能默认（模型目录 v{catalogVer} 与推断规则）。";
        }

        var resolved = _services.ModelCatalog.ResolveModel(cfg, _modelId, _services.SettingsManager.GetSnapshot());
        var origin = resolved.IsBuiltInCatalogModel
            ? "内置目录模型（ID 只读）"
            : (resolved.IsFromRemoteApi ? "远程接口拉取" : "用户手动添加");
        var overrideSummary = resolved.HasAnyUserOverride ? "已配置用户覆盖项" : "全部参数跟随智能默认";
        var deprecatedLine = resolved.IsDeprecated
            ? $"\n\n> **已弃用提醒**：{(string.IsNullOrWhiteSpace(resolved.DeprecatedNote) ? "该模型已被厂商标记为弃用。" : resolved.DeprecatedNote)}"
            : string.Empty;

        return $"### {resolved.DisplayName.Value}\n\n- **服务商**：{cfg.DisplayName} · **来源**：{origin}\n- **当前模式**：{overrideSummary} · 目录版本：`v{catalogVer}`{deprecatedLine}";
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
                        "text": "模型 ID：{{AdaptiveCardHelpers.EscapeJsonString(resolved!.Id)}}（内置目录模型，不可修改）",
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
                        "label": "模型 ID",
                        "placeholder": "例如：gpt-6.2-sol / claude-sonnet-5-5 / qwen2.5-coder:7b",
                        "value": "{{AdaptiveCardHelpers.EscapeJsonString(originalModelId ?? string.Empty)}}",
                        "isRequired": true,
                        "errorMessage": "模型 ID 不能为空"
                    }
                    """);
            }

            // 2. Display Name
            var displayNamePlaceholder = resolved is not null
                ? $"自动 · {resolved.SmartDefaultDisplayName.Value}（{ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultDisplayName.Source)}）"
                : "自动 · 跟随模型 ID 或目录名称";
            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "displayName",
                    "label": "显示名称（留空跟随智能默认）",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(displayNamePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.DisplayName ?? string.Empty)}}"
                }
                """);

            // 3. Context Window
            var ctxPlaceholder = resolved is not null
                ? $"自动 · {AiModelInfo.FormatTokensBadge(resolved.SmartDefaultContextWindowTokens.Value)}（{ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultContextWindowTokens.Source)}）"
                : "自动 · 支持 128K / 200K / 1M 写法";
            var ctxValue = userOverride?.ContextWindowTokens is > 0
                ? AiModelInfo.FormatTokensBadge(userOverride.ContextWindowTokens.Value)
                : string.Empty;
            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "contextWindow",
                    "label": "上下文窗口（支持 128K / 1M，留空跟随智能默认）",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(ctxPlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(ctxValue)}}"
                }
                """);

            // 4. Max Output Tokens
            var maxOutPlaceholder = resolved is not null
                ? $"自动 · {AiModelInfo.FormatTokensBadge(resolved.SmartDefaultMaxOutputTokens.Value)}（{ModelCatalogDisplayHelpers.GetSourceLabel(resolved.SmartDefaultMaxOutputTokens.Source)}）"
                : "自动 · 按目录或上下文比例智能估算";
            var maxOutValue = userOverride?.MaxOutputTokens is > 0
                ? AiModelInfo.FormatTokensBadge(userOverride.MaxOutputTokens.Value)
                : string.Empty;
            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "maxOutputTokens",
                    "label": "最大输出 Token（支持 8K / 64K / 128K，留空跟随智能默认）",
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
                    $$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString($"自动（智能默认：{smartLevelLabel} · {smartLevelSrc}）")}}", "value": "auto" }""",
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
                        "label": "推理等级（{{AdaptiveCardHelpers.EscapeJsonString(ModelCatalogDisplayHelpers.GetStrategyLabel(resolved.ReasoningStrategy))}}）",
                        "style": "compact",
                        "value": "{{AdaptiveCardHelpers.EscapeJsonString(selectedEffort)}}",
                        "choices": [{{string.Join(",", choices)}}]
                    }
                    """);
            }

            // 6. Temperature (hidden for reasoning models that do not support temperature)
            if (resolved is null || resolved.SupportsTemperature.Value)
            {
                var tempPlaceholder = $"自动 · {global.Temperature.ToString("0.##", CultureInfo.InvariantCulture)}（全局默认）";
                var tempValue = userOverride?.Temperature.HasValue == true
                    ? userOverride.Temperature.Value.ToString("0.##", CultureInfo.InvariantCulture)
                    : string.Empty;
                bodyItems.Add($$"""
                    {
                        "type": "Input.Text",
                        "id": "temperature",
                        "label": "采样温度（可选，0.0 ~ 2.0，留空跟随全局默认）",
                        "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(tempPlaceholder)}}",
                        "value": "{{AdaptiveCardHelpers.EscapeJsonString(tempValue)}}"
                    }
                    """);
            }
            else
            {
                bodyItems.Add("""
                    {
                        "type": "TextBlock",
                        "text": "采样温度：该模型不支持自定义温度参数，发送请求时自动省略。",
                        "isSubtle": true,
                        "size": "Small",
                        "wrap": true
                    }
                    """);
            }

            // 7. Capability Switches (3-state ChoiceSet so unedited fields remain null / smart default)
            bodyItems.Add(BuildTriStateCapabilityChoice(
                id: "supportsVision",
                label: "视觉能力（图片与多模态理解）",
                currentOverride: userOverride?.SupportsVision,
                smartDefault: resolved?.SmartDefaultSupportsVision));

            bodyItems.Add(BuildTriStateCapabilityChoice(
                id: "supportsReasoning",
                label: "深度推理能力（思考过程与推理参数）",
                currentOverride: userOverride?.SupportsReasoning,
                smartDefault: resolved?.SmartDefaultSupportsReasoning));

            bodyItems.Add(BuildTriStateCapabilityChoice(
                id: "supportsToolCalling",
                label: "工具调用能力（Function Calling）",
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
                    "label": "输入参考单价（USD / 1M Tokens，留空跟随智能默认）",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(inPricePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.InputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty)}}"
                }
                """);

            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "outputPrice",
                    "label": "输出参考单价（USD / 1M Tokens，留空跟随智能默认）",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(outPricePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.OutputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty)}}"
                }
                """);

            bodyItems.Add($$"""
                {
                    "type": "Input.Text",
                    "id": "cachedPrice",
                    "label": "缓存读取参考单价（USD / 1M Tokens，留空跟随智能默认）",
                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(cachePricePlaceholder)}}",
                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(userOverride?.CachedInputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty)}}"
                }
                """);

            var actions = new List<string>
            {
                """
                {
                    "type": "Action.Submit",
                    "title": "保存",
                    "style": "positive",
                    "data": { "action": "save" }
                }
                """,
            };

            if (!isNew)
            {
                actions.Add("""
                    {
                        "type": "Action.Submit",
                        "title": "恢复为智能默认",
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
                    Message = $"已将 {_originalModelId} 恢复为智能默认",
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
                    Message = "模型 ID 不能为空",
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
                        Message = "上下文窗口格式无效，请输入如 128K、200K、1M 或正整数",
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
                        Message = "最大输出 Token 格式无效，请输入如 8K、64K 或正整数",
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
                        Message = "采样温度须在 0.0 至 2.0 之间",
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
                Message = $"已保存模型 {resolvedAfter.DisplayName.Value}（{resolvedAfter.ContextBadge}）",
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
                ? $"自动（智能默认：{(smartDefault.Value.Value ? "支持" : "不支持")} · {ModelCatalogDisplayHelpers.GetSourceLabel(smartDefault.Value.Source)}）"
                : "自动（跟随目录或推断规则）";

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
                        { "title": "开启（用户覆盖）", "value": "true" },
                        { "title": "关闭（用户覆盖）", "value": "false" }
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
                    return $"自动 · ${val.Value.ToString("0.####", CultureInfo.InvariantCulture)}（{ModelCatalogDisplayHelpers.GetSourceLabel(smartPrice.Value.Source)}）";
                }
            }

            return $"自动 · 暂无目录单价，例如 {example}";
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
