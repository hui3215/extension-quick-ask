using System;
using System.Globalization;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditTodoFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly TodoItem? _existingTodo;
    private readonly ParsedTodoInput? _initialDraft;
    private readonly Action? _onSaved;

    public EditTodoFormPage(
        AppServices services,
        TodoItem? existingTodo,
        ParsedTodoInput? initialDraft = null,
        Action? onSaved = null)
    {
        _services = services;
        _existingTodo = existingTodo;
        _initialDraft = initialDraft;
        _onSaved = onSaved;

        var isNew = existingTodo is null;
        Id = isNew ? $"quickask.todo.new.{Guid.NewGuid():N}" : $"quickask.todo.edit.{existingTodo!.Id}";
        Name = isNew ? UiStrings.EditTodoNewName : UiStrings.EditTodoEditTitle(IconCatalog.FormatShortTitle(existingTodo!.Title, 16));
        Title = isNew ? UiStrings.EditTodoNewTitle : UiStrings.EditTodoEditTitle(IconCatalog.FormatShortTitle(existingTodo!.Title, 18));
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;
        AccentColor = IconCatalog.TodoAccent;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var latest = _existingTodo is not null
            ? _services.Repository.GetTodo(_existingTodo.Id) ?? _existingTodo
            : null;
        return [new EditTodoForm(_services, latest, _initialDraft, _onSaved)];
    }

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
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoTitleLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoTitlePlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(titleVal)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoTitleRequired)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "notes",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoNotesLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoNotesPlaceholder)}}",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(notesVal)}}"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "priority",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoPriorityLabel)}}",
                            "style": "compact",
                            "value": "{{priorityVal}}",
                            "choices": [
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetPriorityDisplayName(TodoPriority.Urgent))}}", "value": "3" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetPriorityDisplayName(TodoPriority.High))}}", "value": "2" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetPriorityDisplayName(TodoPriority.Medium))}}", "value": "1" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetPriorityDisplayName(TodoPriority.Low))}}", "value": "0" }
                            ]
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "status",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoStatusLabel)}}",
                            "style": "compact",
                            "value": "{{statusVal}}",
                            "choices": [
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetStatusDisplayName(TodoStatus.Pending))}}", "value": "0" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetStatusDisplayName(TodoStatus.InProgress))}}", "value": "1" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(TodoMetadata.GetStatusDisplayName(TodoStatus.Completed))}}", "value": "2" }
                            ]
                        },
                        {
                            "type": "Input.Text",
                            "id": "category",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoCategoryLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoCategoryPlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(categoryVal)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "dueDate",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoDueLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoDuePlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(dueVal)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "remindAt",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoRemindLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoRemindPlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(remindVal)}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditTodoSubmit)}}",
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
                    Message = UiStrings.EditTodoTitleRequired,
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
                    Message = UiStrings.EditTodoInvalidDue(dueRaw),
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (!TodoQuickInputParser.TryParseFormDateTime(remindRaw, defaultEndOfDay: false, nowLocal: null, out var remindUtc))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.EditTodoInvalidRemind(remindRaw),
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
                Message = UiStrings.EditTodoSavedToast(IconCatalog.FormatShortTitle(todo.Title, 18)),
                Result = CommandResult.GoBack(),
            });
        }
    }
}
