using System;
using System.Globalization;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditTodoFormPage : ContentPage
{
    private readonly EditTodoForm _form;

    public EditTodoFormPage(
        AppServices services,
        TodoItem? existingTodo,
        ParsedTodoInput? initialDraft = null,
        Action? onSaved = null)
    {
        var isNew = existingTodo is null;
        Id = isNew ? $"quickask.todo.new.{Guid.NewGuid():N}" : $"quickask.todo.edit.{existingTodo!.Id}";
        Name = isNew ? "新建待办事项" : $"编辑待办 · {IconCatalog.FormatShortTitle(existingTodo!.Title, 16)}";
        Title = isNew ? "新建待办事项 · Todo" : $"编辑待办 · {IconCatalog.FormatShortTitle(existingTodo!.Title, 18)}";
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;
        AccentColor = IconCatalog.TodoAccent;

        _form = new EditTodoForm(services, existingTodo, initialDraft, onSaved);
    }

    public override IContent[] GetContent() => [_form];

    private sealed partial class EditTodoForm : FormContent
    {
        private readonly AppServices _services;
        private readonly TodoItem? _existing;
        private readonly Action? _onSaved;

        public EditTodoForm(
            AppServices services,
            TodoItem? existing,
            ParsedTodoInput? initialDraft,
            Action? onSaved)
        {
            _services = services;
            _existing = existing;
            _onSaved = onSaved;

            var titleVal = existing?.Title ?? initialDraft?.Title ?? string.Empty;
            var notesVal = existing?.Notes ?? string.Empty;
            var priorityVal = ((int)(existing?.Priority ?? initialDraft?.Priority ?? TodoPriority.Medium)).ToString(CultureInfo.InvariantCulture);
            var statusVal = ((int)(existing?.Status ?? TodoStatus.Pending)).ToString(CultureInfo.InvariantCulture);
            var categoryVal = existing?.Category ?? initialDraft?.Category ?? string.Empty;
            var dueVal = TodoQuickInputParser.FormatEditableDateTime(existing?.DueAtUtc ?? initialDraft?.DueAtUtc);
            var remindVal = TodoQuickInputParser.FormatEditableDateTime(existing?.RemindAtUtc ?? initialDraft?.RemindAtUtc);

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "title",
                            "label": "待办标题",
                            "placeholder": "例如：修复登录接口超时问题",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(titleVal)}}",
                            "isRequired": true,
                            "errorMessage": "待办标题不能为空"
                        },
                        {
                            "type": "Input.Text",
                            "id": "notes",
                            "label": "备注 / AI 拆解步骤（支持 Markdown，可选）",
                            "placeholder": "输入补充背景、链接或分步 Checklist…",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(notesVal)}}"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "priority",
                            "label": "优先级",
                            "style": "compact",
                            "value": "{{priorityVal}}",
                            "choices": [
                                { "title": "紧急（Urgent）", "value": "3" },
                                { "title": "高优（High）", "value": "2" },
                                { "title": "中优（Medium）", "value": "1" },
                                { "title": "低优（Low）", "value": "0" }
                            ]
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "status",
                            "label": "状态",
                            "style": "compact",
                            "value": "{{statusVal}}",
                            "choices": [
                                { "title": "待办（Pending）", "value": "0" },
                                { "title": "进行中（In Progress）", "value": "1" },
                                { "title": "已完成（Completed）", "value": "2" }
                            ]
                        },
                        {
                            "type": "Input.Text",
                            "id": "category",
                            "label": "分类标签（可选，不带 #）",
                            "placeholder": "例如：工作 / 学习 / 项目名",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(categoryVal)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "dueDate",
                            "label": "截止时间（可选）",
                            "placeholder": "支持 今天 / 明天 14:00 / 2026-12-20 / 12-20 18:00",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(dueVal)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "remindAt",
                            "label": "本地桌面提醒时间（可选）",
                            "placeholder": "留空则不单独提醒，支持 明天 09:30 / 2026-12-20 14:00",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(remindVal)}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "保存待办",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var title = obj?["title"]?.ToString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(title))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "待办标题不能为空",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var notes = obj?["notes"]?.ToString()?.Trim() ?? string.Empty;
            var priority = int.TryParse(obj?["priority"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pInt)
                ? (TodoPriority)Math.Clamp(pInt, 0, 3)
                : TodoPriority.Medium;
            var status = int.TryParse(obj?["status"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sInt)
                ? (TodoStatus)Math.Clamp(sInt, 0, 3)
                : TodoStatus.Pending;
            var category = obj?["category"]?.ToString()?.Trim().TrimStart('#');
            var dueRaw = obj?["dueDate"]?.ToString()?.Trim();
            var remindRaw = obj?["remindAt"]?.ToString()?.Trim();

            if (!TodoQuickInputParser.TryParseFormDateTime(dueRaw, defaultEndOfDay: true, nowLocal: null, out var dueUtc))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"截止时间格式无法识别：{dueRaw}（示例：明天 14:00 或 2026-12-20）",
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (!TodoQuickInputParser.TryParseFormDateTime(remindRaw, defaultEndOfDay: false, nowLocal: null, out var remindUtc))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"提醒时间格式无法识别：{remindRaw}（示例：明天 09:30 或 2026-12-20 14:00）",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var todo = new TodoItem
            {
                Id = _existing?.Id ?? Guid.NewGuid().ToString("N"),
                Title = title,
                Notes = notes,
                Priority = priority,
                Status = status,
                Category = string.IsNullOrWhiteSpace(category) ? null : category,
                DueAtUtc = dueUtc,
                RemindAtUtc = remindUtc,
                IsReminded = _existing?.IsReminded ?? false,
                SourceSessionId = _existing?.SourceSessionId,
                SourceMessageId = _existing?.SourceMessageId,
                CreatedAtUtc = _existing?.CreatedAtUtc ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                CompletedAtUtc = _existing?.CompletedAtUtc,
            };

            _services.Repository.SaveTodo(todo);
            _services.TaskManager.NotifyTodosChanged();
            _onSaved?.Invoke();

            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已保存待办「{IconCatalog.FormatShortTitle(todo.Title, 18)}」",
                Result = CommandResult.GoBack(),
            });
        }
    }
}
