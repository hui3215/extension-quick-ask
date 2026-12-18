using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditPromptTemplateFormPage : ContentPage
{
    private readonly EditPromptTemplateForm _form;

    public EditPromptTemplateFormPage(AppServices services, PromptTemplate? existingTemplate, Action? onSaved = null)
    {
        var isNew = existingTemplate is null;
        Id = isNew ? $"quickask.template.new.{Guid.NewGuid():N}" : $"quickask.template.edit.{existingTemplate!.Id}";
        Name = isNew ? "新增快捷模板" : $"编辑模板 {existingTemplate!.Command}";
        Title = isNew ? "新增快捷提示词模板" : $"编辑模板 · {existingTemplate!.Command}";
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;

        _form = new EditPromptTemplateForm(services, existingTemplate, onSaved);
    }

    public override IContent[] GetContent() => [_form];

    private sealed partial class EditPromptTemplateForm : FormContent
    {
        private readonly AppServices _services;
        private readonly PromptTemplate? _existing;
        private readonly Action? _onSaved;

        public EditPromptTemplateForm(AppServices services, PromptTemplate? existing, Action? onSaved)
        {
            _services = services;
            _existing = existing;
            _onSaved = onSaved;

            var modelChoices = new List<string>
            {
                """{ "title": "跟随当前默认模型", "value": "" }""",
            };

            var defaultBinding = string.Empty;
            if (!string.IsNullOrWhiteSpace(existing?.DefaultProviderId) && !string.IsNullOrWhiteSpace(existing?.DefaultModel))
            {
                defaultBinding = $"{existing.DefaultProviderId}||{existing.DefaultModel}";
            }

            var globalSnap = services.SettingsManager.GetSnapshot();
            foreach (var cfg in services.Repository.GetAllProviderConfigs().Where(c => c.Enabled))
            {
                foreach (var m in cfg.GetResolvedEnabledModels(services.ModelCatalog, globalSnap).Take(8))
                {
                    var val = $"{cfg.ProviderId}||{m.Id}";
                    var label = $"{cfg.GetShortDisplayTag()} · {m.DisplayName.Value}";
                    modelChoices.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(label)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(val)}}" }""");
                }
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "command",
                            "label": "斜杠指令（例如 /pr /sql /commit）",
                            "placeholder": "/commit",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.Command ?? string.Empty)}}",
                            "isRequired": true,
                            "errorMessage": "斜杠指令不能为空"
                        },
                        {
                            "type": "Input.Text",
                            "id": "title",
                            "label": "模板名称",
                            "placeholder": "例如：生成 Conventional Commit 信息",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.Title ?? string.Empty)}}",
                            "isRequired": true,
                            "errorMessage": "模板名称不能为空"
                        },
                        {
                            "type": "Input.Text",
                            "id": "subtitle",
                            "label": "简短说明（可选）",
                            "placeholder": "在启动台与补全列表中展示的一句话描述",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.Subtitle ?? string.Empty)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "systemPrompt",
                            "label": "System Prompt（角色与输出规范）",
                            "placeholder": "输入发给模型的系统提示词…",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(existing?.SystemPrompt ?? string.Empty)}}"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "modelBinding",
                            "label": "绑定专属模型（可选）",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(defaultBinding)}}",
                            "choices": [
                                {{string.Join(",\n", modelChoices)}}
                            ]
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "默认自动附带当前剪贴板内容",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(existing?.AttachClipboard == true ? "true" : "false")}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "保存模板",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var rawCmd = obj?["command"]?.ToString()?.Trim() ?? string.Empty;
            var title = obj?["title"]?.ToString()?.Trim() ?? string.Empty;
            var subtitle = obj?["subtitle"]?.ToString()?.Trim() ?? string.Empty;
            var sysPrompt = obj?["systemPrompt"]?.ToString()?.Trim() ?? string.Empty;
            var binding = obj?["modelBinding"]?.ToString()?.Trim() ?? string.Empty;
            var attachClip = string.Equals(obj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(rawCmd) || string.IsNullOrWhiteSpace(title))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "斜杠指令与模板名称均不能为空",
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (rawCmd.Contains(' ', StringComparison.Ordinal))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "斜杠指令不能包含空格（示例：/pr 或 /commit）",
                    Result = CommandResult.KeepOpen(),
                });
            }

            string? providerId = null;
            string? model = null;
            if (!string.IsNullOrWhiteSpace(binding))
            {
                var parts = binding.Split("||", StringSplitOptions.None);
                if (parts.Length == 2)
                {
                    providerId = parts[0];
                    model = parts[1];
                }
            }

            var template = new PromptTemplate
            {
                Id = _existing?.Id ?? $"custom.{Guid.NewGuid():N}",
                Command = rawCmd.StartsWith('/') ? rawCmd.ToLowerInvariant() : "/" + rawCmd.ToLowerInvariant(),
                Title = title,
                Subtitle = subtitle,
                SystemPrompt = sysPrompt,
                DefaultProviderId = providerId,
                DefaultModel = model,
                AttachClipboard = attachClip,
                IsBuiltIn = _existing?.IsBuiltIn ?? false,
                SortOrder = _existing?.SortOrder ?? 100,
            };

            try
            {
                _services.Repository.SavePromptTemplate(template);
                _services.InvalidateQuickAskMetadataCache();
            }
            catch (Exception ex)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"保存模板失败（指令可能重复）：{ex.Message}",
                    Result = CommandResult.KeepOpen(),
                });
            }

            _onSaved?.Invoke();
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已保存快捷模板 {template.Command} · {template.Title}",
                Result = CommandResult.GoBack(),
            });
        }
    }
}
