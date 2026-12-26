using System;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class EditMemoryFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly UserMemory? _existingMemory;
    private readonly string? _initialDraftContent;
    private readonly Action? _onSaved;

    public EditMemoryFormPage(
        AppServices services,
        UserMemory? existingMemory,
        string? initialDraftContent = null,
        Action? onSaved = null)
    {
        _services = services;
        _existingMemory = existingMemory;
        _initialDraftContent = initialDraftContent;
        _onSaved = onSaved;

        var isNew = existingMemory is null;
        Id = isNew ? $"quickask.memory.new.{Guid.NewGuid():N}" : $"quickask.memory.edit.{existingMemory!.Id}";
        Name = isNew ? UiStrings.EditMemoryNewTitle : UiStrings.EditMemoryEditTitle(IconCatalog.FormatShortTitle(existingMemory!.Title, 16));
        Title = isNew ? UiStrings.EditMemoryNewTitle : UiStrings.EditMemoryEditTitle(IconCatalog.FormatShortTitle(existingMemory!.Title, 18));
        Icon = isNew ? IconCatalog.NewSession : IconCatalog.Edit;
        AccentColor = IconCatalog.MemoryAccent;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var latest = _existingMemory is not null
            ? _services.Repository.GetMemory(_existingMemory.Id) ?? _existingMemory
            : null;
        return [new EditMemoryForm(_services, latest, _initialDraftContent, _onSaved)];
    }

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
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryTitleLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryTitlePlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftTitle)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "content",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryContentLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryContentPlaceholder)}}",
                            "isMultiline": true,
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryContentRequired)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftContent)}}"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "category",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryCategoryLabel)}}",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(categoryVal)}}",
                            "choices": [
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(MemoryCategories.GetDisplayName(MemoryCategories.Preference))}}", "value": "preference" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(MemoryCategories.GetDisplayName(MemoryCategories.Profile))}}", "value": "profile" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(MemoryCategories.GetDisplayName(MemoryCategories.Project))}}", "value": "project" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(MemoryCategories.GetDisplayName(MemoryCategories.Rule))}}", "value": "rule" },
                                { "title": "{{AdaptiveCardHelpers.EscapeJsonString(MemoryCategories.GetDisplayName(MemoryCategories.Fact))}}", "value": "fact" }
                            ]
                        },
                        {
                            "type": "Input.Text",
                            "id": "keywords",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryKeywordsLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryKeywordsPlaceholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(keywordsVal)}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "isPinned",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryPinnedToggle)}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{pinnedVal}}"
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "isEnabled",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemoryEnabledToggle)}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{enabledVal}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.EditMemorySubmit)}}",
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
                    Message = UiStrings.EditMemoryContentRequired,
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
                Message = UiStrings.EditMemorySavedToast(IconCatalog.FormatShortTitle(memory.Title, 18)),
                Result = CommandResult.GoBack(),
            });
        }
    }
}
