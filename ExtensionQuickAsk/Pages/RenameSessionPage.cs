using System;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class RenameSessionPage : ContentPage
{
    private readonly RenameForm _form;

    public RenameSessionPage(AppServices services, string sessionId, Action? onRenamed = null)
    {
        var session = services.Repository.GetSession(sessionId);
        Id = $"quickask.rename.{sessionId}";
        Name = session?.IsTemporary == true ? UiStrings.RenameArchiveName : UiStrings.CmdRenameSession;
        Title = session?.IsTemporary == true ? UiStrings.RenameArchiveTitle : UiStrings.CmdRenameSession;
        Icon = IconCatalog.Rename;
        _form = new RenameForm(services, sessionId, session?.Title ?? UiStrings.RenameDefaultTitle, onRenamed);
    }

    public override IContent[] GetContent() => [_form];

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
