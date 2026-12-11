using System;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ChatSessionPage : ContentPage, IDisposable
{
    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new("正在加载对话…");
    private readonly Lock _refreshLock = new();
    private InlineFollowUpForm _followUpForm;
    private string? _sessionId;
    private string? _pendingFallbackPrompt;
    private SessionRunStatus _lastBuiltCommandsStatus = (SessionRunStatus)(-1);
    private int _lastBuiltTurnCount = -1;
    private string _lastBuiltModel = string.Empty;
    private bool _lastBuiltPinned;
    private bool _disposed;

    public ChatSessionPage(AppServices services, string sessionId)
    {
        _services = services;
        _sessionId = sessionId;
        Id = $"quickask.session.{sessionId}";
        Name = "打开会话";

        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
        RefreshView(rebuildCommands: true);
    }

    private ChatSessionPage(AppServices services, string pendingFallbackPrompt, bool isFallbackFactory)
    {
        _ = isFallbackFactory;
        _services = services;
        _pendingFallbackPrompt = pendingFallbackPrompt;
        Id = $"quickask.fallback.ask.{Guid.NewGuid():N}";
        Name = "立即提问";
        Title = IconCatalog.FormatShortTitle(pendingFallbackPrompt, 18);
        Icon = IconCatalog.QuickAsk;

        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
    }

    public static ChatSessionPage CreateForFallbackPrompt(AppServices services, string prompt) =>
        new(services, prompt, isFallbackFactory: true);

    public string? SessionId => _sessionId;

    public override IContent[] GetContent()
    {
        EnsureFallbackStartedIfNeeded();

        if (!string.IsNullOrWhiteSpace(_sessionId))
        {
            _services.TaskManager.MarkSessionViewing(_sessionId);
            RefreshView(rebuildCommands: true);
        }

        return [_markdownContent, _followUpForm];
    }

    public void RefreshView(bool rebuildCommands)
    {
        lock (_refreshLock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(_sessionId))
            {
                return;
            }

            var session = _services.Repository.GetSession(_sessionId);
            if (session is null)
            {
                Title = "会话已删除";
                IsLoading = false;
                _markdownContent.Body = "该会话已被删除。";
                Commands = [];
                return;
            }

            var global = _services.SettingsManager.GetSnapshot();
            var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
            var effectiveStatus = live?.Status ?? session.Status;

            var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_sessionId, global.MaxRenderedTurns);
            var contextMessages = _services.Repository.GetMessagesForContext(_sessionId, session.ContextBoundaryId, global.MaxContextTurns);
            var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global);

            Title = session.Title;
            Icon = IconCatalog.GetStatusOrProviderIcon(effectiveStatus, session.ProviderId);
            IsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;

            _markdownContent.Body = MarkdownConversationFormatter.FormatConversation(
                session,
                recentMessages,
                live,
                stats,
                global.MaxRenderedTurns,
                code => _services.MermaidRenderer.GetOrQueueRender(code, global));

            var shouldRebuildCommands = rebuildCommands ||
                                        _lastBuiltCommandsStatus != effectiveStatus ||
                                        _lastBuiltTurnCount != session.TurnCount ||
                                        !string.Equals(_lastBuiltModel, session.Model, StringComparison.Ordinal) ||
                                        _lastBuiltPinned != session.IsPinned;

            if (shouldRebuildCommands)
            {
                _lastBuiltCommandsStatus = effectiveStatus;
                _lastBuiltTurnCount = session.TurnCount;
                _lastBuiltModel = session.Model;
                _lastBuiltPinned = session.IsPinned;
                Commands = SessionCommandBuilder.BuildSessionCommands(
                    _services,
                    session,
                    effectiveStatus,
                    () => RefreshView(rebuildCommands: true));
            }
        }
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
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
        }
    }

    private void OnDiagramRendered()
    {
        if (!_disposed && !string.IsNullOrWhiteSpace(_sessionId))
        {
            RefreshView(rebuildCommands: false);
        }
    }

    private void EnsureFallbackStartedIfNeeded()
    {
        lock (_refreshLock)
        {
            if (_sessionId is not null || string.IsNullOrWhiteSpace(_pendingFallbackPrompt))
            {
                return;
            }

            var prompt = _pendingFallbackPrompt;
            _pendingFallbackPrompt = null;
            var session = _services.TaskManager.CreateQuickSessionAndSend(prompt);
            _sessionId = session.Id;
            Id = $"quickask.session.{session.Id}";
        }
    }

    private void OnFollowUpSubmitted()
    {
        // Recreate follow-up form cleanly so the input box resets after submission
        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
        RefreshView(rebuildCommands: true);
        RaiseItemsChanged();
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
