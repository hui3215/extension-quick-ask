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
    private readonly bool _subscribeLiveEvents;
    private readonly MarkdownContent _markdownContent = new(string.Empty);
    private readonly StreamingMarkdownCadence _streamingCadence = new();
    private readonly Lock _lock = new();
    private readonly AdaptiveCardObjectPool _cardPool = new();
    private readonly Dictionary<long, bool> _reasoningExpandedByMessageId = [];
    private readonly Dictionary<long, ExecutionTraceUiState> _traceUiStatesByMessageId = [];
    private readonly List<ChatAttachment> _pendingAttachments = [];
    private QuickAskCardForm? _askForm;
    private InlineFollowUpForm? _followUpForm;
    private IContent[] _contentItems;
    private string? _activeSessionId;
    private string _activeTurnHeaderKey = string.Empty;
    private IContent? _activeTurnHeaderCard;
    private long _activeTraceMessageId;
    private ExecutionTracePanelFormContent? _activeTracePanel;
    private int _lastLiveTraceRevision = -1;
    private bool _lastLiveTraceRunning;
    private long _lastLiveTraceTickMs;
    private bool _activeHasContentBody;
    private string _draftPrompt;
    private bool _singleLineEnterMode;
    private bool _attachClipboardDefault;
    private bool? _collapseReasoningOverride;
    private bool _isStreamingLayoutActive;
    private string _lastStreamingMarkdown = string.Empty;
    private bool _activeHasPendingMermaid;
    private bool _activeHasPendingRemoteImages;
    private bool _forceNextStreamingRender;
    private int _streamingFlushGeneration;
    private bool _streamingFlushScheduled;
    private string _lastStaticMarkdown = string.Empty;
    private IReadOnlyList<ExtractedMarkdownImage> _lastRenderedImages = [];
    private SessionRunStatus _lastCmdStatus = (SessionRunStatus)(-1);
    private int _lastCmdTurns = -1;
    private bool _lastCmdHasReasoning;
    private bool _lastCmdReasoningCollapsed;
    private bool? _lastCmdUseReasoning;
    private string _lastCmdImagesSignature = string.Empty;
    private Action<SessionUpdateInfo>? _sessionUpdatedHandler;
    private Action? _diagramRenderedHandler;
    private Action? _remoteImageUpdatedHandler;
    private bool _disposed;

    public QuickAskPage(AppServices services, string? initialDraftPrompt = null, bool subscribeLiveEvents = false)
    {
        _services = services;
        _subscribeLiveEvents = subscribeLiveEvents;
        _draftPrompt = initialDraftPrompt?.Trim() ?? string.Empty;
        Id = "quickask.cmd.quick.form";
        Name = UiStrings.QuickAskFormName;
        Title = UiStrings.LegacyPinnedMultilineTitle;
        Icon = IconCatalog.AttachFile;

        var global = _services.SettingsManager.GetSnapshot();
        AccentColor = IconCatalog.GetProviderAccentColor(global.DefaultProviderId);

        // Zero DB queries, zero AdaptiveCard JSON, and zero singleton event subscriptions in constructor:
        // per-keystroke draft instances from QuickAskLauncherPage remain lightweight and GC-eligible.
        _contentItems = [_markdownContent];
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
                Title = UiStrings.LegacyPinnedMultilineTitle;
                if (_askForm is not null)
                {
                    isFormMode = true;
                    _askForm = CreateAskForm();
                    Details = BuildFormDetailsLocked();
                    Commands = BuildFormModeCommands();
                }
            }
            else
            {
                _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
                ResetActiveTraceStateLocked();
                _cardPool.Clear();
                _isStreamingLayoutActive = false;
                _lastStreamingMarkdown = string.Empty;
                _streamingCadence.Reset();
                CancelDeferredStreamingFlushLocked();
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
            ApplyRefreshOutcome(outcome, suppressItemsChanged: false);
        }
    }

    public override IContent[] GetContent()
    {
        IContent[] result;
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

            EnsureSubscribedLocked();
            _services.TaskManager.MarkSessionViewing(_activeSessionId);
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            EnsureFollowUpFormLocked().ActivateEnterToSend();
            result = _contentItems;
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true);
        return result;
    }

    public void ResetToAskForm()
    {
        string? previousSessionId;
        lock (_lock)
        {
            previousSessionId = _activeSessionId;
            _activeSessionId = null;
            UnsubscribeLocked();
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _collapseReasoningOverride = null;
            ResetActiveTraceStateLocked();
            _isStreamingLayoutActive = false;
            _lastStreamingMarkdown = string.Empty;
            _activeHasPendingMermaid = false;
            _activeHasPendingRemoteImages = false;
            _forceNextStreamingRender = false;
            _streamingCadence.Reset();
            CancelDeferredStreamingFlushLocked();
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdStatus = (SessionRunStatus)(-1);
            _lastCmdTurns = -1;
            _lastCmdImagesSignature = string.Empty;
            _askForm = CreateAskForm();
            Title = UiStrings.LegacyPinnedMultilineTitle;
            Icon = IconCatalog.AttachFile;
            IsLoading = false;
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        _services.EnterToSendService.ClearActiveComposer(previousSessionId);
        RaiseItemsChanged();
    }

    public void Dispose()
    {
        string? activeSession;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            activeSession = _activeSessionId;
            CancelDeferredStreamingFlushLocked();
            UnsubscribeLocked();
        }

        _services.EnterToSendService.ClearActiveComposer(activeSession);
    }

    private InlineFollowUpForm EnsureFollowUpFormLocked() =>
        _followUpForm ??= new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);

    private void EnsureSubscribedLocked()
    {
        if (_disposed || _sessionUpdatedHandler is not null)
        {
            return;
        }

        if (_subscribeLiveEvents)
        {
            _sessionUpdatedHandler = OnSessionUpdated;
            _diagramRenderedHandler = OnDiagramRendered;
            _remoteImageUpdatedHandler = OnRemoteImageUpdated;
            _services.TaskManager.SessionUpdated += _sessionUpdatedHandler;
            _services.MermaidRenderer.DiagramRendered += _diagramRenderedHandler;
            _services.RemoteImageCache.ImageUpdated += _remoteImageUpdatedHandler;
            return;
        }

        // Transient draft instances use weak handlers so they auto-unsubscribe once GC'd if never disposed.
        var weak = new WeakReference<QuickAskPage>(this);
        var taskManager = _services.TaskManager;
        var mermaid = _services.MermaidRenderer;
        var remoteImages = _services.RemoteImageCache;

        Action<SessionUpdateInfo>? weakSession = null;
        weakSession = info =>
        {
            if (!weak.TryGetTarget(out var page))
            {
                taskManager.SessionUpdated -= weakSession;
                return;
            }

            page.OnSessionUpdated(info);
        };

        Action? weakDiagram = null;
        weakDiagram = () =>
        {
            if (!weak.TryGetTarget(out var page))
            {
                mermaid.DiagramRendered -= weakDiagram;
                return;
            }

            page.OnDiagramRendered();
        };

        Action? weakRemote = null;
        weakRemote = () =>
        {
            if (!weak.TryGetTarget(out var page))
            {
                remoteImages.ImageUpdated -= weakRemote;
                return;
            }

            page.OnRemoteImageUpdated();
        };

        _sessionUpdatedHandler = weakSession;
        _diagramRenderedHandler = weakDiagram;
        _remoteImageUpdatedHandler = weakRemote;
        taskManager.SessionUpdated += weakSession;
        mermaid.DiagramRendered += weakDiagram;
        remoteImages.ImageUpdated += weakRemote;
    }

    private void UnsubscribeLocked()
    {
        if (_sessionUpdatedHandler is not null)
        {
            _services.TaskManager.SessionUpdated -= _sessionUpdatedHandler;
            _sessionUpdatedHandler = null;
        }

        if (_diagramRenderedHandler is not null)
        {
            _services.MermaidRenderer.DiagramRendered -= _diagramRenderedHandler;
            _diagramRenderedHandler = null;
        }

        if (_remoteImageUpdatedHandler is not null)
        {
            _services.RemoteImageCache.ImageUpdated -= _remoteImageUpdatedHandler;
            _remoteImageUpdatedHandler = null;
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

        RefreshOutcome outcome;
        lock (_lock)
        {
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _activeSessionId = session.Id;
            EnsureSubscribedLocked();
            _isStreamingLayoutActive = false;
            _lastStreamingMarkdown = string.Empty;
            _streamingCadence.Reset();
            CancelDeferredStreamingFlushLocked();
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
            _contentItems = [_markdownContent, _followUpForm];
            _services.TaskManager.MarkSessionViewing(session.Id);
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            _followUpForm.ActivateEnterToSend();
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true);
        try
        {
            RaiseItemsChanged();
        }
        catch (COMException)
        {
        }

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
            _reasoningExpandedByMessageId.Clear();
            foreach (var st in _traceUiStatesByMessageId.Values)
            {
                st.IsCardExpandedOverride = null;
            }

            _lastStaticMarkdown = string.Empty;
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
        }

        ApplyRefreshOutcome(outcome);
    }

    private void ResetActiveTraceStateLocked()
    {
        _activeTraceMessageId = 0;
        _activeTracePanel = null;
        _lastLiveTraceRevision = -1;
        _lastLiveTraceRunning = false;
        _lastLiveTraceTickMs = 0;
        _activeHasContentBody = false;
    }

    private void OnTraceUiStateChanged(long messageId, ExecutionTraceUiState state)
    {
        lock (_lock)
        {
            _traceUiStatesByMessageId[messageId] = state;
            if (state.IsCardExpandedOverride.HasValue)
            {
                _reasoningExpandedByMessageId[messageId] = state.IsCardExpandedOverride.Value;
            }
        }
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
            if (clearViaCardReset || _followUpForm is null)
            {
                _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, SubmitFollowUpPrompt);
            }

            // Prepare streaming transition BEFORE StartPrompt so StartPrompt's Pending notification
            // performs exactly ONE RaiseItemsChanged.
            _isStreamingLayoutActive = false;
            _lastStreamingMarkdown = string.Empty;
            _streamingCadence.Reset();
            CancelDeferredStreamingFlushLocked();
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            activeForm = _followUpForm;
        }

        _services.EnterToSendService.NotifyPromptSubmitted(sessionId);
        _services.TaskManager.MarkSessionViewing(sessionId);
        activeForm.ActivateEnterToSend();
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
                if (_isStreamingLayoutActive)
                {
                    if (!_activeHasPendingMermaid)
                    {
                        return;
                    }

                    _forceNextStreamingRender = true;
                }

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
                if (_isStreamingLayoutActive)
                {
                    if (!_activeHasPendingRemoteImages)
                    {
                        return;
                    }

                    _forceNextStreamingRender = true;
                }

                outcome = RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }

        ApplyRefreshOutcome(outcome);
    }

    private void ScheduleDeferredStreamingFlushLocked(int delayMs)
    {
        if (_streamingFlushScheduled || _disposed || _activeSessionId is null)
        {
            return;
        }

        _streamingFlushScheduled = true;
        var generation = _streamingFlushGeneration;
        var clampedDelay = Math.Clamp(delayMs, 16, StreamingMarkdownCadence.LongIntervalMs);

        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(clampedDelay).ConfigureAwait(false);
            }
            catch
            {
                return;
            }

            RefreshOutcome outcome = default;
            var shouldApply = false;
            lock (_lock)
            {
                if (!_disposed && _activeSessionId is not null && _isStreamingLayoutActive && generation == _streamingFlushGeneration)
                {
                    _streamingFlushScheduled = false;
                    _forceNextStreamingRender = true;
                    outcome = RefreshActiveSessionLocked(rebuildCommands: false);
                    shouldApply = true;
                }
            }

            if (shouldApply)
            {
                ApplyRefreshOutcome(outcome);
            }
        });
    }

    private void CancelDeferredStreamingFlushLocked()
    {
        _streamingFlushGeneration++;
        _streamingFlushScheduled = false;
    }

    private void ApplyRefreshOutcome(RefreshOutcome outcome, bool suppressItemsChanged = false)
    {
        try
        {
            if (outcome.TracePanelToUpdate is not null && outcome.NextTracePayload is not null)
            {
                outcome.TracePanelToUpdate.ApplyPreparedPayload(outcome.NextTracePayload);
            }

            if (outcome.NextMarkdownBody is not null)
            {
                _markdownContent.Body = outcome.NextMarkdownBody;
            }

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
            _activeSessionId = null;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            Title = UiStrings.LegacyPinnedMultilineTitle;
            IsLoading = false;
            return new RefreshOutcome(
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
        var hasReasoning = RichContentBuilder.HasTraceOrReasoning(live, recentMessages);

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

        var structureChanged = UpdateRenderedContentLocked(
            session,
            recentMessages,
            live,
            stats,
            global,
            formatOptions,
            isStreaming: effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming,
            out var nextMarkdownBody,
            out var tracePanelToUpdate,
            out var nextTracePayload);

        EnsureFollowUpFormLocked().SyncSessionState();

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

        return new RefreshOutcome(
            structureChanged,
            _contentItems.Length,
            updateDetailsAndCommands,
            nextDetails,
            updateDetailsAndCommands,
            nextCommands,
            nextMarkdownBody,
            tracePanelToUpdate,
            nextTracePayload);
    }

    private readonly record struct RefreshOutcome(
        bool StructureChanged,
        int ItemCount,
        bool UpdateDetails,
        Details? NextDetails,
        bool UpdateCommands,
        IContextItem[]? NextCommands,
        string? NextMarkdownBody = null,
        ExecutionTracePanelFormContent? TracePanelToUpdate = null,
        (string TemplateJson, string DataJson)? NextTracePayload = null);

    private static bool AreOptionalColorsEqual(OptionalColor a, OptionalColor b) =>
        a.HasValue == b.HasValue &&
        (!a.HasValue || (a.Color.A == b.Color.A && a.Color.R == b.Color.R && a.Color.G == b.Color.G && a.Color.B == b.Color.B));

    private bool UpdateRenderedContentLocked(
        ChatSession session,
        IReadOnlyList<ChatMessage> recentMessages,
        ChatRuntimeSnapshot? live,
        ContextWindowStats stats,
        GlobalChatSettings global,
        ConversationFormatOptions formatOptions,
        bool isStreaming,
        out string? nextMarkdownBody,
        out ExecutionTracePanelFormContent? tracePanelToUpdate,
        out (string TemplateJson, string DataJson)? nextTracePayload)
    {
        nextMarkdownBody = null;
        tracePanelToUpdate = null;
        nextTracePayload = null;
        var renderFlags = global.GetRenderFeatureFlags();
        if (isStreaming &&
            live is not null &&
            ExecutionTraceHelper.TrySplitStreamingMessages(recentMessages, live.ActiveMessageId, out var activeMsg, out var stableMessages))
        {
            var activeHeaderInfo = RichContentBuilder.BuildAssistantHeaderInfo(_services, session, activeMsg, isStreaming: true);
            var activeHeaderKey = $"{activeMsg.Id}|{activeHeaderInfo.ModelLabel}|{activeHeaderInfo.BrandIconUri}";
            var headerChanged = !string.Equals(_activeTurnHeaderKey, activeHeaderKey, StringComparison.Ordinal) || _activeTurnHeaderCard is null;
            if (headerChanged)
            {
                _activeTurnHeaderKey = activeHeaderKey;
                _activeTurnHeaderCard = RichContentBuilder.BuildStandaloneAssistantHeader(activeHeaderInfo, _cardPool);
            }

            var nowTick = Environment.TickCount64;
            var liveTraceNodes = renderFlags.EnableFluentReasoningPanel
                ? RichContentBuilder.BuildLiveTraceNodes(live)
                : [];
            var isTraceRunning = string.IsNullOrWhiteSpace(live.CurrentContent) ||
                                 liveTraceNodes.Any(static n => n.Status == ExecutionTraceStatus.Running);
            var traceSlotChanged = false;
            if (liveTraceNodes.Count > 0)
            {
                if (_activeTracePanel is null || _activeTraceMessageId != activeMsg.Id)
                {
                    if (!_traceUiStatesByMessageId.TryGetValue(activeMsg.Id, out var traceUiState))
                    {
                        traceUiState = new ExecutionTraceUiState();
                        _traceUiStatesByMessageId[activeMsg.Id] = traceUiState;
                    }

                    _activeTraceMessageId = activeMsg.Id;
                    _activeTracePanel = new ExecutionTracePanelFormContent(
                        _services,
                        activeMsg.Id,
                        liveTraceNodes,
                        isRunning: isTraceRunning,
                        messageStatus: MessageStatus.Streaming,
                        totalElapsedMs: live.ElapsedMs,
                        defaultExpanded: true,
                        uiState: traceUiState,
                        onUiStateChanged: OnTraceUiStateChanged,
                        leadingHeader: activeHeaderInfo);
                    _lastLiveTraceRevision = live.TraceRevision;
                    _lastLiveTraceRunning = isTraceRunning;
                    _lastLiveTraceTickMs = nowTick;
                    traceSlotChanged = true;
                }
                else if (_lastLiveTraceRevision != live.TraceRevision || _lastLiveTraceRunning != isTraceRunning || headerChanged)
                {
                    const long MinTraceUpdateIntervalMs = 280;
                    var elapsedSinceTraceUpdate = nowTick - _lastLiveTraceTickMs;
                    var transitioningToCalm = _lastLiveTraceRunning && !isTraceRunning;
                    if (transitioningToCalm || headerChanged || elapsedSinceTraceUpdate >= MinTraceUpdateIntervalMs)
                    {
                        _lastLiveTraceRevision = live.TraceRevision;
                        _lastLiveTraceRunning = isTraceRunning;
                        _lastLiveTraceTickMs = nowTick;
                        nextTracePayload = _activeTracePanel.PrepareUpdate(
                            liveTraceNodes,
                            isRunning: isTraceRunning,
                            MessageStatus.Streaming,
                            live.ElapsedMs,
                            defaultExpanded: true,
                            leadingHeader: activeHeaderInfo);
                        if (nextTracePayload is not null)
                        {
                            tracePanelToUpdate = _activeTracePanel;
                        }
                    }
                    else
                    {
                        ScheduleDeferredStreamingFlushLocked((int)(MinTraceUpdateIntervalMs - elapsedSinceTraceUpdate));
                    }
                }
            }
            else if (_activeTracePanel is not null)
            {
                ResetActiveTraceStateLocked();
                traceSlotChanged = true;
            }

            var hasLiveTracePanel = _activeTracePanel is not null;
            var hasContentBodyNow = !hasLiveTracePanel || !string.IsNullOrWhiteSpace(live.CurrentContent);
            var bodySlotChanged = _isStreamingLayoutActive && hasContentBodyNow != _activeHasContentBody;

            var closedFenceCount = StreamingMarkdownCadence.CountClosedFences(live.CurrentContent);
            var forceNow = !_isStreamingLayoutActive || _forceNextStreamingRender || headerChanged || traceSlotChanged || bodySlotChanged;
            var cadence = _streamingCadence.Evaluate(
                live.CurrentContent?.Length ?? 0,
                closedFenceCount,
                live.ActiveToolStatus,
                nowTick,
                forceImmediate: forceNow);

            if (cadence.ShouldRenderNow)
            {
                _forceNextStreamingRender = false;
                CancelDeferredStreamingFlushLocked();

                if (hasContentBodyNow)
                {
                    var activePendingMermaid = false;
                    var activePendingRemote = false;
                    var rawStreamingMd = MarkdownConversationFormatter.FormatStreamingMarkdown(
                        live.CurrentContent,
                        live.CurrentReasoning,
                        live.ElapsedMs,
                        formatOptions.CollapseCompletedReasoning,
                        code =>
                        {
                            var entry = _services.MermaidRenderer.GetOrQueueRender(code, global);
                            if (entry.State == MermaidRenderState.Rendering)
                            {
                                activePendingMermaid = true;
                            }

                            return entry;
                        },
                        _services.DataUriImageCache.MaterializeDataUri,
                        req =>
                        {
                            var res = _services.RemoteImageCache.ResolveOrQueue(req);
                            if (res.State == RemoteImageLoadState.Loading)
                            {
                                activePendingRemote = true;
                            }

                            return res;
                        },
                        live.ActiveToolStatus,
                        suppressReasoningAndToolStatus: hasLiveTracePanel);

                    var preparedStreamingMd = RichContentBuilder.PrepareProseForMarkdownContent(rawStreamingMd, renderFlags);
                    _activeHasPendingMermaid = activePendingMermaid;
                    _activeHasPendingRemoteImages = activePendingRemote;
                    _streamingCadence.MarkRendered(closedFenceCount, live.ActiveToolStatus, nowTick);

                    if (!string.Equals(_lastStreamingMarkdown, preparedStreamingMd, StringComparison.Ordinal))
                    {
                        _lastStreamingMarkdown = preparedStreamingMd;
                        nextMarkdownBody = preparedStreamingMd;
                    }
                }
                else
                {
                    _activeHasPendingMermaid = false;
                    _activeHasPendingRemoteImages = false;
                    _streamingCadence.MarkRendered(closedFenceCount, live.ActiveToolStatus, nowTick);
                }
            }
            else
            {
                ScheduleDeferredStreamingFlushLocked(cadence.RetryAfterMs);
            }

            if (!_isStreamingLayoutActive || headerChanged || traceSlotChanged || bodySlotChanged)
            {
                _activeHasContentBody = hasContentBodyNow;
                var stableSlice = stableMessages;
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
                        (msgId, expanded) => _reasoningExpandedByMessageId[msgId] = expanded,
                        traceUiStates: _traceUiStatesByMessageId,
                        onTraceUiStateChanged: OnTraceUiStateChanged)
                    : [];

                var prefixMd = stableSlice.Count > 0
                    ? MarkdownConversationFormatter.FormatMessagesSegment(
                        session,
                        stableSlice,
                        liveSnapshot: null,
                        code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                        formatOptions,
                        _services.DataUriImageCache.MaterializeDataUri,
                        _services.RemoteImageCache.ResolveOrQueue)
                    : string.Empty;
                var combinedForImages = string.IsNullOrEmpty(prefixMd)
                    ? _lastStreamingMarkdown
                    : $"{prefixMd}\n\n{_lastStreamingMarkdown}";
                _lastRenderedImages = string.IsNullOrEmpty(combinedForImages)
                    ? []
                    : MarkdownImageProcessor.ExtractAllImages(
                        combinedForImages,
                        localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);
                _isStreamingLayoutActive = true;
                _lastStaticMarkdown = string.Empty;
                var nextItems = new List<IContent>(prefixItems.Count + 4);
                nextItems.AddRange(prefixItems);
                if (_activeTracePanel is not null)
                {
                    nextItems.Add(_activeTracePanel);
                }
                else if (_activeTurnHeaderCard is not null)
                {
                    nextItems.Add(_activeTurnHeaderCard);
                }

                if (hasContentBodyNow)
                {
                    nextItems.Add(_markdownContent);
                }

                nextItems.Add(EnsureFollowUpFormLocked());
                _contentItems = [.. nextItems];
                return true;
            }

            return false;
        }

        _activeTurnHeaderKey = string.Empty;
        _activeTurnHeaderCard = null;
        ResetActiveTraceStateLocked();
        _lastStreamingMarkdown = string.Empty;
        _activeHasPendingMermaid = false;
        _activeHasPendingRemoteImages = false;
        _forceNextStreamingRender = false;
        _streamingCadence.Reset();
        CancelDeferredStreamingFlushLocked();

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
        var themeSig = SystemThemeDetector.IsSystemDarkTheme() ? "d" : "l";
        var traceOverrideSig = RichContentBuilder.BuildTraceUiStateSignature(_reasoningExpandedByMessageId, _traceUiStatesByMessageId);
        var cacheKey = $"{renderFlags.ComputeCacheSignature()}|{themeSig}|{traceOverrideSig}\n{fullMarkdown}";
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
            (msgId, expanded) => _reasoningExpandedByMessageId[msgId] = expanded,
            traceUiStates: _traceUiStatesByMessageId,
            onTraceUiStateChanged: OnTraceUiStateChanged);
        if (builtItems.Count == 0)
        {
            nextMarkdownBody = RichContentBuilder.PrepareProseForMarkdownContent(fullMarkdown, renderFlags);
            builtItems.Add(_markdownContent);
        }

        builtItems.Add(EnsureFollowUpFormLocked());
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
