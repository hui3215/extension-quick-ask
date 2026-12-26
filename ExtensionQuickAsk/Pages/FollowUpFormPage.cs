using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class FollowUpFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Action? _onSubmitted;
    private readonly bool _editLastTurnMode;
    private readonly List<ChatAttachment> _attachments = [];
    private FollowUpCardForm? _form;
    private string _draftPrompt;
    private bool _multiLineMode = true;
    private bool _attachClipboardDefault;

    public FollowUpFormPage(
        AppServices services,
        string sessionId,
        Action? onSubmitted = null,
        string? initialDraftPrompt = null,
        bool editLastTurnMode = false,
        string? initialTitle = null,
        string? initialProviderId = null)
    {
        _services = services;
        _sessionId = sessionId;
        _onSubmitted = onSubmitted;
        _editLastTurnMode = editLastTurnMode;
        _draftPrompt = initialDraftPrompt?.Trim() ?? string.Empty;

        // Zero SQLite reads, zero AdaptiveCard JSON, and zero Commands allocation in constructor.
        Id = editLastTurnMode ? $"quickask.editlast.form.{sessionId}" : $"quickask.followup.{sessionId}";
        Name = editLastTurnMode ? UiStrings.FollowUpFormEditName : UiStrings.FollowUpFormName;
        Title = editLastTurnMode
            ? UiStrings.QuickFollowUpEditTitle(IconCatalog.FormatShortTitle(initialTitle, 16))
            : UiStrings.FollowUpFormTitle(IconCatalog.FormatShortTitle(initialTitle, 18));
        Icon = editLastTurnMode ? IconCatalog.Edit : IconCatalog.AttachFile;
        AccentColor = !string.IsNullOrWhiteSpace(initialProviderId)
            ? IconCatalog.GetProviderAccentColor(initialProviderId)
            : IconCatalog.StreamingColor;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var session = _services.Repository.GetSession(_sessionId);
        if (session is not null)
        {
            Title = _editLastTurnMode
                ? UiStrings.QuickFollowUpEditTitle(IconCatalog.FormatShortTitle(session.Title, 16))
                : UiStrings.FollowUpFormTitle(IconCatalog.FormatShortTitle(session.Title, 18));
            AccentColor = IconCatalog.GetProviderAccentColor(session.ProviderId);
        }

        _form = BuildForm();
        Commands = BuildCommands();
        return [_form];
    }

    private FollowUpCardForm BuildForm() =>
        new(_draftPrompt, _multiLineMode, _attachClipboardDefault, _editLastTurnMode, [.. _attachments], OnCardAction);

    private IContextItem[] BuildCommands()
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(new DynamicResultCommand(UiStrings.CommonUploadFile, IconCatalog.AttachFile, () => PickFiles(imagesOnly: false)))
            {
                Title = UiStrings.CommonUploadFile,
                Subtitle = UiStrings.CommonUploadFileSub,
                RequestedShortcut = KeyboardShortcuts.AttachFile,
            },
            new CommandContextItem(new DynamicResultCommand(UiStrings.CommonPickImage, IconCatalog.AttachImage, () => PickFiles(imagesOnly: true)))
            {
                Title = UiStrings.CommonPickImage,
                Subtitle = UiStrings.CommonPickImageSub,
                RequestedShortcut = KeyboardShortcuts.AttachImage,
            },
            new CommandContextItem(new AnonymousCommand(ToggleMultiLine)
            {
                Name = _multiLineMode ? UiStrings.CommonSwitchToSingleLine : UiStrings.CommonSwitchToMultiLine,
                Icon = IconCatalog.Edit,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = _multiLineMode ? UiStrings.CommonSwitchToSingleLine : UiStrings.CommonSwitchToMultiLine,
                Subtitle = UiStrings.CommonSwitchModeCardHint,
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            },
        };

        if (_attachments.Count > 0)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(ClearAttachments)
            {
                Name = UiStrings.CommonClearAttachments,
                Icon = IconCatalog.Delete,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CommonClearAttachmentsCount(_attachments.Count),
                Subtitle = UiStrings.CommonClearAttachmentsCardHint,
                IsCritical = true,
            });
        }

        return [.. list];
    }

    private CommandResult OnCardAction(string action, string prompt, bool attachClipboard)
    {
        // Always capture the current form draft first so switching mode or picking/clearing files never wipes unsaved text
        _draftPrompt = prompt;
        _attachClipboardDefault = attachClipboard;

        return action switch
        {
            "pickImages" => PickFiles(imagesOnly: true),
            "pickFiles" => PickFiles(imagesOnly: false),
            "toggleMode" => ToggleMultiLineAndKeepOpen(),
            "clearAttachments" => ClearAttachmentsWithToast(),
            _ => ExecuteSend(prompt, attachClipboard),
        };
    }

    private CommandResult ExecuteSend(string prompt, bool attachClipboard)
    {
        var finalPrompt = prompt?.Trim() ?? string.Empty;
        var attachments = new List<ChatAttachment>(_attachments);

        if (attachClipboard)
        {
            var clip = ClipboardInspectionService.Inspect(loadImageBytes: true);
            foreach (var img in clip.GetAllImageAttachments())
            {
                attachments.Add(img);
            }

            if (!string.IsNullOrWhiteSpace(clip.Text))
            {
                finalPrompt = string.IsNullOrWhiteSpace(finalPrompt)
                    ? UiStrings.PromptAnalyzeClipboard(clip.Text)
                    : UiStrings.PromptAppendClipboard(finalPrompt, clip.Text);
            }
        }

        if (string.IsNullOrWhiteSpace(finalPrompt) && attachments.Count == 0)
        {
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.FollowUpFormEmptyToast,
                Result = CommandResult.KeepOpen(),
            });
        }

        _services.TaskManager.MarkSessionViewing(_sessionId);
        if (_editLastTurnMode)
        {
            _services.TaskManager.EditLastTurnAndRegenerate(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        }
        else
        {
            _services.TaskManager.StartPrompt(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        }

        _draftPrompt = string.Empty;
        _attachments.Clear();
        _onSubmitted?.Invoke();
        return CommandResult.GoBack();
    }

    private CommandResult PickFiles(bool imagesOnly)
    {
        var result = NativeFilePicker.PickAttachmentsDetailed(imagesOnly);
        if (!result.HasAnyOutcome)
        {
            return CommandResult.KeepOpen();
        }

        if (result.Attachments.Count > 0)
        {
            _attachments.AddRange(result.Attachments);
            _form = BuildForm();
            Commands = BuildCommands();
            RaiseItemsChanged();
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = FormatPickToastMessage(result, imagesOnly),
            Result = CommandResult.KeepOpen(),
        });
    }

    private static string FormatPickToastMessage(AttachmentPickResult result, bool imagesOnly)
    {
        if (result.Attachments.Count > 0 && result.Errors.Count == 0)
        {
            return UiStrings.CommonAttachmentsAdded(
                result.Attachments.Count,
                imagesOnly,
                string.Join(UiStrings.CommonListSeparator, result.Attachments.Select(p => p.FileName)));
        }

        if (result.Attachments.Count > 0)
        {
            return UiStrings.CommonAttachmentsAddedPartial(result.Attachments.Count, result.Errors.Count, result.Errors[0]);
        }

        return result.Errors.Count == 1
            ? result.Errors[0]
            : UiStrings.CommonAttachmentsSkippedMany(result.Errors.Count, result.Errors[0]);
    }

    private void ClearAttachments()
    {
        _attachments.Clear();
        _form = BuildForm();
        Commands = BuildCommands();
        RaiseItemsChanged();
    }

    private CommandResult ClearAttachmentsWithToast()
    {
        ClearAttachments();
        return CommandResult.ShowToast(new ToastArgs
        {
            Message = UiStrings.FollowUpFormClearedToast,
            Result = CommandResult.KeepOpen(),
        });
    }

    private void ToggleMultiLine()
    {
        _multiLineMode = !_multiLineMode;
        _form = BuildForm();
        Commands = BuildCommands();
        RaiseItemsChanged();
    }

    private CommandResult ToggleMultiLineAndKeepOpen()
    {
        ToggleMultiLine();
        return CommandResult.KeepOpen();
    }

    private sealed partial class DynamicResultCommand : InvokableCommand
    {
        private readonly Func<ICommandResult> _handler;

        public DynamicResultCommand(string name, IconInfo icon, Func<ICommandResult> handler)
        {
            Name = name;
            Icon = icon;
            _handler = handler;
        }

        public override ICommandResult Invoke() => _handler();
    }

    private sealed partial class FollowUpCardForm : FormContent
    {
        private readonly Func<string, string, bool, ICommandResult> _onAction;

        public FollowUpCardForm(
            string draftPrompt,
            bool multiLineMode,
            bool attachClipboardDefault,
            bool editLastTurnMode,
            IReadOnlyList<ChatAttachment> attachments,
            Func<string, string, bool, ICommandResult> onAction)
        {
            _onAction = onAction;
            var clip = ClipboardInspectionService.InspectCachedMetadata();
            var placeholder = multiLineMode
                ? UiStrings.FollowUpFormPlaceholderMulti
                : UiStrings.FollowUpFormPlaceholderSingle;
            var primaryTitle = editLastTurnMode ? UiStrings.FollowUpFormSubmitEdit : UiStrings.QuickFollowUpVerbSend;
            var toggleModeTitle = multiLineMode ? UiStrings.CommonCardSwitchSingle : UiStrings.CommonCardSwitchMulti;

            var attachFacts = string.Empty;
            if (attachments.Count > 0)
            {
                var lines = attachments.Select(a =>
                {
                    var kb = Math.Max(1, (int)Math.Ceiling(a.SizeBytes / 1024.0));
                    var kind = a.IsImage ? UiStrings.CommonImage : UiStrings.CommonFile;
                    return $$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(kind)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString($"{a.FileName} ({kb} KB)")}}" }""";
                });
                attachFacts = $$"""
                    ,
                    {
                        "type": "FactSet",
                        "spacing": "Small",
                        "facts": [{{string.Join(",", lines)}}]
                    }
                    """;
            }

            var actions = new List<string>(5)
            {
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(primaryTitle)}}",
                    "style": "positive",
                    "data": { "action": "submit" }
                }
                """,
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.CommonCardAddImage)}}",
                    "data": { "action": "pickImages" }
                }
                """,
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.CommonCardAddFile)}}",
                    "data": { "action": "pickFiles" }
                }
                """,
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(toggleModeTitle)}}",
                    "data": { "action": "toggleMode" }
                }
                """,
            };

            if (attachments.Count > 0)
            {
                actions.Add($$"""
                    {
                        "type": "Action.Submit",
                        "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.CommonClearAttachments)}}",
                        "style": "destructive",
                        "data": { "action": "clearAttachments" }
                    }
                    """);
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "prompt",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.FollowUpFormLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(placeholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftPrompt)}}",
                            "isMultiline": {{(multiLineMode ? "true" : "false")}}
                        }{{attachFacts}},
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.CommonAttachClipboardToggle(clip.FormatSummary()))}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(attachClipboardDefault ? "true" : "false")}}",
                            "spacing": "Small"
                        }
                    ],
                    "actions": [
                        {{string.Join(",\n", actions)}}
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            JsonObject? inputObj = null;
            if (!string.IsNullOrWhiteSpace(inputs))
            {
                try
                {
                    inputObj = JsonNode.Parse(inputs)?.AsObject();
                }
                catch
                {
                }
            }

            var action = "submit";
            if (!string.IsNullOrWhiteSpace(data))
            {
                try
                {
                    var dataObj = JsonNode.Parse(data)?.AsObject();
                    var parsedAction = dataObj?["action"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(parsedAction))
                    {
                        action = parsedAction;
                    }
                }
                catch
                {
                }
            }

            if (string.Equals(action, "submit", StringComparison.Ordinal) &&
                inputObj?["action"]?.ToString() is { Length: > 0 } fallbackAction)
            {
                action = fallbackAction;
            }

            var prompt = inputObj?["prompt"]?.ToString() ?? string.Empty;
            var attachClipboard = string.Equals(inputObj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            return _onAction(action, prompt, attachClipboard);
        }
    }
}
