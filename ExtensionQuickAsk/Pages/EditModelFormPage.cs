using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditModelFormPage : ContentPage
{
    private readonly EditModelForm _form;

    public EditModelFormPage(AppServices services, string providerId, string? originalModelId, Action? onSaved = null)
    {
        var isNew = string.IsNullOrWhiteSpace(originalModelId);
        Id = isNew ? $"quickask.model.add.{providerId}" : $"quickask.model.edit.{providerId}.{originalModelId}";
        Name = isNew ? "手动添加模型" : $"编辑模型 {originalModelId}";
        Title = isNew ? "添加自定义模型" : $"编辑模型 · {originalModelId}";
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;

        _form = new EditModelForm(services, providerId, originalModelId, onSaved);
    }

    public override IContent[] GetContent() => [_form];

    private sealed partial class EditModelForm : FormContent
    {
        private readonly AppServices _services;
        private readonly string _providerId;
        private readonly string? _originalModelId;
        private readonly Action? _onSaved;

        public EditModelForm(AppServices services, string providerId, string? originalModelId, Action? onSaved)
        {
            _services = services;
            _providerId = providerId;
            _originalModelId = originalModelId;
            _onSaved = onSaved;

            var cfg = _services.Repository.GetProviderConfig(_providerId);
            var existing = string.IsNullOrWhiteSpace(originalModelId)
                ? null
                : cfg.GetEffectiveModels().FirstOrDefault(m => string.Equals(m.Id, originalModelId, StringComparison.OrdinalIgnoreCase));

            var modelIdVal = existing?.Id ?? string.Empty;
            var ctxVal = existing?.FormatContextBadge() ?? "128K";
            var visionVal = existing?.SupportsVision == true ? "true" : "false";
            var reasoningVal = existing?.SupportsReasoning == true ? "true" : "false";
            var enabledVal = existing is null || existing.Enabled ? "true" : "false";
            var inputPriceVal = existing?.InputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty;
            var outputPriceVal = existing?.OutputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty;
            var cachedPriceVal = existing?.CachedInputPricePerMillionUsd?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty;

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "modelId",
                            "label": "模型 ID",
                            "placeholder": "例如：GLM-5.4 / gpt-4.1 / claude-sonnet-4-6",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(modelIdVal)}}",
                            "isRequired": true,
                            "errorMessage": "模型 ID 不能为空"
                        },
                        {
                            "type": "Input.Text",
                            "id": "contextWindow",
                            "label": "上下文窗口大小",
                            "placeholder": "例如：128K / 200K / 500K / 1M",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(ctxVal)}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "supportsVision",
                            "title": "支持视觉（图片与多模态理解）",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{visionVal}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "supportsReasoning",
                            "title": "支持深度推理（思考过程输出）",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{reasoningVal}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "enabled",
                            "title": "在模型选择器中启用此模型",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{enabledVal}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "inputPrice",
                            "label": "输入参考单价（USD / 1M Tokens，可选）",
                            "placeholder": "留空使用内置参考价，例如：0.40",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(inputPriceVal)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "outputPrice",
                            "label": "输出参考单价（USD / 1M Tokens，可选）",
                            "placeholder": "留空使用内置参考价，例如：1.60",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(outputPriceVal)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "cachedPrice",
                            "label": "缓存读取参考单价（USD / 1M Tokens，可选）",
                            "placeholder": "留空使用内置参考价，例如：0.10",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cachedPriceVal)}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "保存模型配置",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var modelId = obj?["modelId"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(modelId))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "模型 ID 不能为空",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var ctxTokens = AiModelInfo.ParseContextWindowText(obj?["contextWindow"]?.ToString(), 128_000);
            var vision = string.Equals(obj?["supportsVision"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            var reasoning = string.Equals(obj?["supportsReasoning"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            var enabled = !string.Equals(obj?["enabled"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
            var inputPrice = ModelPricingCatalog.ParseNullablePrice(obj?["inputPrice"]?.ToString());
            var outputPrice = ModelPricingCatalog.ParseNullablePrice(obj?["outputPrice"]?.ToString());
            var cachedPrice = ModelPricingCatalog.ParseNullablePrice(obj?["cachedPrice"]?.ToString());

            var cfg = _services.Repository.GetProviderConfig(_providerId);
            var models = cfg.GetEffectiveModels().ToList();

            var lookupId = string.IsNullOrWhiteSpace(_originalModelId) ? modelId : _originalModelId;
            var idx = models.FindIndex(m => string.Equals(m.Id, lookupId, StringComparison.OrdinalIgnoreCase));
            var updated = new AiModelInfo
            {
                Id = modelId,
                ContextWindowTokens = ctxTokens,
                SupportsVision = vision,
                SupportsReasoning = reasoning,
                Enabled = enabled,
                InputPricePerMillionUsd = inputPrice,
                OutputPricePerMillionUsd = outputPrice,
                CachedInputPricePerMillionUsd = cachedPrice,
            };

            if (idx >= 0)
            {
                models[idx] = updated;
                if (string.Equals(cfg.DefaultModel, lookupId, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.DefaultModel = modelId;
                }
            }
            else
            {
                models.Insert(0, updated);
            }

            cfg.Models = models;
            cfg.SyncPresetsFromModels();
            _services.Repository.SaveProviderConfig(cfg);
            _onSaved?.Invoke();

            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已保存模型 {modelId}（{updated.FormatContextBadge()}）",
                Result = CommandResult.GoBack(),
            });
        }
    }
}
