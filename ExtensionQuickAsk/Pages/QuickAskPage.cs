using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickAskPage : ContentPage, IDisposable
{
    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new(string.Empty);
    private readonly PlainTextContent _streamingContent = new()
    {
        FontFamily = FontFamily.UserInterface,
        WrapWords = true,
    };
    private readonly Lock _lock = new();
    private readonly AdaptiveCardObjectPool _cardPool = new();
    private readonly Dictionary<long, bool> _reasoningExpandedByMessageId = [];
    private readonly List<ChatAttachment> _pendingAttachments = [];
    private QuickAskCardForm _askForm;
    private InlineFollowUpForm _followUpForm;
    private IContent[] _contentItems;
    private string? _activeSessionId;
    private string _activeTurnHeaderKey = string.Empty;
    private IContent? _activeTurnHeaderCard;
    private string _draftPrompt;
    private bool _singleLineEnterMode;
    private bool _attachClipboardDefault;
    private bool? _collapseReasoningOverride;
    private bool _isStreamingLayoutActive;
    private string _lastStreamingText = string.Empty;
    private string _lastStaticMarkdown = string.Empty;
    private IReadOnlyList<ExtractedMarkdownImage> _lastRenderedImages = [];
    private SessionRunStatus _lastCmdStatus = (SessionRunStatus)(-1);
    private int _lastCmdTurns = -1;
    private bool _lastCmdHasReasoning;
    private bool _lastCmdReasoningCollapsed;
    private bool? _lastCmdUseReasoning;
    private string _lastCmdImagesSignature = string.Empty;
    private SessionRunStatus _lastScrollTrackedStatus = (SessionRunStatus)(-1);
    private long _lastScrollTrackedMessageId = -1;
    private bool _disposed;

    public QuickAskPage(AppServices services, string? initialDraftPrompt = null)
    {
        _services = services;
        _draftPrompt = initialDraftPrompt?.Trim() ?? string.Empty;
        Id = "quickask.cmd.quick.form";
        Name = UiStrings.QuickAskFormName;
        Title = UiStrings.LegacyPinnedMultilineTitle;
        Icon = IconCatalog.AttachFile;

        var global = _services.SettingsManager.GetSnapshot();
        AccentColor = IconCatalog.GetProviderAccentColor(global.DefaultProviderId);

        _askForm = CreateAskForm();
        _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
        _contentItems = [_markdownContent, _followUpForm];
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
        _services.RemoteImageCache.ImageUpdated += OnRemoteImageUpdated;
    }

    internal void RefreshLocalizedChrome()
    {
        RefreshOutcome outcome = default;
        var isFormMode = false;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            Name = UiStrings.QuickAskFormName;
            if (_activeSessionId is null)
            {
                isFormMode = true;
                Title = UiStrings.LegacyPinnedMultilineTitle;
                _askForm = CreateAskForm();
                Details = BuildFormDetailsLocked();
                Commands = BuildFormModeCommands();
            }
            else
            {
                _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
                _isStreamingLayoutActive = false;
                _lastStaticMarkdown = string.Empty;
                _lastCmdStatus = (SessionRunStatus)(-1);
                outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            }
        }

        if (isFormMode)
        {
            try
            {
                RaiseItemsChanged();
            }
            catch (COMException)
            {
            }
        }
        else
        {
            ApplyRefreshOutcome(outcome, suppressItemsChanged: false, dispatchScroll: false);
        }
    }

    public override IContent[] GetContent()
    {
        IContent[] result;
        string? streamingSessionId = null;
        string? streamingTitle = null;
        RefreshOutcome outcome = default;

        lock (_lock)
        {
            if (_activeSessionId is null)
            {
                _services.TaskManager.MarkSessionDismissed();
                _services.EnterToSendService.ClearActiveComposer();
                _askForm = CreateAskForm();
                Title = UiStrings.LegacyPinnedMultilineTitle;
                Icon = IconCatalog.AttachFile;
                IsLoading = false;
                Details = BuildFormDetailsLocked();
                Commands = BuildFormModeCommands();
                return [_askForm];
            }

            _services.TaskManager.MarkSessionViewing(_activeSessionId);
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            _followUpForm.ActivateEnterToSend();
            var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
            if (live is not null && live.Status is SessionRunStatus.Pending or SessionRunStatus.Streaming)
            {
                streamingSessionId = _activeSessionId;
                streamingTitle = Title;
            }

            result = _contentItems;
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true, dispatchScroll: false);
        if (streamingSessionId is not null)
        {
            _services.AutoScrollService.NotifyStreamStartedOrOpened(streamingSessionId, streamingTitle);
        }

        return result;
    }

    public void ResetToAskForm()
    {
        string? previousSessionId;
        lock (_lock)
        {
            previousSessionId = _activeSessionId;
            _activeSessionId = null;
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _collapseReasoningOverride = null;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdStatus = (SessionRunStatus)(-1);
            _lastCmdTurns = -1;
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _askForm = CreateAskForm();
            Title = UiStrings.LegacyPinnedMultilineTitle;
            Icon = IconCatalog.AttachFile;
            IsLoading = false;
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        _services.AutoScrollService.ClearSession(previousSessionId);
        _services.EnterToSendService.ClearActiveComposer(previousSessionId);
        RaiseItemsChanged();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _services.EnterToSendService.ClearActiveComposer(_activeSessionId);
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
            _services.RemoteImageCache.ImageUpdated -= OnRemoteImageUpdated;
        }
    }

    private QuickAskCardForm CreateAskForm()
    {
        var global = _services.SettingsManager.GetSnapshot();
        var cfg = _services.Repository.GetProviderConfig(global.DefaultProviderId);
        return new QuickAskCardForm(
            cfg,
            _draftPrompt,
            _singleLineEnterMode,
            _attachClipboardDefault,
            [.. _pendingAttachments],
            OnCardAction);
    }

    private Details BuildFormDetailsLocked()
    {
        var global = _services.SettingsManager.GetSnapshot();
        var cfg = _services.Repository.GetProviderConfig(global.DefaultProviderId);
        var clip = ClipboardInspectionService.InspectCachedMetadata();

        var tags = new List<ITag>
        {
            IconCatalog.CreateModelTag(cfg.ProviderId, cfg.DefaultModel, cfg),
            new Tag(_singleLineEnterMode ? UiStrings.QuickAskSingleModeTag : UiStrings.QuickAskMultiModeTag),
        };

        var body = clip.HasAny
            ? clip.FormatPreviewMarkdown(260)
            : UiStrings.QuickAskDefaultBody;

        return new Details
        {
            Title = $"{cfg.DisplayName} · {cfg.DefaultModel}",
            HeroImage = IconCatalog.GetModelIcon(cfg, cfg.DefaultModel),
            Body = body,
            Size = ContentSize.Small,
            Metadata =
            [
                new DetailsElement
                {
                    Key = UiStrings.QuickAskCurrentModeKey,
                    Data = new DetailsTags { Tags = [.. tags] },
                },
                new DetailsElement
                {
                    Key = UiStrings.QuickAskSelectedAttachmentsKey,
                    Data = new DetailsLink { Text = _pendingAttachments.Count > 0 ? UiStrings.CommonAttachmentCount(_pendingAttachments.Count) : UiStrings.CommonNone },
                },
            ],
        };
    }

    private CommandResult OnCardAction(string action, string prompt, bool attachClipboard)
    {
        lock (_lock)
        {
            _draftPrompt = prompt;
            _attachClipboardDefault = attachClipboard;
        }

        return action switch
        {
            "pickImages" => PickAttachmentsAndRefresh(imagesOnly: true),
            "pickFiles" => PickAttachmentsAndRefresh(imagesOnly: false),
            "toggleMode" => ToggleInputModeAndKeepOpen(),
            "clearAttachments" => ClearAttachmentsWithToast(),
            _ => ExecuteAsk(prompt, attachClipboard),
        };
    }

    private CommandResult ExecuteAsk(string prompt, bool attachClipboard)
    {
        var finalPrompt = prompt?.Trim() ?? string.Empty;
        List<ChatAttachment> attachments;
        lock (_lock)
        {
            attachments = [.. _pendingAttachments];
        }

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
                Message = UiStrings.QuickAskEmptyToast,
                Result = CommandResult.KeepOpen(),
            });
        }

        var session = _services.TaskManager.CreateQuickSessionAndSend(
            finalPrompt,
            attachments: attachments.Count > 0 ? attachments : null);

        string? pageTitle;
        RefreshOutcome outcome;
        lock (_lock)
        {
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _activeSessionId = session.Id;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
            _contentItems = [_markdownContent, _followUpForm];
            _services.TaskManager.MarkSessionViewing(session.Id);
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            _followUpForm.ActivateEnterToSend();
            pageTitle = Title;
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true, dispatchScroll: false);
        try
        {
            RaiseItemsChanged();
        }
        catch (COMException)
        {
        }

        _services.AutoScrollService.NotifyStreamStartedOrOpened(session.Id, pageTitle);
        return CommandResult.KeepOpen();
    }

    private CommandResult PickAttachmentsAndRefresh(bool imagesOnly)
    {
        var result = NativeFilePicker.PickAttachmentsDetailed(imagesOnly);
        if (!result.HasAnyOutcome)
        {
            return CommandResult.KeepOpen();
        }

        if (result.Attachments.Count > 0)
        {
            lock (_lock)
            {
                foreach (var item in result.Attachments)
                {
                    _pendingAttachments.Add(item);
                }

                _askForm = CreateAskForm();
                Details = BuildFormDetailsLocked();
                Commands = BuildFormModeCommands();
            }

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
        lock (_lock)
        {
            _pendingAttachments.Clear();
            _askForm = CreateAskForm();
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        RaiseItemsChanged();
    }

    private CommandResult ClearAttachmentsWithToast()
    {
        ClearAttachments();
        return CommandResult.ShowToast(new ToastArgs
        {
            Message = UiStrings.QuickAskClearedToast,
            Result = CommandResult.KeepOpen(),
        });
    }

    private void ToggleInputMode()
    {
        lock (_lock)
        {
            _singleLineEnterMode = !_singleLineEnterMode;
            _askForm = CreateAskForm();
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        RaiseItemsChanged();
    }

    private CommandResult ToggleInputModeAndKeepOpen()
    {
        ToggleInputMode();
        return CommandResult.KeepOpen();
    }

    private void ToggleReasoningExpanded()
    {
        RefreshOutcome outcome;
        lock (_lock)
        {
            var current = _collapseReasoningOverride ?? _services.SettingsManager.GetSnapshot().CollapseReasoningWhenDone;
            _collapseReasoningOverride = !current;
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
        }

        ApplyRefreshOutcome(outcome);
    }

    private void SubmitFollowUpPrompt(string prompt, bool clearViaCardReset)
    {
        string? sessionId;
        InlineFollowUpForm activeForm;
        lock (_lock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(_activeSessionId))
            {
                return;
            }

            sessionId = _activeSessionId;
            if (clearViaCardReset)
            {
                _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
            }

            // Prepare streaming transition BEFORE StartPrompt so StartPrompt's Pending notification
            // performs exactly ONE RaiseItemsChanged and ONE AutoScroll notice.
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            activeForm = _followUpForm;
        }

        _services.EnterToSendService.NotifyPromptSubmitted(sessionId);
        activeForm.ActivateEnterToSend();
        _services.TaskManager.MarkSessionViewing(sessionId);
        _services.TaskManager.StartPrompt(sessionId, prompt);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        RefreshOutcome outcome = default;
        lock (_lock)
        {
            if (_disposed || _activeSessionId is null)
            {
                return;
            }

            if (!string.Equals(info.SessionId, _activeSessionId, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(info.SessionId))
            {
                return;
            }

            outcome = RefreshActiveSessionLocked(rebuildCommands: !info.IsContentDelta);
        }

        ApplyRefreshOutcome(outcome);
    }

    private void OnDiagramRendered()
    {
        RefreshOutcome outcome = default;
        lock (_lock)
        {
            if (!_disposed && _activeSessionId is not null)
            {
                outcome = RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }

        ApplyRefreshOutcome(outcome);
    }

    private void OnRemoteImageUpdated()
    {
        RefreshOutcome outcome = default;
        lock (_lock)
        {
            if (!_disposed && _activeSessionId is not null)
            {
                outcome = RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }

        ApplyRefreshOutcome(outcome);
    }

    private void ApplyRefreshOutcome(RefreshOutcome outcome, bool suppressItemsChanged = false, bool dispatchScroll = true)
    {
        try
        {
            if (outcome.UpdateDetails)
            {
                Details = outcome.NextDetails;
            }

            if (outcome.UpdateCommands)
            {
                Commands = outcome.NextCommands ?? [];
            }

            if (!suppressItemsChanged && outcome.StructureChanged)
            {
                RaiseItemsChanged(outcome.ItemCount);
            }
        }
        catch (COMException)
        {
        }

        if (dispatchScroll)
        {
            _services.AutoScrollService.Dispatch(outcome.ScrollNotice);
        }
    }

    private RefreshOutcome RefreshActiveSessionLocked(bool rebuildCommands)
    {
        if (_activeSessionId is null)
        {
            return default;
        }

        var session = _services.Repository.GetSession(_activeSessionId);
        if (session is null)
        {
            var deletedId = _activeSessionId;
            _activeSessionId = null;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            Title = UiStrings.LegacyPinnedMultilineTitle;
            IsLoading = false;
            return new RefreshOutcome(
                new StreamScrollNotice(StreamScrollEventKind.ClearSession, deletedId),
                StructureChanged: false,
                ItemCount: 0,
                UpdateDetails: true,
                NextDetails: BuildFormDetailsLocked(),
                UpdateCommands: true,
                NextCommands: BuildFormModeCommands());
        }

        var global = _services.SettingsManager.GetSnapshot();
        var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
        var effectiveStatus = live?.Status ?? session.Status;
        var collapseReasoning = _collapseReasoningOverride ?? global.CollapseReasoningWhenDone;

        var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_activeSessionId, global.MaxRenderedTurns);
        var contextMessages = _services.Repository.GetMessagesForContext(_activeSessionId, session.ContextBoundaryId, global.MaxContextTurns);
        var providerCfg = _services.Repository.GetProviderConfig(session.ProviderId);
        var modelCtxWindow = _services.ModelCatalog.ResolveModel(providerCfg, session.Model, global).ContextWindowTokens.Value;
        var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global, modelCtxWindow);
        var hasReasoning = !string.IsNullOrWhiteSpace(live?.CurrentReasoning) ||
                           recentMessages.Any(m => !string.IsNullOrWhiteSpace(m.ReasoningContent));

        var nextIcon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model);
        var nextAccent = IconCatalog.GetPageAccentColor(effectiveStatus, session.ProviderId, session.Model);
        var nextIsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        if (!string.Equals(Title, session.Title, StringComparison.Ordinal))
        {
            Title = session.Title;
        }

        if (!ReferenceEquals(Icon, nextIcon))
        {
            Icon = nextIcon;
        }

        if (!AreOptionalColorsEqual(AccentColor, nextAccent))
        {
            AccentColor = nextAccent;
        }

        if (IsLoading != nextIsLoading)
        {
            IsLoading = nextIsLoading;
        }

        var formatOptions = new ConversationFormatOptions(
            CollapseCompletedReasoning: collapseReasoning,
            IncludeInlineHeader: false,
            IncludeInlineStreamingStatus: false,
            ShowMermaidSourceWhenRendered: false);

        var fullMarkdown = MarkdownConversationFormatter.FormatConversation(
            session,
            recentMessages,
            live,
            stats,
            global.MaxRenderedTurns,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global),
            formatOptions,
            _services.DataUriImageCache.MaterializeDataUri,
            _services.RemoteImageCache.ResolveOrQueue);

        var structureChanged = UpdateRenderedContentLocked(
            session,
            recentMessages,
            live,
            global,
            formatOptions,
            fullMarkdown,
            isStreaming: effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming,
            out var streamingTextGrew);

        _followUpForm.SyncSessionState();

        var updateDetailsAndCommands = false;
        Details? nextDetails = null;
        IContextItem[]? nextCommands = null;
        var imagesSignature = RichContentBuilder.BuildImagesStateSignature(_lastRenderedImages);

        if (rebuildCommands ||
            _lastCmdStatus != effectiveStatus ||
            _lastCmdTurns != session.TurnCount ||
            _lastCmdHasReasoning != hasReasoning ||
            _lastCmdReasoningCollapsed != collapseReasoning ||
            _lastCmdUseReasoning != session.UseReasoning ||
            !string.Equals(_lastCmdImagesSignature, imagesSignature, StringComparison.Ordinal))
        {
            _lastCmdStatus = effectiveStatus;
            _lastCmdTurns = session.TurnCount;
            _lastCmdHasReasoning = hasReasoning;
            _lastCmdReasoningCollapsed = collapseReasoning;
            _lastCmdUseReasoning = session.UseReasoning;
            _lastCmdImagesSignature = imagesSignature;

            updateDetailsAndCommands = true;
            nextDetails = null;

            var resetCommand = new AnonymousCommand(ResetToAskForm)
            {
                Name = UiStrings.QuickAskNewFormCmd,
                Icon = IconCatalog.QuickAsk,
                Result = CommandResult.KeepOpen(),
            };

            nextCommands = SessionCommandBuilder.BuildSessionCommands(
                _services,
                session,
                effectiveStatus,
                () =>
                {
                    RefreshOutcome res;
                    lock (_lock)
                    {
                        res = RefreshActiveSessionLocked(rebuildCommands: true);
                    }

                    ApplyRefreshOutcome(res);
                },
                onDeleted: ResetToAskForm,
                newQuickAskCommand: resetCommand,
                hasReasoningContent: hasReasoning,
                isReasoningCollapsed: collapseReasoning,
                onToggleReasoning: ToggleReasoningExpanded,
                renderedImages: _lastRenderedImages);
        }

        var isViewingThis = string.Equals(_services.TaskManager.CurrentlyViewingSessionId, _activeSessionId, StringComparison.Ordinal);
        var wasStreaming = _lastScrollTrackedStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var isNowStreaming = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var activeMessageId = live?.ActiveMessageId ?? -1;
        var scrollNotice = default(StreamScrollNotice);

        if (isViewingThis)
        {
            if (isNowStreaming)
            {
                var isNewTurnOrStream = !wasStreaming ||
                                        (activeMessageId > 0 && activeMessageId != _lastScrollTrackedMessageId);
                if (isNewTurnOrStream || structureChanged)
                {
                    scrollNotice = new StreamScrollNotice(
                        StreamScrollEventKind.StartedOrOpened,
                        session.Id,
                        session.Title,
                        LayoutRebuilt: structureChanged);
                }
                else if (streamingTextGrew)
                {
                    scrollNotice = new StreamScrollNotice(
                        StreamScrollEventKind.ContentUpdated,
                        session.Id,
                        session.Title,
                        LayoutRebuilt: false);
                }
            }
            else if (wasStreaming)
            {
                scrollNotice = new StreamScrollNotice(
                    StreamScrollEventKind.Completed,
                    session.Id,
                    session.Title,
                    LayoutRebuilt: structureChanged);
            }
        }

        _lastScrollTrackedStatus = effectiveStatus;
        _lastScrollTrackedMessageId = activeMessageId;
        return new RefreshOutcome(
            scrollNotice,
            structureChanged,
            _contentItems.Length,
            updateDetailsAndCommands,
            nextDetails,
            updateDetailsAndCommands,
            nextCommands);
    }

    private readonly record struct RefreshOutcome(
        StreamScrollNotice ScrollNotice,
        bool StructureChanged,
        int ItemCount,
        bool UpdateDetails,
        Details? NextDetails,
        bool UpdateCommands,
        IContextItem[]? NextCommands);

    private static bool AreOptionalColorsEqual(OptionalColor a, OptionalColor b) =>
        a.HasValue == b.HasValue &&
        (!a.HasValue || (a.Color.A == b.Color.A && a.Color.R == b.Color.R && a.Color.G == b.Color.G && a.Color.B == b.Color.B));

    private bool UpdateRenderedContentLocked(
        ChatSession session,
        IReadOnlyList<ChatMessage> recentMessages,
        ChatRuntimeSnapshot? live,
        GlobalChatSettings global,
        ConversationFormatOptions formatOptions,
        string fullMarkdown,
        bool isStreaming,
        out bool streamingTextGrew)
    {
        streamingTextGrew = false;
        var renderFlags = global.GetRenderFeatureFlags();
        if (isStreaming && live is not null && recentMessages.Count > 0 && recentMessages[^1].Id == live.ActiveMessageId)
        {
            var activeMsg = recentMessages[^1];
            var activeHeaderInfo = RichContentBuilder.BuildAssistantHeaderInfo(_services, session, activeMsg, isStreaming: true);
            var activeHeaderKey = $"{activeMsg.Id}|{activeHeaderInfo.ModelLabel}|{activeHeaderInfo.BrandIconUri}";
            var headerChanged = !string.Equals(_activeTurnHeaderKey, activeHeaderKey, StringComparison.Ordinal) || _activeTurnHeaderCard is null;
            if (headerChanged)
            {
                _activeTurnHeaderKey = activeHeaderKey;
                _activeTurnHeaderCard = RichContentBuilder.BuildStandaloneAssistantHeader(activeHeaderInfo, _cardPool);
            }

            var nextStreamingText = MarkdownConversationFormatter.FormatStreamingPlainText(
                live.CurrentContent,
                live.CurrentReasoning,
                live.ElapsedMs,
                formatOptions.CollapseCompletedReasoning,
                live.ActiveToolStatus);
            if (!string.Equals(_lastStreamingText, nextStreamingText, StringComparison.Ordinal))
            {
                streamingTextGrew = nextStreamingText.Length > _lastStreamingText.Length;
                _lastStreamingText = nextStreamingText;
                _streamingContent.Text = nextStreamingText;
            }

            if (!_isStreamingLayoutActive || headerChanged)
            {
                var stableCount = recentMessages.Count - 1;
                var stableSlice = stableCount > 0 ? recentMessages.Take(stableCount).ToList() : [];
                var prefixItems = stableSlice.Count > 0
                    ? RichContentBuilder.BuildStructuredMessages(
                        _services,
                        session,
                        stableSlice,
                        global,
                        formatOptions,
                        code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                        _services.DataUriImageCache.MaterializeDataUri,
                        _services.RemoteImageCache.ResolveOrQueue,
                        _cardPool,
                        _reasoningExpandedByMessageId,
                        (msgId, expanded) => _reasoningExpandedByMessageId[msgId] = expanded)
                    : [];

                _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
                    fullMarkdown,
                    localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);
                _isStreamingLayoutActive = true;
                _lastStaticMarkdown = string.Empty;
                var nextItems = new List<IContent>(prefixItems.Count + 3);
                nextItems.AddRange(prefixItems);
                if (_activeTurnHeaderCard is not null)
                {
                    nextItems.Add(_activeTurnHeaderCard);
                }

                nextItems.Add(_streamingContent);
                nextItems.Add(_followUpForm);
                _contentItems = [.. nextItems];
                return true;
            }

            return false;
        }

        _activeTurnHeaderKey = string.Empty;
        _activeTurnHeaderCard = null;
        _lastStreamingText = string.Empty;
        var themeSig = SystemThemeDetector.IsSystemDarkTheme() ? "d" : "l";
        var cacheKey = $"{renderFlags.ComputeCacheSignature()}|{themeSig}\n{fullMarkdown}";
        if (!_isStreamingLayoutActive && string.Equals(_lastStaticMarkdown, cacheKey, StringComparison.Ordinal))
        {
            return false;
        }

        _lastStaticMarkdown = cacheKey;
        _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
            fullMarkdown,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);

        var builtItems = RichContentBuilder.BuildStructuredMessages(
            _services,
            session,
            recentMessages,
            global,
            formatOptions,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global),
            _services.DataUriImageCache.MaterializeDataUri,
            _services.RemoteImageCache.ResolveOrQueue,
            _cardPool,
            _reasoningExpandedByMessageId,
            (msgId, expanded) => _reasoningExpandedByMessageId[msgId] = expanded);
        if (builtItems.Count == 0)
        {
            _markdownContent.Body = RichContentBuilder.PrepareProseForMarkdownContent(fullMarkdown, renderFlags);
            builtItems.Add(_markdownContent);
        }

        builtItems.Add(_followUpForm);
        _contentItems = [.. builtItems];
        _isStreamingLayoutActive = false;
        return true;
    }

    private IContextItem[] BuildFormModeCommands()
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(new DynamicResultCommand(UiStrings.CommonUploadFile, IconCatalog.AttachFile, () => PickAttachmentsAndRefresh(imagesOnly: false)))
            {
                Title = UiStrings.CommonUploadFile,
                Subtitle = UiStrings.CommonUploadFileSub,
                RequestedShortcut = KeyboardShortcuts.AttachFile,
            },
            new CommandContextItem(new DynamicResultCommand(UiStrings.CommonPickImage, IconCatalog.AttachImage, () => PickAttachmentsAndRefresh(imagesOnly: true)))
            {
                Title = UiStrings.CommonPickImage,
                Subtitle = UiStrings.CommonPickImageSub,
                RequestedShortcut = KeyboardShortcuts.AttachImage,
            },
            new CommandContextItem(new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () =>
            {
                lock (_lock)
                {
                    var global = _services.SettingsManager.GetSnapshot();
                    AccentColor = IconCatalog.GetProviderAccentColor(global.DefaultProviderId);
                    _askForm = CreateAskForm();
                    Details = BuildFormDetailsLocked();
                }

                RaiseItemsChanged();
            }))
            {
                Title = UiStrings.LauncherSwitchDefaultModel,
                Icon = IconCatalog.SwitchModel,
                RequestedShortcut = KeyboardShortcuts.SwitchModel,
            },
            new CommandContextItem(new AnonymousCommand(ToggleInputMode)
            {
                Name = _singleLineEnterMode ? UiStrings.CommonSwitchToMultiLine : UiStrings.CommonSwitchToSingleLine,
                Icon = IconCatalog.Edit,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = _singleLineEnterMode ? UiStrings.CommonSwitchToMultiLine : UiStrings.CommonSwitchToSingleLine,
                Subtitle = UiStrings.CommonSwitchModeCardHint,
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            },
            new CommandContextItem(new ProviderConfigListPage(_services))
            {
                Title = UiStrings.LauncherConfigProviders,
                Icon = IconCatalog.ProviderConfig,
                RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
            },
        };

        if (_pendingAttachments.Count > 0)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(ClearAttachments)
            {
                Name = UiStrings.CommonClearAttachments,
                Icon = IconCatalog.Delete,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CommonClearAttachmentsCount(_pendingAttachments.Count),
                Subtitle = UiStrings.CommonClearAttachmentsCardHint,
                IsCritical = true,
            });
        }

        return [.. list];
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

    private sealed partial class QuickAskCardForm : FormContent
    {
        private readonly Func<string, string, bool, ICommandResult> _onAction;

        public QuickAskCardForm(
            ProviderConfig currentProvider,
            string draftPrompt,
            bool singleLineEnterMode,
            bool attachClipboardDefault,
            IReadOnlyList<ChatAttachment> attachments,
            Func<string, string, bool, ICommandResult> onAction)
        {
            _onAction = onAction;

            var clipboardInfo = ClipboardInspectionService.InspectCachedMetadata();
            var clipboardTitle = UiStrings.CommonAttachClipboardToggle(clipboardInfo.FormatSummary());
            var placeholder = singleLineEnterMode
                ? UiStrings.QuickAskCardPlaceholderSingle
                : UiStrings.QuickAskCardPlaceholderMulti;
            var modelCaption = $"{currentProvider.GetShortDisplayTag()} · {currentProvider.DefaultModel}";
            var attachmentBlockJson = BuildAttachmentsBlockJson(attachments);
            var toggleModeTitle = singleLineEnterMode ? UiStrings.CommonCardSwitchMulti : UiStrings.CommonCardSwitchSingle;

            var actions = new List<string>(5)
            {
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ChatAskNowName)}}",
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

            // Place Input.Text as the very first focusable control in the Adaptive Card.
            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "prompt",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.QuickAskCardPromptLabel(modelCaption))}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(placeholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftPrompt)}}",
                            "isMultiline": {{(singleLineEnterMode ? "false" : "true")}}
                        }{{attachmentBlockJson}},
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(clipboardTitle)}}",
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

        private static string BuildAttachmentsBlockJson(IReadOnlyList<ChatAttachment> attachments)
        {
            if (attachments.Count == 0)
            {
                return string.Empty;
            }

            var facts = new List<string>(attachments.Count);
            for (var i = 0; i < attachments.Count; i++)
            {
                var att = attachments[i];
                var kind = att.IsImage ? UiStrings.CommonImage : UiStrings.CommonFile;
                var kb = Math.Max(1, (int)Math.Ceiling(att.SizeBytes / 1024.0));
                facts.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(kind)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString($"{att.FileName} ({kb} KB)")}}" }""");
            }

            return $$"""
                ,
                {
                    "type": "FactSet",
                    "spacing": "Small",
                    "facts": [
                        {{string.Join(",\n", facts)}}
                    ]
                }
                """;
        }
    }
}
