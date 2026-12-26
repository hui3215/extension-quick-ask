using System;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class RenameSessionPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Action? _onRenamed;
    private readonly string? _initialTitle;

    public RenameSessionPage(
        AppServices services,
        string sessionId,
        Action? onRenamed = null,
        string? initialTitle = null,
        bool isTemporary = false)
    {
        _services = services;
        _sessionId = sessionId;
        _onRenamed = onRenamed;
        _initialTitle = initialTitle;

        // Zero SQLite reads and zero AdaptiveCard JSON generation in constructor.
        Id = $"quickask.rename.{sessionId}";
        Name = isTemporary ? UiStrings.RenameArchiveName : UiStrings.CmdRenameSession;
        Title = isTemporary ? UiStrings.RenameArchiveTitle : UiStrings.CmdRenameSession;
        Icon = IconCatalog.Rename;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var session = _services.Repository.GetSession(_sessionId);
        if (session is not null)
        {
            Name = session.IsTemporary ? UiStrings.RenameArchiveName : UiStrings.CmdRenameSession;
            Title = session.IsTemporary ? UiStrings.RenameArchiveTitle : UiStrings.CmdRenameSession;
        }

        var currentTitle = session?.Title ?? _initialTitle ?? UiStrings.RenameDefaultTitle;
        return [new RenameForm(_services, _sessionId, currentTitle, _onRenamed)];
    }

    private sealed partial class RenameForm : FormContent
    {
        private readonly AppServices _services;
        private readonly string _sessionId;
        private readonly Action? _onRenamed;

        public RenameForm(AppServices services, string sessionId, string currentTitle, Action? onRenamed)
        {
            _services = services;
            _sessionId = sessionId;
            _onRenamed = onRenamed;

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "title",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.RenameFieldLabel)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(currentTitle)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.RenameFieldPlaceholder)}}",
                            "isRequired": true,
                            "errorMessage": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.RenameEmptyError)}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.RenameSubmitTitle)}}",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var title = obj?["title"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.RenameEmptyError,
                    Result = CommandResult.KeepOpen(),
                });
            }

            _services.TaskManager.RenameSession(_sessionId, title);
            _onRenamed?.Invoke();
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.RenameSavedToast(title),
                Result = CommandResult.GoBack(),
            });
        }
    }
}
