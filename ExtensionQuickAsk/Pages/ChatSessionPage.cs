using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed record DeferredPromptRequest(
    string Prompt,
    string? ProviderId = null,
    string? Model = null,
    string? SystemPrompt = null,
    bool AttachClipboard = false,
    IReadOnlyList<ChatAttachment>? Attachments = null,
    string? FetchUrl = null,
    bool ForceWebSearch = false);

internal sealed partial class ChatSessionPage : ContentPage, IDisposable
{
    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new(UiStrings.ChatLoadingMarkdown);
    private readonly Lock _refreshLock = new();
    private readonly StatusMessage _streamingStatusMessage = new()
    {
        State = MessageState.Info,
        Progress = new ProgressState { IsIndeterminate = true },
    };

    private InlineFollowUpForm _followUpForm;
    private IContent[] _contentItems;
    private string? _sessionId;
    private DeferredPromptRequest? _deferredRequest;
    private bool _subscribed;
    private bool _statusShown;
    private bool _isWebFetching;
    private bool? _collapseReasoningOverride;
    private long _mermaidRevision;
    private long _remoteImageRevision;
    private bool _prefixHasPendingRemoteImages;

    // Stable historical prefix cache to avoid rescanning Mermaid/code blocks on every streaming tick
    private readonly AdaptiveCardObjectPool _cardPool = new();
    private readonly Dictionary<long, bool> _reasoningExpandedByMessageId = [];
    private string _cachedPrefixKey = string.Empty;
    private string _cachedPrefixMarkdown = string.Empty;
    private List<IContent> _cachedPrefixItems = [];
    private long _lastStreamingFreezeTickMs;
    private string _lastFrozenActivePrefix = string.Empty;
    private List<IContent> _cachedActiveFrozenItems = [];
    private bool _isStreamingLayoutActive;
    private string _lastStaticMarkdown = string.Empty;
    private IReadOnlyList<ExtractedMarkdownImage> _lastRenderedImages = [];

    private SessionRunStatus _lastBuiltCommandsStatus = (SessionRunStatus)(-1);
    private int _lastBuiltTurnCount = -1;
    private string _lastBuiltModel = string.Empty;
    private bool _lastBuiltPinned;
    private bool _lastBuiltUseMemory = true;
    private bool _lastBuiltUseWebSearch = true;
    private int _lastBuiltMemoryHitCount = -1;
    private bool _lastBuiltHasReasoning;
    private bool _lastBuiltReasoningCollapsed;
    private string _lastBuiltImagesSignature = string.Empty;
    private SessionRunStatus _lastScrollTrackedStatus = (SessionRunStatus)(-1);
    private long _lastScrollTrackedMessageId = -1;
    private bool _disposed;

    public ChatSessionPage(AppServices services, string sessionId)
    {
        _services = services;
        _sessionId = sessionId;
        Id = $"quickask.session.{sessionId}";
        Name = UiStrings.ChatOpenSessionName;

        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
        _contentItems = [_markdownContent, _followUpForm];
        EnsureSubscribedLocked();
        RefreshView(rebuildCommands: true, suppressItemsChanged: true);
    }

    private ChatSessionPage(AppServices services, DeferredPromptRequest deferredRequest)
    {
        _services = services;
        _deferredRequest = deferredRequest;
        Id = $"quickask.deferred.{Guid.NewGuid():N}";
        Name = UiStrings.ChatAskNowName;
        Title = IconCatalog.FormatShortTitle(
            string.IsNullOrWhiteSpace(deferredRequest.Prompt) ? UiStrings.ChatClipboardAskTitle : deferredRequest.Prompt,
            18);
        Icon = deferredRequest.ProviderId is not null || !string.IsNullOrWhiteSpace(deferredRequest.Model)
            ? IconCatalog.GetModelIcon(deferredRequest.ProviderId, deferredRequest.Model)
            : IconCatalog.QuickAsk;

        // Zero event subscriptions in constructor: discarded keystroke previews are immediately GC-eligible.
        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
        _contentItems = [_markdownContent, _followUpForm];
    }

    public static ChatSessionPage CreateForDeferredPrompt(AppServices services, DeferredPromptRequest request) =>
        new(services, request);

    public string? SessionId => _sessionId;

