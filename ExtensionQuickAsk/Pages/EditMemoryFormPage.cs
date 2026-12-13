using System;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditMemoryFormPage : ContentPage
{
    private readonly EditMemoryForm _form;

    public EditMemoryFormPage(
        AppServices services,
        UserMemory? existingMemory,
        string? initialDraftContent = null,
        Action? onSaved = null)
    {
        var isNew = existingMemory is null;
        Id = isNew ? $"quickask.memory.new.{Guid.NewGuid():N}" : $"quickask.memory.edit.{existingMemory!.Id}";
        Name = isNew ? "新建长期记忆" : $"编辑记忆 · {IconCatalog.FormatShortTitle(existingMemory!.Title, 16)}";
        Title = isNew ? "新建长期记忆" : $"编辑记忆 · {IconCatalog.FormatShortTitle(existingMemory!.Title, 18)}";
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;
        AccentColor = IconCatalog.MemoryAccent;

        _form = new EditMemoryForm(services, existingMemory, initialDraftContent, onSaved);
    }

    public override IContent[] GetContent() => [_form];

    private sealed partial class EditMemoryForm : FormContent
    {
        private readonly AppServices _services;
        private readonly UserMemory? _existing;
        private readonly Action? _onSaved;

        public EditMemoryForm(
            AppServices services,
            UserMemory? existing,
            string? initialDraftContent,
            Action? onSaved)
        {
            _services = services;
            _existing = existing;
            _onSaved = onSaved;

            var draftContent = existing?.Content ?? initialDraftContent?.Trim() ?? string.Empty;
            var draftTitle = existing?.Title ?? (string.IsNullOrWhiteSpace(draftContent) ? string.Empty : UserMemory.DeriveShortTitle(draftContent));
            var categoryVal = MemoryCategories.Normalize(existing?.Category);
            var keywordsVal = existing?.Keywords ?? string.Empty;
            var pinnedVal = existing?.IsPinned == true ? "true" : "false";
            var enabledVal = existing is null || existing.IsEnabled ? "true" : "false";

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "title",
                            "label": "简短主题（可选，留空自动提炼）",
                            "placeholder": "例如：主力技术栈 / 回复风格偏好",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftTitle)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "content",
                            "label": "记忆正文（精炼事实、偏好或约束）",
                            "placeholder": "例如：我主要使用 C#、.NET 10 与 PowerToys CmdPal，请直接给出可运行代码…",
                            "isMultiline": true,
                            "isRequired": true,
                            "errorMessage": "记忆正文不能为空",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftContent)}}"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "category",
                            "label": "分类",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(categoryVal)}}",
                            "choices": [
                                { "title": "偏好（Preference）", "value": "preference" },
                                { "title": "个人背景（Profile）", "value": "profile" },
                                { "title": "项目与技术栈（Project）", "value": "project" },
                                { "title": "长期约束（Rule）", "value": "rule" },
                                { "title": "事实笔记（Fact）", "value": "fact" }
                            ]
                        },
                        {
                            "type": "Input.Text",
                            "id": "keywords",
                            "label": "检索关键词（可选，逗号分隔）",
                            "placeholder": "例如：csharp, dotnet, fluent, sqlite",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(keywordsVal)}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "isPinned",
                            "title": "常驻必注入（置顶，所有开启记忆的会话均优先携带）",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{pinnedVal}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "isEnabled",
                            "title": "启用此条记忆",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{enabledVal}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "保存记忆",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var content = obj?["content"]?.ToString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(content))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "记忆正文不能为空",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var rawTitle = obj?["title"]?.ToString()?.Trim();
            var title = string.IsNullOrWhiteSpace(rawTitle) ? UserMemory.DeriveShortTitle(content) : rawTitle;
            var category = MemoryCategories.Normalize(obj?["category"]?.ToString());
            var keywords = obj?["keywords"]?.ToString()?.Trim() ?? string.Empty;
            var isPinned = string.Equals(obj?["isPinned"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            var isEnabled = !string.Equals(obj?["isEnabled"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);

            var memory = new UserMemory
            {
                Id = _existing?.Id ?? Guid.NewGuid().ToString("N"),
                Title = title,
                Content = content,
                Category = category,
                Keywords = keywords,
                IsPinned = isPinned,
                IsEnabled = isEnabled,
                SourceSessionId = _existing?.SourceSessionId,
                UseCount = _existing?.UseCount ?? 0,
                LastUsedAtUtc = _existing?.LastUsedAtUtc,
                CreatedAtUtc = _existing?.CreatedAtUtc ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };

            _services.Repository.SaveMemory(memory);
            _services.TaskManager.NotifyMemoriesChanged();
            _onSaved?.Invoke();

            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已保存长期记忆「{IconCatalog.FormatShortTitle(memory.Title, 18)}」",
                Result = CommandResult.GoBack(),
            });
        }
    }
}
