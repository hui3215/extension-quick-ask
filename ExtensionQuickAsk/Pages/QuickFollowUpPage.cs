using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickFollowUpPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Action? _onSubmitted;
    private readonly bool _editLastTurnMode;

    public QuickFollowUpPage(
        AppServices services,
        string sessionId,
        Action? onSubmitted = null,
        bool editLastTurnMode = false,
        string? initialPrompt = null,
        string? initialTitle = null,
        string? initialProviderId = null)
    {
        _services = services;
        _sessionId = sessionId;
        _onSubmitted = onSubmitted;
        _editLastTurnMode = editLastTurnMode;

        // Zero SQLite reads in constructor; fresh title/accent are synced on GetItems().
        Id = editLastTurnMode ? $"quickask.editlast.{sessionId}" : $"quickask.quickfollowup.{sessionId}";
        Name = editLastTurnMode ? UiStrings.QuickFollowUpEditName : UiStrings.QuickFollowUpName;
        Title = editLastTurnMode
            ? UiStrings.QuickFollowUpEditTitle(IconCatalog.FormatShortTitle(initialTitle, 16))
            : UiStrings.QuickFollowUpTitle(IconCatalog.FormatShortTitle(initialTitle, 18));
        Icon = editLastTurnMode ? IconCatalog.Edit : IconCatalog.FollowUp;
        PlaceholderText = editLastTurnMode
            ? UiStrings.QuickFollowUpEditPlaceholder
            : UiStrings.QuickFollowUpPlaceholder;
        ShowDetails = true;
        AccentColor = !string.IsNullOrWhiteSpace(initialProviderId)
            ? IconCatalog.GetProviderAccentColor(initialProviderId)
            : IconCatalog.StreamingColor;

        if (!string.IsNullOrWhiteSpace(initialPrompt))
        {
            SetSearchNoUpdate(initialPrompt.Trim());
        }
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var session = _services.Repository.GetSession(_sessionId);
        if (session is null)
        {
            return
            [
                new ListItem(new AnonymousCommand(null)
                {
                    Name = UiStrings.CommonBack,
                    Result = CommandResult.GoBack(),
                })
                {
                    Title = UiStrings.QuickFollowUpSessionMissingTitle,
                    Subtitle = UiStrings.QuickFollowUpSessionMissingSub,
                    Icon = IconCatalog.StatusError,
                },
            ];
        }

        var nextTitle = _editLastTurnMode
            ? UiStrings.QuickFollowUpEditTitle(IconCatalog.FormatShortTitle(session.Title, 16))
            : UiStrings.QuickFollowUpTitle(IconCatalog.FormatShortTitle(session.Title, 18));
        if (!string.Equals(Title, nextTitle, StringComparison.Ordinal))
        {
            Title = nextTitle;
        }

        AccentColor = IconCatalog.GetProviderAccentColor(session.ProviderId);

        var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
        var latestTurns = _services.Repository.GetLatestTurnsBySessionIds([_sessionId]);
        latestTurns.TryGetValue(_sessionId, out var latestTurn);

        var clip = ClipboardInspectionService.InspectCachedMetadata();
        var contextDetails = BuildContextDetails(session, latestTurn, live, extraClipboardPreview: null);
        var query = SearchText?.Trim() ?? string.Empty;
        var items = new List<IListItem>();

        var multilineFormPage = new FollowUpFormPage(
            _services,
            _sessionId,
            _onSubmitted,
            initialDraftPrompt: query,
            editLastTurnMode: _editLastTurnMode,
            initialTitle: session.Title,
            initialProviderId: session.ProviderId);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var (cleanFollowUp, forceWeb) = ParseFollowUpWebPrefix(query);
            var effectivePrompt = string.IsNullOrWhiteSpace(cleanFollowUp) ? query : cleanFollowUp;
            var sendDirectCmd = CreateSendCommand(effectivePrompt, attachClipboard: false, forceWebSearch: forceWeb);
            var sendWithClipCmd = CreateSendCommand(effectivePrompt, attachClipboard: true, forceWebSearch: forceWeb);
            var actionVerb = _editLastTurnMode ? UiStrings.QuickFollowUpVerbEdit : (forceWeb ? UiStrings.QuickFollowUpVerbWeb : UiStrings.QuickFollowUpVerbSend);

            var primaryMore = new List<IContextItem>();
            if (clip.HasAny)
            {
                primaryMore.Add(new CommandContextItem(sendWithClipCmd)
                {
                    Title = UiStrings.QuickFollowUpSendWithClipAction(actionVerb, clip.FormatSummary()),
                    Icon = IconCatalog.Clipboard,
                    RequestedShortcut = KeyboardShortcuts.SecondaryAction,
                });
            }

            if (!forceWeb && !_editLastTurnMode)
            {
                primaryMore.Add(new CommandContextItem(CreateSendCommand(effectivePrompt, attachClipboard: false, forceWebSearch: true))
                {
                    Title = UiStrings.QuickFollowUpWebActionTitle,
                    Subtitle = UiStrings.QuickFollowUpWebActionSub,
                    Icon = IconCatalog.WebSearch,
                    RequestedShortcut = KeyboardShortcuts.ToggleWebSearch,
                });
            }

            primaryMore.Add(new CommandContextItem(multilineFormPage)
            {
                Title = _editLastTurnMode ? UiStrings.QuickFollowUpToFormEdit : UiStrings.QuickFollowUpToForm,
                Subtitle = UiStrings.QuickFollowUpToFormSub,
                Icon = IconCatalog.AttachFile,
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            });

            var primaryTags = new List<ITag> { IconCatalog.CreateModelTag(session.ProviderId, session.Model) };
            if (forceWeb)
            {
                primaryTags.Insert(0, IconCatalog.CreateSemanticTag(UiStrings.CommonWebSearchTag, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground, IconCatalog.WebSearch));
            }

            items.Add(new ListItem(sendDirectCmd)
            {
                Section = _editLastTurnMode ? UiStrings.QuickFollowUpSectionEdit : UiStrings.QuickFollowUpSectionSend,
                Title = $"{actionVerb}: {IconCatalog.FormatShortTitle(effectivePrompt, 32)}",
                Subtitle = $"{AiProviderMetadata.GetShortTagName(session.ProviderId)} · {session.Model}",
                Icon = _editLastTurnMode ? IconCatalog.Edit : (forceWeb ? IconCatalog.WebSearch : IconCatalog.FollowUp),
                Tags = [.. primaryTags],
                Details = contextDetails,
                MoreCommands = [.. primaryMore],
            });

            if (clip.HasAny)
            {
                items.Add(new ListItem(sendWithClipCmd)
                {
                    Section = UiStrings.QuickFollowUpSectionSend,
                    Title = UiStrings.QuickFollowUpSendWithClipItemTitle(IconCatalog.FormatShortTitle(query, 28)),
                    Subtitle = UiStrings.QuickFollowUpWillAttach(clip.FormatSummary()),
                    Icon = IconCatalog.Clipboard,
                    Details = BuildContextDetails(session, latestTurn, live, extraClipboardPreview: clip.FormatPreviewMarkdown(220)),
                    MoreCommands =
                    [
                        new CommandContextItem(multilineFormPage)
                        {
                            Title = UiStrings.QuickFollowUpToForm,
                            Icon = IconCatalog.AttachFile,
                            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                        },
                    ],
                });
            }

            items.Add(new ListItem(multilineFormPage)
            {
                Section = UiStrings.QuickFollowUpSectionMore,
                Title = UiStrings.QuickFollowUpContinueInFormTitle,
                Subtitle = UiStrings.QuickFollowUpContinueInFormSub,
                Icon = IconCatalog.AttachFile,
                Details = contextDetails,
            });

            return [.. items];
        }

        // Empty search: quick follow-up intents + clipboard + multiline form
        if (clip.HasAny)
        {
            items.Add(new ListItem(CreateSendCommand(string.Empty, attachClipboard: true))
            {
                Section = UiStrings.QuickFollowUpSectionClipboard,
                Title = UiStrings.QuickFollowUpAskClipTitle(clip.FormatSummary()),
                Subtitle = UiStrings.QuickFollowUpAskClipSub,
                Icon = IconCatalog.Clipboard,
                Details = BuildContextDetails(session, latestTurn, live, extraClipboardPreview: clip.FormatPreviewMarkdown(280)),
                MoreCommands =
                [
                    new CommandContextItem(multilineFormPage)
                    {
                        Title = UiStrings.QuickFollowUpToForm,
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        foreach (var preset in UiStrings.GetQuickFollowUpPresets())
        {
            var presetCmd = CreateSendCommand(preset.Prompt, attachClipboard: false);
            items.Add(new ListItem(presetCmd)
            {
                Section = UiStrings.QuickFollowUpSectionPresets,
                Title = preset.Title,
                Subtitle = preset.Subtitle,
                Icon = IconCatalog.FollowUp,
                TextToSuggest = preset.Prompt,
                Details = contextDetails,
                MoreCommands =
                [
                    new CommandContextItem(multilineFormPage)
                    {
                        Title = UiStrings.QuickFollowUpOpenFormTitle,
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        items.Add(new ListItem(multilineFormPage)
        {
            Section = UiStrings.QuickFollowUpSectionMore,
            Title = UiStrings.QuickFollowUpFormEntryTitle,
            Subtitle = UiStrings.QuickFollowUpFormEntrySub,
            Icon = IconCatalog.AttachFile,
            Details = contextDetails,
        });

        return [.. items];
    }

    private AnonymousCommand CreateSendCommand(string prompt, bool attachClipboard, bool forceWebSearch = false) =>
        new(() => SendAndReturn(prompt, attachClipboard, forceWebSearch))
        {
            Name = attachClipboard ? UiStrings.QuickFollowUpSendClipCmdName : (forceWebSearch ? UiStrings.QuickFollowUpVerbWeb : UiStrings.QuickFollowUpVerbSend),
            Icon = attachClipboard ? IconCatalog.Clipboard : (forceWebSearch ? IconCatalog.WebSearch : IconCatalog.FollowUp),
            Result = CommandResult.GoBack(),
        };

    private void SendAndReturn(string prompt, bool attachClipboard, bool forceWebSearch)
    {
        var finalPrompt = prompt?.Trim() ?? string.Empty;
        var attachments = new List<ChatAttachment>();

        if (attachClipboard)
        {
            var clip = ClipboardInspectionService.Inspect(loadImageBytes: true);
            var clipImages = clip.GetAllImageAttachments();
            if (clipImages.Count > 0)
            {
                attachments.AddRange(clipImages);
            }

            if (!string.IsNullOrWhiteSpace(clip.Text))
            {
                finalPrompt = string.IsNullOrWhiteSpace(finalPrompt)
                    ? UiStrings.PromptAnalyzeClipboardWithContext(clip.Text)
                    : UiStrings.PromptAppendClipboard(finalPrompt, clip.Text);
            }
        }

        if (string.IsNullOrWhiteSpace(finalPrompt) && attachments.Count == 0)
        {
            return;
        }

        SetSearchNoUpdate(string.Empty);
        _services.TaskManager.MarkSessionViewing(_sessionId);
        if (_editLastTurnMode)
        {
            _services.TaskManager.EditLastTurnAndRegenerate(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        }
        else
        {
            _services.TaskManager.StartPrompt(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null, forceWebSearch: forceWebSearch);
        }

        _onSubmitted?.Invoke();
    }

    private static (string CleanPrompt, bool ForceWebSearch) ParseFollowUpWebPrefix(string input)
    {
        var trimmed = input.Trim();
        if (trimmed.StartsWith("/web ", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed[5..].Trim(), true);
        }

        if (trimmed.StartsWith("/search ", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed[8..].Trim(), true);
        }

        return (trimmed, false);
    }

    private static Details BuildContextDetails(
        ChatSession session,
        ChatTurn? latestTurn,
        ChatRuntimeSnapshot? live,
        string? extraClipboardPreview)
    {
        var body = MarkdownConversationFormatter.FormatFollowUpContextPreview(session, latestTurn, live);
        if (!string.IsNullOrWhiteSpace(extraClipboardPreview))
        {
            body = $"{extraClipboardPreview}\n\n---\n\n{body}";
        }

        var tags = new List<ITag>
        {
            IconCatalog.CreateModelTag(session.ProviderId, session.Model),
            new Tag(UiStrings.CommonTurnNumber(session.TurnCount + 1)),
        };

        var effStatus = live?.Status ?? session.Status;
        var statusTag = IconCatalog.CreateStatusTag(effStatus, live);
        if (statusTag is not null)
        {
            tags.Insert(0, statusTag);
        }

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
            Body = body,
            Size = ContentSize.Medium,
            Metadata =
            [
                new DetailsElement
                {
                    Key = UiStrings.QuickFollowUpCurrentSessionKey,
                    Data = new DetailsTags { Tags = [.. tags] },
                },
            ],
        };
    }
}
