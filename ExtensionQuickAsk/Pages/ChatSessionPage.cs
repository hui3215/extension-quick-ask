using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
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
    private readonly PlainTextContent _streamingContent = new()
    {
        FontFamily = FontFamily.UserInterface,
        WrapWords = true,
    };
    private readonly Lock _refreshLock = new();
    private readonly StatusMessage _streamingStatusMessage = new()
    {
        State = MessageState.Info,
        Progress = new ProgressState { IsIndeterminate = true },
    };

    private InlineFollowUpForm? _followUpForm;
    private IContent[] _contentItems;
    private string? _sessionId;
    private DeferredPromptRequest? _deferredRequest;
    private bool _isActive;
    private bool _subscribed;
    private bool _statusShown;
    private string _lastStatusMessageText = string.Empty;
    private string? _lastStatusToolText;
    private long _lastStatusUpdateTickMs;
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
    private string _activeTurnHeaderKey = string.Empty;
    private IContent? _activeTurnHeaderCard;
    private bool _isStreamingLayoutActive;
    private string _lastStreamingText = string.Empty;
    private string _lastStaticMarkdown = string.Empty;
    private IReadOnlyList<ExtractedMarkdownImage> _lastRenderedImages = [];

    private SessionRunStatus _lastBuiltCommandsStatus = (SessionRunStatus)(-1);
    private int _lastBuiltTurnCount = -1;
    private string _lastBuiltModel = string.Empty;
    private bool _lastBuiltPinned;
    private bool _lastBuiltUseMemory = true;
    private bool _lastBuiltUseWebSearch = true;
    private bool? _lastBuiltUseReasoning;
    private int _lastBuiltMemoryHitCount = -1;
    private bool _lastBuiltHasReasoning;
    private bool _lastBuiltReasoningCollapsed;
    private string _lastBuiltImagesSignature = string.Empty;
    private bool _disposed;

    public ChatSessionPage(
        AppServices services,
        string sessionId,
        bool activateImmediately = false,
        string? initialTitle = null,
        IconInfo? initialIcon = null)
    {
        _services = services;
        _sessionId = sessionId;
        Id = $"quickask.session.{sessionId}";
        Name = UiStrings.ChatOpenSessionName;
        if (!string.IsNullOrWhiteSpace(initialTitle))
        {
            Title = initialTitle;
        }

        if (initialIcon is not null)
        {
            Icon = initialIcon;
        }

        _contentItems = [_markdownContent];

        if (activateImmediately)
        {
            _isActive = true;
            _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, SubmitFollowUpPrompt);
            _contentItems = [_markdownContent, _followUpForm];
            EnsureSubscribedLocked();
            RefreshView(rebuildCommands: true, suppressItemsChanged: true);
        }
    }

    private ChatSessionPage(AppServices services, DeferredPromptRequest deferredRequest, string? initialId = null)
    {
        _services = services;
        _deferredRequest = deferredRequest;
        Id = string.IsNullOrWhiteSpace(initialId) ? $"quickask.deferred.{Guid.NewGuid():N}" : initialId;
        Name = UiStrings.ChatAskNowName;
        Title = IconCatalog.FormatShortTitle(
            string.IsNullOrWhiteSpace(deferredRequest.Prompt) ? UiStrings.ChatClipboardAskTitle : deferredRequest.Prompt,
            18);
        Icon = deferredRequest.ProviderId is not null || !string.IsNullOrWhiteSpace(deferredRequest.Model)
            ? IconCatalog.GetModelIcon(deferredRequest.ProviderId, deferredRequest.Model)
            : IconCatalog.QuickAsk;

        // Zero event subscriptions, zero DB reads, zero AdaptiveCard JSON in constructor:
        // discarded keystroke previews and unopened list rows are immediately GC-eligible.
        _contentItems = [_markdownContent];
    }

    public static ChatSessionPage CreateLazy(
        AppServices services,
        string sessionId,
        string? initialTitle = null,
        IconInfo? initialIcon = null) =>
        new(services, sessionId, activateImmediately: false, initialTitle: initialTitle, initialIcon: initialIcon);

    public static ChatSessionPage CreateForDeferredPrompt(
        AppServices services,
        DeferredPromptRequest request,
        string? initialId = null) =>
        new(services, request, initialId);

    public string? SessionId => _sessionId;

    internal bool IsActive
    {
        get
        {
            lock (_refreshLock)
            {
                return _isActive && !_disposed;
            }
        }
    }

    internal void RefreshForLanguageChange()
    {
        string? activeId;
        lock (_refreshLock)
        {
            if (_disposed || !_isActive)
            {
                return;
            }

            Name = _sessionId is not null ? UiStrings.ChatOpenSessionName : UiStrings.ChatAskNowName;
            _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, SubmitFollowUpPrompt);
            _cachedPrefixKey = string.Empty;
            _cachedPrefixMarkdown = string.Empty;
            _cachedPrefixItems = [];
            _activeTurnHeaderKey = string.Empty;
            _activeTurnHeaderCard = null;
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
            if (_disposed || !_isActive)
            {
                return;
            }

            _cachedPrefixKey = string.Empty;
            _cachedPrefixMarkdown = string.Empty;
            _cachedPrefixItems = [];
            _activeTurnHeaderKey = string.Empty;
            _activeTurnHeaderCard = null;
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
        var (activeSessionId, followUpForm) = EnsureActivatedAndRegistered();

        if (!string.IsNullOrWhiteSpace(activeSessionId))
        {
            _services.TaskManager.MarkSessionViewing(activeSessionId);
            RefreshView(rebuildCommands: true, suppressItemsChanged: true);
            followUpForm?.ActivateEnterToSend();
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
        var updateDetailsAndCommands = false;
        Details? nextDetails = null;
        IContextItem[]? nextCommands = null;

        lock (_refreshLock)
        {
            if (_disposed || !_isActive || string.IsNullOrWhiteSpace(_sessionId))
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

                var nextIcon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model, providerCfg);
                var nextAccent = IconCatalog.GetPageAccentColor(effectiveStatus, session.ProviderId, session.Model);
                var nextIsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
                UpdatePageChromeIfChangedLocked(session.Title, nextIcon, nextAccent, nextIsLoading);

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

                UpdateStreamingStatusLocked(effectiveStatus, live);
                EnsureFollowUpFormLocked().SyncSessionState();

                var imagesSignature = RichContentBuilder.BuildImagesStateSignature(_lastRenderedImages);
                var shouldRebuildCommands = rebuildCommands ||
                                            _lastBuiltCommandsStatus != effectiveStatus ||
                                            _lastBuiltTurnCount != session.TurnCount ||
                                            !string.Equals(_lastBuiltModel, session.Model, StringComparison.Ordinal) ||
                                            _lastBuiltPinned != session.IsPinned ||
                                            _lastBuiltUseMemory != session.UseMemory ||
                                            _lastBuiltUseWebSearch != session.UseWebSearch ||
                                            _lastBuiltUseReasoning != session.UseReasoning ||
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
                    _lastBuiltUseReasoning = session.UseReasoning;
                    _lastBuiltMemoryHitCount = memHitCount;
                    _lastBuiltHasReasoning = hasReasoning;
                    _lastBuiltReasoningCollapsed = collapseReasoning;
                    _lastBuiltImagesSignature = imagesSignature;

                    updateDetailsAndCommands = true;
                    nextDetails = null;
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
    }

    /// <summary>
    /// Releases live event subscriptions and heavy render caches when evicted or replaced in
    /// <see cref="SessionPageRegistry"/> without permanently bricking the page reference:
    /// if a lingering list/Dock/navigation item opens this page again, <see cref="GetContent"/>
    /// transparently reactivates and re-registers it.
    /// </summary>
    internal void Deactivate()
    {
        string? deactivatedSessionId;
        lock (_refreshLock)
        {
            if (_disposed || !_isActive)
            {
                return;
            }

            _isActive = false;
            deactivatedSessionId = _sessionId;
            ReleaseLiveStateLocked();
        }

        if (!string.IsNullOrWhiteSpace(deactivatedSessionId))
        {
            _services.EnterToSendService.ClearActiveComposer(deactivatedSessionId);
        }
    }

    public void Dispose()
    {
        string? disposedSessionId;
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isActive = false;
            disposedSessionId = _sessionId;
            ReleaseLiveStateLocked();
        }

        if (!string.IsNullOrWhiteSpace(disposedSessionId))
        {
            _services.EnterToSendService.ClearActiveComposer(disposedSessionId);
        }
    }

    private void ReleaseLiveStateLocked()
    {
        HideStreamingStatusLocked();
        if (_subscribed)
        {
            _subscribed = false;
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
            _services.RemoteImageCache.ImageUpdated -= OnRemoteImageUpdated;
        }

        _cachedPrefixKey = string.Empty;
        _cachedPrefixMarkdown = string.Empty;
        _cachedPrefixItems = [];
        _activeTurnHeaderKey = string.Empty;
        _activeTurnHeaderCard = null;
        _cardPool.Clear();
        _isStreamingLayoutActive = false;
        _lastStreamingText = string.Empty;
        _lastStaticMarkdown = string.Empty;
        _lastRenderedImages = [];
        _prefixHasPendingRemoteImages = false;
        _lastBuiltCommandsStatus = (SessionRunStatus)(-1);
        _lastBuiltImagesSignature = string.Empty;
        _followUpForm = null;
        _contentItems = [_markdownContent];
    }

    private InlineFollowUpForm EnsureFollowUpFormLocked() =>
        _followUpForm ??= new InlineFollowUpForm(_services, () => _sessionId, SubmitFollowUpPrompt);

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
        if (_subscribed || _disposed || !_isActive)
        {
            return;
        }

        _subscribed = true;
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
        _services.RemoteImageCache.ImageUpdated += OnRemoteImageUpdated;
    }

    private (string? SessionId, InlineFollowUpForm? FollowUpForm) EnsureActivatedAndRegistered()
    {
        string? sessionToRegister = null;
        string? activeSessionId = null;
        InlineFollowUpForm? form = null;

        lock (_refreshLock)
        {
            if (_disposed)
            {
                return (null, null);
            }

            if (_sessionId is not null || _deferredRequest is null)
            {
                if (!string.IsNullOrWhiteSpace(_sessionId))
                {
                    _isActive = true;
                    form = EnsureFollowUpFormLocked();
                    EnsureSubscribedLocked();
                    sessionToRegister = _sessionId;
                    activeSessionId = _sessionId;
                }
            }
            else
            {
                var req = _deferredRequest;
                _deferredRequest = null;
                _isActive = true;
                form = EnsureFollowUpFormLocked();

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
                    EnsureSubscribedLocked();

                    IsLoading = true;
                    _isWebFetching = true;
                    _markdownContent.Body = UiStrings.ChatFetchingWebpageMd(fetchUri.AbsoluteUri);
                    _contentItems = [_markdownContent, form];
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

                    sessionToRegister = webSession.Id;
                    activeSessionId = webSession.Id;
                }
                else
                {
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
                    EnsureSubscribedLocked();
                    sessionToRegister = session.Id;
                    activeSessionId = session.Id;
                }
            }
        }

        // Register outside _refreshLock to prevent lock-order inversions with SessionPageRegistry.
        if (!string.IsNullOrWhiteSpace(sessionToRegister))
        {
            _services.PageRegistry.RegisterOrReplace(sessionToRegister, this);
        }

        return (activeSessionId, form);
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
                    _cachedPrefixItems = RichContentBuilder.BuildStructuredMessages(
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
                            : null);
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

            var activeMsg = recentMessages[^1];
            var activeHeaderInfo = RichContentBuilder.BuildAssistantHeaderInfo(_services, session, activeMsg, isStreaming: true);
            var activeHeaderKey = $"{activeMsg.Id}|{activeHeaderInfo.ModelLabel}|{activeHeaderInfo.BrandIconUri}";
            var activeHeaderChanged = false;
            if (!string.Equals(_activeTurnHeaderKey, activeHeaderKey, StringComparison.Ordinal) || _activeTurnHeaderCard is null)
            {
                _activeTurnHeaderKey = activeHeaderKey;
                _activeTurnHeaderCard = RichContentBuilder.BuildStandaloneAssistantHeader(activeHeaderInfo, _cardPool);
                activeHeaderChanged = true;
            }

            // Stream active turn through native PlainTextContent (zero MarkdownTextBlock / InlineUIContainer
            // visual-tree teardown on streaming ticks, eliminating WinUI 3 LayoutCycleException 0x802B0014).
            // Full Adaptive Prose, VitePress code cards, reasoning panel, and citations render cleanly on completion.
            var nextStreamingText = MarkdownConversationFormatter.FormatStreamingPlainText(
                live.CurrentContent,
                live.CurrentReasoning,
                live.ElapsedMs,
                formatOptions.CollapseCompletedReasoning,
                live.ActiveToolStatus);
            if (!string.Equals(_lastStreamingText, nextStreamingText, StringComparison.Ordinal))
            {
                _lastStreamingText = nextStreamingText;
                _streamingContent.Text = nextStreamingText;
            }

            if (!_isStreamingLayoutActive || prefixRebuilt || activeHeaderChanged)
            {
                _lastRenderedImages = string.IsNullOrEmpty(_cachedPrefixMarkdown)
                    ? []
                    : MarkdownImageProcessor.ExtractAllImages(
                        _cachedPrefixMarkdown,
                        localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);

                var nextItems = new List<IContent>(_cachedPrefixItems.Count + 3);
                nextItems.AddRange(_cachedPrefixItems);
                if (_activeTurnHeaderCard is not null)
                {
                    nextItems.Add(_activeTurnHeaderCard);
                }

                nextItems.Add(_streamingContent);
                nextItems.Add(EnsureFollowUpFormLocked());
                _contentItems = [.. nextItems];
                _isStreamingLayoutActive = true;
                _lastStaticMarkdown = string.Empty;
                return true;
            }

            return false;
        }

        // Non-streaming / finalized state: always render structured messages so model brand logos appear cleanly.
        _prefixHasPendingRemoteImages = false;
        _activeTurnHeaderKey = string.Empty;
        _activeTurnHeaderCard = null;
        _lastStreamingText = string.Empty;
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

        var reasoningOverrideSig = _reasoningExpandedByMessageId.Count == 0
            ? string.Empty
            : string.Join(',', _reasoningExpandedByMessageId.OrderBy(static kv => kv.Key).Select(static kv => $"{kv.Key}:{(kv.Value ? 1 : 0)}"));
        var themeSig = SystemThemeDetector.IsSystemDarkTheme() ? "d" : "l";
        var staticCacheKey = $"{renderFlagSig}|{themeSig}|{reasoningOverrideSig}\n{fullMarkdown}";
        if (!_isStreamingLayoutActive && string.Equals(_lastStaticMarkdown, staticCacheKey, StringComparison.Ordinal))
        {
            return false;
        }

        _lastStaticMarkdown = staticCacheKey;
        _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
            fullMarkdown,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);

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
        if (structuredItems.Count == 0)
        {
            _markdownContent.Body = RichContentBuilder.PrepareProseForMarkdownContent(fullMarkdown, renderFlags);
            structuredItems.Add(_markdownContent);
        }

        structuredItems.Add(EnsureFollowUpFormLocked());
        _contentItems = [.. structuredItems];
        _isStreamingLayoutActive = false;
        return true;
    }

    private void UpdatePageChromeIfChangedLocked(
        string nextTitle,
        IconInfo nextIcon,
        OptionalColor nextAccent,
        bool nextIsLoading)
    {
        // Command Palette Toolkit's BaseObservable setters unconditionally raise cross-process COM PropChanged;
        // guard every chrome property so streaming deltas do not churn ShellPage header layout at 10Hz.
        if (!string.Equals(Title, nextTitle, StringComparison.Ordinal))
        {
            Title = nextTitle;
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
    }

    private static bool AreOptionalColorsEqual(OptionalColor a, OptionalColor b) =>
        a.HasValue == b.HasValue &&
        (!a.HasValue || (a.Color.A == b.Color.A && a.Color.R == b.Color.R && a.Color.G == b.Color.G && a.Color.B == b.Color.B));

    private void UpdateStreamingStatusLocked(SessionRunStatus effectiveStatus, ChatRuntimeSnapshot? live)
    {
        var isStreaming = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var isViewingThis = string.Equals(_services.TaskManager.CurrentlyViewingSessionId, _sessionId, StringComparison.Ordinal);

        if (isStreaming && isViewingThis)
        {
            string text;
            var currentTool = live?.ActiveToolStatus;
            if (effectiveStatus == SessionRunStatus.Pending || live is null)
            {
                text = UiStrings.ChatConnectingStatus;
            }
            else if (!string.IsNullOrWhiteSpace(currentTool))
            {
                text = UiStrings.ChatToolActiveStatus(currentTool, IconCatalog.FormatElapsedSeconds(live.ElapsedMs));
            }
            else
            {
                text = UiStrings.ChatStreamingStatus(live.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(live.ElapsedMs));
            }

            var nowTick = Environment.TickCount64;
            var toolChanged = !string.Equals(_lastStatusToolText, currentTool, StringComparison.Ordinal);
            var shouldUpdateMessage = !_statusShown ||
                                      toolChanged ||
                                      (nowTick - _lastStatusUpdateTickMs >= 500 &&
                                       !string.Equals(_lastStatusMessageText, text, StringComparison.Ordinal));
            if (shouldUpdateMessage)
            {
                _lastStatusToolText = currentTool;
                _lastStatusMessageText = text;
                _lastStatusUpdateTickMs = nowTick;
                _streamingStatusMessage.Message = text;
            }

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
        _lastStatusMessageText = string.Empty;
        _lastStatusToolText = null;
        _lastStatusUpdateTickMs = 0;
        try
        {
            ExtensionHost.HideStatus(_streamingStatusMessage);
        }
        catch
        {
        }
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
            if (_disposed || !_isActive || string.IsNullOrWhiteSpace(_sessionId))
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
            if (_disposed || !_isActive || string.IsNullOrWhiteSpace(_sessionId))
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

    private void SubmitFollowUpPrompt(string prompt, bool clearViaCardReset)
    {
        string? sessionId;
        InlineFollowUpForm activeForm;
        var needsRegistryRegister = false;
        lock (_refreshLock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(_sessionId))
            {
                return;
            }

            // Seamlessly reactivate if this page was evicted while still displayed in UI
            if (!_isActive)
            {
                _isActive = true;
                EnsureSubscribedLocked();
                needsRegistryRegister = true;
            }

            sessionId = _sessionId;
            if (clearViaCardReset || _followUpForm is null)
            {
                _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, SubmitFollowUpPrompt);
            }

            // Prepare streaming transition BEFORE StartPrompt so StartPrompt's Pending notification
            // triggers exactly ONE RaiseItemsChanged (never back-to-back rebuilds).
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            activeForm = _followUpForm;
        }

        if (needsRegistryRegister)
        {
            _services.PageRegistry.RegisterOrReplace(sessionId, this);
        }

        _services.EnterToSendService.NotifyPromptSubmitted(sessionId);
        _services.TaskManager.MarkSessionViewing(sessionId);
        activeForm.ActivateEnterToSend();
        _services.TaskManager.StartPrompt(sessionId, prompt);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (_disposed || !_isActive || string.IsNullOrWhiteSpace(_sessionId))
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