    internal void RefreshForLanguageChange()
    {
        string? activeId;
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            Name = _sessionId is not null ? UiStrings.ChatOpenSessionName : UiStrings.ChatAskNowName;
            _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
            _cachedPrefixKey = string.Empty;
            _cachedPrefixMarkdown = string.Empty;
            _cachedPrefixItems = [];
            _lastFrozenActivePrefix = string.Empty;
            _cachedActiveFrozenItems = [];
            _cardPool.Clear();
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastBuiltCommandsStatus = (SessionRunStatus)(-1);
            _lastBuiltImagesSignature = string.Empty;
            activeId = _sessionId;
        }

        if (!string.IsNullOrWhiteSpace(activeId))
        {
            RefreshView(rebuildCommands: true);
        }
    }

    internal void RefreshForRenderSettingsChange()
    {
        string? activeId;
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            _cachedPrefixKey = string.Empty;
            _cachedPrefixMarkdown = string.Empty;
            _cachedPrefixItems = [];
            _lastFrozenActivePrefix = string.Empty;
            _cachedActiveFrozenItems = [];
            _cardPool.Clear();
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            activeId = _sessionId;
        }

        if (!string.IsNullOrWhiteSpace(activeId))
        {
            RefreshView(rebuildCommands: false);
        }
    }

    public override IContent[] GetContent()
    {
        EnsureDeferredStartedAndSubscribed();

        if (!string.IsNullOrWhiteSpace(_sessionId))
        {
            _services.TaskManager.MarkSessionViewing(_sessionId);
            RefreshView(rebuildCommands: true, suppressItemsChanged: true);

            var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
            if (live is not null && live.Status is SessionRunStatus.Pending or SessionRunStatus.Streaming)
            {
                _services.AutoScrollService.NotifyStreamStartedOrOpened(_sessionId, Title);
            }
        }

        lock (_refreshLock)
        {
            return _contentItems;
        }
    }

    public void RefreshView(bool rebuildCommands, bool suppressItemsChanged = false)
    {
        var shouldRaiseItemsChanged = false;
        var itemCount = 0;
        var scrollNotice = default(StreamScrollNotice);
        var updateDetailsAndCommands = false;
        Details? nextDetails = null;
        IContextItem[]? nextCommands = null;

        lock (_refreshLock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(_sessionId))
            {
                return;
            }

            var session = _services.Repository.GetSession(_sessionId);
            if (session is null)
            {
                HideStreamingStatusLocked();
                Title = UiStrings.ChatSessionDeletedTitle;
                IsLoading = false;
                updateDetailsAndCommands = true;
                nextDetails = null;
                nextCommands = [];
                _markdownContent.Body = UiStrings.ChatSessionDeletedBody;
                _contentItems = [_markdownContent];
                _isStreamingLayoutActive = false;
                _lastStaticMarkdown = string.Empty;
                _lastRenderedImages = [];
                _lastBuiltImagesSignature = string.Empty;
                _prefixHasPendingRemoteImages = false;
                _lastScrollTrackedStatus = (SessionRunStatus)(-1);
                _lastScrollTrackedMessageId = -1;
                scrollNotice = new StreamScrollNotice(StreamScrollEventKind.ClearSession, _sessionId);
                shouldRaiseItemsChanged = !suppressItemsChanged;
                itemCount = _contentItems.Length;
            }
            else
            {
                var global = _services.SettingsManager.GetSnapshot();
                var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
                var effectiveStatus = live?.Status ?? session.Status;
                var collapseReasoning = _collapseReasoningOverride ?? global.CollapseReasoningWhenDone;

                var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_sessionId, global.MaxRenderedTurns);
                if (_isWebFetching && recentMessages.Count == 0 && live is null)
                {
                    return;
                }

                var contextMessages = _services.Repository.GetMessagesForContext(_sessionId, session.ContextBoundaryId, global.MaxContextTurns);
                var providerCfg = _services.Repository.GetProviderConfig(session.ProviderId);
                var modelCtxWindow = _services.ModelCatalog.ResolveModel(providerCfg, session.Model, global).ContextWindowTokens.Value;
                var (memHitCount, memHitChars) = _services.TaskManager.GetLastSessionMemoryHit(_sessionId);
                var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global, modelCtxWindow);
                if (memHitCount > 0 && memHitChars > 0)
                {
                    var totalChars = stats.EstimatedChars + memHitChars;
                    stats = stats with
                    {
                        EstimatedChars = totalChars,
                        EstimatedTokens = ContextWindowBuilder.EstimateTokens(totalChars),
                        InjectedMemoryCount = memHitCount,
                        InjectedMemoryChars = memHitChars,
                    };
                }

                var hasReasoning = !string.IsNullOrWhiteSpace(live?.CurrentReasoning) ||
                                   recentMessages.Any(m => !string.IsNullOrWhiteSpace(m.ReasoningContent));

                Title = session.Title;
                Icon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model, providerCfg);
                AccentColor = IconCatalog.GetPageAccentColor(effectiveStatus, session.ProviderId, session.Model);
                IsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;

                var formatOptions = new ConversationFormatOptions(
                    CollapseCompletedReasoning: collapseReasoning,
                    IncludeInlineHeader: false,
                    IncludeInlineStreamingStatus: false,
                    ShowMermaidSourceWhenRendered: false);

                var structureChanged = UpdateContentLocked(
                    session,
                    recentMessages,
                    live,
                    stats,
                    global,
                    formatOptions);

                if (structureChanged && !suppressItemsChanged)
                {
                    shouldRaiseItemsChanged = true;
                    itemCount = _contentItems.Length;
                }

                var isViewingThis = string.Equals(_services.TaskManager.CurrentlyViewingSessionId, _sessionId, StringComparison.Ordinal);
                var wasStreaming = _lastScrollTrackedStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
                var isNowStreaming = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
                var activeMessageId = live?.ActiveMessageId ?? -1;

                if (isViewingThis)
                {
                    if (isNowStreaming)
                    {
                        var isNewTurnOrStream = !wasStreaming ||
                                                (activeMessageId > 0 && activeMessageId != _lastScrollTrackedMessageId);
                        scrollNotice = new StreamScrollNotice(
                            isNewTurnOrStream ? StreamScrollEventKind.StartedOrOpened : StreamScrollEventKind.ContentUpdated,
                            session.Id,
                            session.Title);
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

                UpdateStreamingStatusLocked(effectiveStatus, live);

                var imagesSignature = RichContentBuilder.BuildImagesStateSignature(_lastRenderedImages);
                var shouldRebuildCommands = rebuildCommands ||
                                            _lastBuiltCommandsStatus != effectiveStatus ||
                                            _lastBuiltTurnCount != session.TurnCount ||
                                            !string.Equals(_lastBuiltModel, session.Model, StringComparison.Ordinal) ||
                                            _lastBuiltPinned != session.IsPinned ||
                                            _lastBuiltUseMemory != session.UseMemory ||
                                            _lastBuiltUseWebSearch != session.UseWebSearch ||
                                            _lastBuiltMemoryHitCount != memHitCount ||
                                            _lastBuiltHasReasoning != hasReasoning ||
                                            _lastBuiltReasoningCollapsed != collapseReasoning ||
                                            !string.Equals(_lastBuiltImagesSignature, imagesSignature, StringComparison.Ordinal);

                if (shouldRebuildCommands)
                {
                    _lastBuiltCommandsStatus = effectiveStatus;
                    _lastBuiltTurnCount = session.TurnCount;
                    _lastBuiltModel = session.Model;
                    _lastBuiltPinned = session.IsPinned;
                    _lastBuiltUseMemory = session.UseMemory;
                    _lastBuiltUseWebSearch = session.UseWebSearch;
                    _lastBuiltMemoryHitCount = memHitCount;
                    _lastBuiltHasReasoning = hasReasoning;
                    _lastBuiltReasoningCollapsed = collapseReasoning;
                    _lastBuiltImagesSignature = imagesSignature;

                    var memoryCounts = _services.Repository.GetMemorySummaryCounts();
                    updateDetailsAndCommands = true;
                    nextDetails = BuildSessionDetails(session, effectiveStatus, live, stats, global, memoryCounts, hasReasoning, collapseReasoning);
                    nextCommands = SessionCommandBuilder.BuildSessionCommands(
                        _services,
                        session,
                        effectiveStatus,
                        () => RefreshView(rebuildCommands: true),
                        hasReasoningContent: hasReasoning,
                        isReasoningCollapsed: collapseReasoning,
                        onToggleReasoning: ToggleReasoningExpanded,
                        renderedImages: _lastRenderedImages);
                }
            }
        }

        // Dispatch COM property/items notifications outside _refreshLock to avoid re-entrant deadlocks
        // and tolerate transient RPC disconnects during host reload/navigation.
        try
        {
            if (updateDetailsAndCommands)
            {
                Details = nextDetails;
                Commands = nextCommands ?? [];
            }

            if (shouldRaiseItemsChanged)
            {
                RaiseItemsChanged(itemCount);
            }
        }
        catch (COMException)
        {
        }

        _services.AutoScrollService.Dispatch(scrollNotice);
    }

    public void Dispose()
    {
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            HideStreamingStatusLocked();
            if (_subscribed)
            {
                _subscribed = false;
                _services.TaskManager.SessionUpdated -= OnSessionUpdated;
                _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
                _services.RemoteImageCache.ImageUpdated -= OnRemoteImageUpdated;
            }
        }
    }

    private void ToggleReasoningExpanded()
    {
        lock (_refreshLock)
        {
            var current = _collapseReasoningOverride ?? _services.SettingsManager.GetSnapshot().CollapseReasoningWhenDone;
            _collapseReasoningOverride = !current;
            _reasoningExpandedByMessageId.Clear();
            _cachedPrefixKey = string.Empty;
            _lastStaticMarkdown = string.Empty;
        }

        RefreshView(rebuildCommands: true);
    }

    private void EnsureSubscribedLocked()
    {
        if (_subscribed || _disposed)
        {
            return;
        }

        _subscribed = true;
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
        _services.RemoteImageCache.ImageUpdated += OnRemoteImageUpdated;
    }

    private void EnsureDeferredStartedAndSubscribed()
    {
        lock (_refreshLock)
        {
            if (_sessionId is not null || _deferredRequest is null)
            {
                EnsureSubscribedLocked();
                return;
            }

            var req = _deferredRequest;
            _deferredRequest = null;

            var finalPrompt = req.Prompt?.Trim() ?? string.Empty;
            var attachments = req.Attachments is { Count: > 0 }
                ? new List<ChatAttachment>(req.Attachments)
                : new List<ChatAttachment>();

            if (req.AttachClipboard)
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
                        ? UiStrings.PromptAnalyzeClipboard(clip.Text)
                        : UiStrings.PromptAppendClipboard(finalPrompt, clip.Text);
                }
            }

            if (!string.IsNullOrWhiteSpace(req.FetchUrl) && Uri.TryCreate(req.FetchUrl, UriKind.Absolute, out var fetchUri))
            {
                var webSession = _services.TaskManager.CreateSession(
                    providerId: req.ProviderId,
                    model: req.Model,
                    title: MarkdownConversationFormatter.GenerateAutoTitle(
                        string.IsNullOrWhiteSpace(finalPrompt) ? UiStrings.ChatWebSummaryTitle(fetchUri.Host) : finalPrompt),
                    systemPrompt: req.SystemPrompt,
                    isTemporary: true);

                _sessionId = webSession.Id;
                Id = $"quickask.session.{webSession.Id}";
                _services.PageRegistry.RegisterOrReplace(webSession.Id, this);
                EnsureSubscribedLocked();

                IsLoading = true;
                _isWebFetching = true;
                _markdownContent.Body = UiStrings.ChatFetchingWebpageMd(fetchUri.AbsoluteUri);
                _contentItems = [_markdownContent, _followUpForm];
                var capturedSessionId = webSession.Id;
                var capturedQuestion = finalPrompt;
                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    var settings = _services.SettingsManager.GetSnapshot();
                    var fetched = await WebPageContentFetcher.FetchReadableTextAsync(fetchUri, settings).ConfigureAwait(false);
                    if (!fetched.Success)
                    {
                        lock (_refreshLock)
                        {
                            _isWebFetching = false;
                            _markdownContent.Body = UiStrings.ChatWebFetchFailedMd(fetched.ErrorMessage, fetchUri.AbsoluteUri);
                            IsLoading = false;
                        }

                        return;
                    }

                    lock (_refreshLock)
                    {
                        _isWebFetching = false;
                    }

                    var titleLine = string.IsNullOrWhiteSpace(fetched.Title) ? fetchUri.Host : fetched.Title;
                    var combinedPrompt = string.IsNullOrWhiteSpace(capturedQuestion)
                        ? UiStrings.PromptSummarizeWebpage(titleLine, fetched.Url, fetched.Content)
                        : UiStrings.PromptAskAboutWebpage(capturedQuestion, titleLine, fetched.Url, fetched.Content);

                    _services.TaskManager.MarkSessionViewing(capturedSessionId);
                    _services.TaskManager.StartPrompt(capturedSessionId, combinedPrompt, forceWebSearch: req.ForceWebSearch);
                });

                return;
            }

            if (string.IsNullOrWhiteSpace(finalPrompt) && attachments.Count == 0)
            {
                finalPrompt = UiStrings.PromptDefaultGreeting;
            }

            var session = _services.TaskManager.CreateQuickSessionAndSend(
                finalPrompt,
                req.ProviderId,
                req.Model,
                req.SystemPrompt,
                attachments.Count > 0 ? attachments : null,
                useWebSearch: true,
                forceWebSearch: req.ForceWebSearch);

            _sessionId = session.Id;
            Id = $"quickask.session.{session.Id}";
            _services.PageRegistry.RegisterOrReplace(session.Id, this);
            EnsureSubscribedLocked();
        }
    }

    private bool UpdateContentLocked(
        ChatSession session,
        IReadOnlyList<ChatMessage> recentMessages,
        ChatRuntimeSnapshot? live,
        ContextWindowStats stats,
        GlobalChatSettings global,
        ConversationFormatOptions formatOptions)
    {
        var renderFlags = global.GetRenderFeatureFlags();
        var renderFlagSig = renderFlags.ComputeCacheSignature();

        // During active streaming, keep finalized historical turns as syntax-highlighted cards
        // and mutate ONLY _markdownContent.Body in-place for the active turn (zero flicker/scroll reset).
        if (live is not null && recentMessages.Count > 0 && recentMessages[^1].Id == live.ActiveMessageId)
        {
            var stableCount = recentMessages.Count - 1;
            var prefixRebuilt = false;

            if (stableCount > 0)
            {
                var lastStable = recentMessages[stableCount - 1];
                var key = $"{session.Id}|{session.TurnCount}|{global.MaxRenderedTurns}|{stableCount}|{lastStable.Id}|{lastStable.UpdatedAtUtc}|{formatOptions.CollapseCompletedReasoning}|{_mermaidRevision}|{_remoteImageRevision}|{renderFlagSig}";

                if (!string.Equals(_cachedPrefixKey, key, StringComparison.Ordinal))
                {
                    var prefixBuilder = new StringBuilder(1024);
                    if (session.TurnCount > global.MaxRenderedTurns)
                    {
                        prefixBuilder.Append(UiStrings.ChatHistoryTruncatedNotice(global.MaxRenderedTurns, session.TurnCount));
                    }

                    var stableSlice = new ChatMessage[stableCount];
                    for (var i = 0; i < stableCount; i++)
                    {
                        stableSlice[i] = recentMessages[i];
                    }

                    var prefixPendingRemote = false;
                    prefixBuilder.Append(MarkdownConversationFormatter.FormatMessagesSegment(
                        session,
                        stableSlice,
                        liveSnapshot: null,
                        code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                        formatOptions,
                        _services.DataUriImageCache.MaterializeDataUri,
                        req =>
                        {
                            var res = _services.RemoteImageCache.ResolveOrQueue(req);
                            if (res.State == RemoteImageLoadState.Loading)
                            {
                                prefixPendingRemote = true;
                            }

                            return res;
                        }));

                    _cachedPrefixKey = key;
                    _cachedPrefixMarkdown = prefixBuilder.ToString();
                    var useStructured = renderFlags.EnableAdaptiveProseRendering ||
                                        renderFlags.EnableFluentReasoningPanel ||
                                        renderFlags.EnableCitationPills;
                    _cachedPrefixItems = useStructured
                        ? RichContentBuilder.BuildStructuredMessages(
                            _services,
                            session,
                            stableSlice,
                            global,
                            formatOptions,
                            code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                            _services.DataUriImageCache.MaterializeDataUri,
                            req =>
                            {
                                var res = _services.RemoteImageCache.ResolveOrQueue(req);
                                if (res.State == RemoteImageLoadState.Loading)
                                {
                                    prefixPendingRemote = true;
                                }

                                return res;
                            },
                            _cardPool,
                            _reasoningExpandedByMessageId,
                            OnReasoningPanelToggled,
                            prefixBannerMarkdown: session.TurnCount > global.MaxRenderedTurns
                                ? UiStrings.ChatHistoryTruncatedNotice(global.MaxRenderedTurns, session.TurnCount)
                                : null)
                        : RichContentBuilder.BuildMarkdownWithHighlightedCode(
                            _services,
                            _cachedPrefixMarkdown,
                            flagsOverride: renderFlags,
                            cardPool: _cardPool);
                    _prefixHasPendingRemoteImages = prefixPendingRemote;
                    prefixRebuilt = true;
                }
            }
            else if (_cachedPrefixItems.Count > 0)
            {
                _cachedPrefixKey = string.Empty;
                _cachedPrefixMarkdown = string.Empty;
                _cachedPrefixItems = [];
                _prefixHasPendingRemoteImages = false;
                prefixRebuilt = true;
            }

            var activeSegment = MarkdownConversationFormatter.FormatMessagesSegment(
                session,
                [recentMessages[^1]],
                live,
                code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                formatOptions,
                _services.DataUriImageCache.MaterializeDataUri,
                _services.RemoteImageCache.ResolveOrQueue);

            // Spec 12.3: during active reasoning-only streaming, show lightweight 6-line preview when Fluent Reasoning is enabled
            if (renderFlags.EnableFluentReasoningPanel &&
                string.IsNullOrWhiteSpace(live.CurrentContent) &&
                !string.IsNullOrWhiteSpace(live.CurrentReasoning))
            {
                activeSegment = FluentReasoningCardBuilder.FormatStreamingReasoningPreview(
                    live.CurrentReasoning,
                    live.ElapsedMs / 1000.0);
            }

            // Spec §3.3 & §11.1 #3: during streaming, freeze closed top-level blocks into pooled cards (throttled >= 300ms)
            var activeFrozenChanged = false;
            if (renderFlags.EnableAdaptiveProseRendering)
            {
                var split = StreamingBlockSplitter.SplitClosedPrefixAndActiveTail(activeSegment);
                var nowTick = Environment.TickCount64;
                if (!string.IsNullOrEmpty(split.FrozenPrefixMarkdown) &&
                    !string.Equals(_lastFrozenActivePrefix, split.FrozenPrefixMarkdown, StringComparison.Ordinal) &&
                    nowTick - _lastStreamingFreezeTickMs >= 300)
                {
                    _lastStreamingFreezeTickMs = nowTick;
                    _lastFrozenActivePrefix = split.FrozenPrefixMarkdown;
                    _cachedActiveFrozenItems = RichContentBuilder.BuildMarkdownWithHighlightedCode(
                        _services,
                        split.FrozenPrefixMarkdown,
                        flagsOverride: renderFlags,
                        cardPool: _cardPool);
                    activeFrozenChanged = true;
                }

                _markdownContent.Body = RichContentBuilder.PrepareProseForMarkdownContent(
                    string.IsNullOrEmpty(_lastFrozenActivePrefix) ? activeSegment : split.ActiveTailMarkdown,
                    renderFlags);
            }
            else
            {
                if (_cachedActiveFrozenItems.Count > 0)
                {
                    _lastFrozenActivePrefix = string.Empty;
                    _cachedActiveFrozenItems = [];
                    activeFrozenChanged = true;
                }

                _markdownContent.Body = RichContentBuilder.PrepareProseForMarkdownContent(activeSegment, renderFlags);
            }

            if (!_isStreamingLayoutActive || prefixRebuilt || activeFrozenChanged)
            {
                var combinedForImages = string.IsNullOrEmpty(_cachedPrefixMarkdown)
                    ? activeSegment
                    : $"{_cachedPrefixMarkdown}\n\n{activeSegment}";
                _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
                    combinedForImages,
                    localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);

                var nextItems = new List<IContent>(_cachedPrefixItems.Count + _cachedActiveFrozenItems.Count + 2);
                nextItems.AddRange(_cachedPrefixItems);
                nextItems.AddRange(_cachedActiveFrozenItems);
                nextItems.Add(_markdownContent);
                nextItems.Add(_followUpForm);
                _contentItems = [.. nextItems];
                _isStreamingLayoutActive = true;
                _lastStaticMarkdown = string.Empty;
                return true;
            }

            return false;
        }

        // Non-streaming / finalized state: split completed code blocks & standalone image action bars.
        _prefixHasPendingRemoteImages = false;
        _lastFrozenActivePrefix = string.Empty;
        _cachedActiveFrozenItems = [];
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

        var useStructuredFinal = renderFlags.EnableAdaptiveProseRendering ||
                                 renderFlags.EnableFluentReasoningPanel ||
                                 renderFlags.EnableCitationPills;
        var reasoningOverrideSig = _reasoningExpandedByMessageId.Count == 0
            ? string.Empty
            : string.Join(',', _reasoningExpandedByMessageId.OrderBy(static kv => kv.Key).Select(static kv => $"{kv.Key}:{(kv.Value ? 1 : 0)}"));
        var staticCacheKey = $"{renderFlagSig}|{reasoningOverrideSig}\n{fullMarkdown}";
        if (!_isStreamingLayoutActive && string.Equals(_lastStaticMarkdown, staticCacheKey, StringComparison.Ordinal))
        {
            return false;
        }

        _lastStaticMarkdown = staticCacheKey;
        _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
            fullMarkdown,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);

        if (useStructuredFinal)
        {
            var structuredItems = RichContentBuilder.BuildStructuredMessages(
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
                OnReasoningPanelToggled,
                prefixBannerMarkdown: session.TurnCount > global.MaxRenderedTurns
                    ? UiStrings.ChatHistoryTruncatedNotice(global.MaxRenderedTurns, session.TurnCount)
                    : null);
            structuredItems.Add(_followUpForm);
            _contentItems = [.. structuredItems];
            _isStreamingLayoutActive = false;
            return true;
        }

        var segments = MarkdownConversationFormatter.SplitIntoRichSegments(
            fullMarkdown,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);
        var hasRichCards = segments.Any(static s => s.Kind != MarkdownSegmentKind.Markdown || s.IsCodeBlock);

        if (!hasRichCards)
        {
            _markdownContent.Body = RichContentBuilder.PrepareProseForMarkdownContent(fullMarkdown, renderFlags);
            var alreadySimple = _contentItems.Length == 2 &&
                                ReferenceEquals(_contentItems[0], _markdownContent) &&
                                ReferenceEquals(_contentItems[1], _followUpForm);
            _isStreamingLayoutActive = false;
            if (alreadySimple)
            {
                return false;
            }

            _contentItems = [_markdownContent, _followUpForm];
            return true;
        }

        var builtItems = RichContentBuilder.BuildMarkdownWithHighlightedCode(_services, fullMarkdown, flagsOverride: renderFlags, cardPool: _cardPool);
        builtItems.Add(_followUpForm);
        _contentItems = [.. builtItems];
        _isStreamingLayoutActive = false;
        return true;
    }

    private void UpdateStreamingStatusLocked(SessionRunStatus effectiveStatus, ChatRuntimeSnapshot? live)
    {
        var isStreaming = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var isViewingThis = string.Equals(_services.TaskManager.CurrentlyViewingSessionId, _sessionId, StringComparison.Ordinal);

        if (isStreaming && isViewingThis)
        {
            string text;
            if (effectiveStatus == SessionRunStatus.Pending || live is null)
            {
                text = UiStrings.ChatConnectingStatus;
            }
            else if (!string.IsNullOrWhiteSpace(live.ActiveToolStatus))
            {
                text = UiStrings.ChatToolActiveStatus(live.ActiveToolStatus, IconCatalog.FormatElapsedSeconds(live.ElapsedMs));
            }
            else
            {
                text = UiStrings.ChatStreamingStatus(live.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(live.ElapsedMs));
            }

            _streamingStatusMessage.Message = text;

            if (!_statusShown)
            {
                _statusShown = true;
                try
                {
                    ExtensionHost.ShowStatus(_streamingStatusMessage, StatusContext.Page);
                }
                catch
                {
                    _statusShown = false;
                }
            }
        }
        else
        {
            HideStreamingStatusLocked();
        }
    }

    private void HideStreamingStatusLocked()
    {
        if (!_statusShown)
        {
            return;
        }

        _statusShown = false;
        try
        {
            ExtensionHost.HideStatus(_streamingStatusMessage);
        }
        catch
        {
        }
    }

    private static Details BuildSessionDetails(
        ChatSession session,
        SessionRunStatus status,
        ChatRuntimeSnapshot? live,
        ContextWindowStats stats,
        GlobalChatSettings global,
        MemorySummaryCounts memoryCounts,
        bool hasReasoning,
        bool collapseReasoning)
    {
        var tags = new List<ITag>();
        var statusTag = IconCatalog.CreateStatusTag(status, live);
        if (statusTag is not null)
        {
            tags.Add(statusTag);
        }

        tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));
        if (session.IsPinned)
        {
            tags.Add(IconCatalog.CreatePinnedTag());
        }

        var bodySb = new StringBuilder();
        if (status == SessionRunStatus.Error && !string.IsNullOrWhiteSpace(session.LastError))
        {
            bodySb.Append(UiStrings.ChatRecentErrorPrefix).Append(session.LastError);
        }
        else if (stats.IsNearCapacity)
        {
            var pct = (int)Math.Round(stats.UsageRatio * 100);
            bodySb.Append(UiStrings.ChatNearCapacityNotice(pct));
        }
        else if (!string.IsNullOrWhiteSpace(session.SystemPrompt))
        {
            var promptPreview = session.SystemPrompt.Length <= 180
                ? session.SystemPrompt
                : session.SystemPrompt[..180] + "…";
            bodySb.Append("**System Prompt**\n\n").Append(promptPreview);
        }
        else
        {
            bodySb.Append(UiStrings.ChatDefaultShortcutsHint);
        }

        var pctText = stats.ModelContextWindowTokens > 0
            ? $" · {(int)Math.Round(stats.UsageRatio * 100)}%"
            : string.Empty;
        var ctxLabel = stats.RealLastInputTokens > 0
            ? UiStrings.ChatContextRealLabel(stats.ActiveTurns, stats.MaxTurns, stats.RealLastInputTokens, stats.RealLastOutputTokens, pctText)
            : UiStrings.ChatContextEstLabel(stats.ActiveTurns, stats.MaxTurns, stats.EstimatedTokens, pctText);

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = UiStrings.CommonStatusAndModel,
                Data = new DetailsTags { Tags = [.. tags] },
            },
            new DetailsElement
            {
                Key = UiStrings.ChatDetailContextKey,
                Data = new DetailsLink { Text = ctxLabel },
            },
            new DetailsElement
            {
                Key = UiStrings.ChatDetailHistoryKey,
                Data = new DetailsLink { Text = UiStrings.ChatDetailHistoryValue(session.TurnCount, session.MessageCount) },
            },
        };

        var memoryStatusText = !global.EnableLongTermMemory
            ? UiStrings.ChatDetailMemoryGlobalOff
            : !session.UseMemory
                ? UiStrings.ChatDetailMemorySessionOff
                : stats.InjectedMemoryCount > 0
                    ? UiStrings.ChatDetailMemoryHit(stats.InjectedMemoryCount, stats.InjectedMemoryChars)
                    : UiStrings.ChatDetailMemoryReady(memoryCounts.Enabled);

        metadata.Add(new DetailsElement
        {
            Key = UiStrings.ChatDetailMemoryKey,
            Data = new DetailsLink { Text = memoryStatusText },
        });

        var engineShort = WebSearchEngineMetadata.GetShortName(global.WebSearchEngine);
        var webSearchStatusText = !global.EnableWebSearchToolsInChat
            ? UiStrings.ChatDetailWebSearchGlobalOff
            : !session.UseWebSearch
                ? UiStrings.ChatDetailWebSearchSessionOff
                : UiStrings.ChatDetailWebSearchEnabled(engineShort);

        metadata.Add(new DetailsElement
        {
            Key = UiStrings.ChatDetailWebSearchKey,
            Data = new DetailsLink { Text = webSearchStatusText },
        });

        if (stats.CachedTokens > 0)
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.ChatDetailCacheHitKey,
                Data = new DetailsLink { Text = string.Create(CultureInfo.InvariantCulture, $"{stats.CachedTokens:N0} tokens") },
            });
        }

        if (hasReasoning)
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.ChatDetailReasoningKey,
                Data = new DetailsLink { Text = collapseReasoning ? UiStrings.ChatDetailReasoningCollapsed : UiStrings.ChatDetailReasoningExpanded },
            });
        }

        metadata.Add(new DetailsElement { Data = new DetailsSeparator() });
        metadata.Add(new DetailsElement
        {
            Key = UiStrings.CommonLastUpdated,
            Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
        });

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
            Body = bodySb.ToString(),
            Size = ContentSize.Small,
            Metadata = [.. metadata],
        };
    }

    private void OnReasoningPanelToggled(long messageId, bool isExpanded)
    {
        lock (_refreshLock)
        {
            _reasoningExpandedByMessageId[messageId] = isExpanded;
        }
    }

    private void OnDiagramRendered()
    {
        lock (_refreshLock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(_sessionId))
            {
                return;
            }

            _mermaidRevision++;
            _cachedPrefixKey = string.Empty;
        }

        RefreshView(rebuildCommands: false);
    }

    private void OnRemoteImageUpdated()
    {
        lock (_refreshLock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(_sessionId))
            {
                return;
            }

            if (_prefixHasPendingRemoteImages)
            {
                _remoteImageRevision++;
                _cachedPrefixKey = string.Empty;
            }
        }

        RefreshView(rebuildCommands: false);
    }

    private void OnFollowUpSubmitted()
    {
        string? sessionId;
        lock (_refreshLock)
        {
            _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            sessionId = _sessionId;
        }

        RefreshView(rebuildCommands: true, suppressItemsChanged: true);
        int count;
        string? pageTitle;
        lock (_refreshLock)
        {
            count = _contentItems.Length;
            pageTitle = Title;
        }

        RaiseItemsChanged(count);
        _services.AutoScrollService.NotifyStreamStartedOrOpened(sessionId, pageTitle);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (_disposed || string.IsNullOrWhiteSpace(_sessionId))
        {
            return;
        }

        if (!string.Equals(info.SessionId, _sessionId, StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(info.SessionId))
        {
            return;
        }

        RefreshView(rebuildCommands: !info.IsContentDelta);
    }
}
