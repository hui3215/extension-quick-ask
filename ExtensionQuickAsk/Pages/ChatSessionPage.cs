using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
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
    IReadOnlyList<ChatAttachment>? Attachments = null);

internal sealed partial class ChatSessionPage : ContentPage, IDisposable
{
    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new("正在加载对话…");
    private readonly Lock _refreshLock = new();
    private readonly StatusMessage _streamingStatusMessage = new()
    {
        State = MessageState.Info,
        Progress = new ProgressState { IsIndeterminate = true },
    };

    private InlineFollowUpForm _followUpForm;
    private string? _sessionId;
    private DeferredPromptRequest? _deferredRequest;
    private bool _subscribed;
    private bool _statusShown;
    private bool? _collapseReasoningOverride;
    private long _mermaidRevision;

    // Stable historical prefix cache to avoid rescanning Mermaid regexes on every streaming tick
    private string _cachedPrefixKey = string.Empty;
    private string _cachedPrefixMarkdown = string.Empty;

    private SessionRunStatus _lastBuiltCommandsStatus = (SessionRunStatus)(-1);
    private int _lastBuiltTurnCount = -1;
    private string _lastBuiltModel = string.Empty;
    private bool _lastBuiltPinned;
    private bool _lastBuiltHasReasoning;
    private bool _lastBuiltReasoningCollapsed;
    private bool _disposed;

    public ChatSessionPage(AppServices services, string sessionId)
    {
        _services = services;
        _sessionId = sessionId;
        Id = $"quickask.session.{sessionId}";
        Name = "打开会话";

        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
        EnsureSubscribedLocked();
        RefreshView(rebuildCommands: true);
    }

    private ChatSessionPage(AppServices services, DeferredPromptRequest deferredRequest)
    {
        _services = services;
        _deferredRequest = deferredRequest;
        Id = $"quickask.deferred.{Guid.NewGuid():N}";
        Name = "立即提问";
        Title = IconCatalog.FormatShortTitle(
            string.IsNullOrWhiteSpace(deferredRequest.Prompt) ? "剪贴板提问" : deferredRequest.Prompt,
            18);
        Icon = deferredRequest.ProviderId is not null
            ? IconCatalog.GetProviderIcon(deferredRequest.ProviderId)
            : IconCatalog.QuickAsk;

        // Zero event subscriptions in constructor: discarded keystroke previews are immediately GC-eligible.
        _followUpForm = new InlineFollowUpForm(_services, () => _sessionId, OnFollowUpSubmitted);
    }

    public static ChatSessionPage CreateForDeferredPrompt(AppServices services, DeferredPromptRequest request) =>
        new(services, request);

    public string? SessionId => _sessionId;

    public override IContent[] GetContent()
    {
        EnsureDeferredStartedAndSubscribed();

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
                HideStreamingStatusLocked();
                Title = "会话已删除";
                IsLoading = false;
                Details = null;
                _markdownContent.Body = "该会话已被删除。";
                Commands = [];
                return;
            }

            var global = _services.SettingsManager.GetSnapshot();
            var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
            var effectiveStatus = live?.Status ?? session.Status;
            var collapseReasoning = _collapseReasoningOverride ?? global.CollapseReasoningWhenDone;

            var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_sessionId, global.MaxRenderedTurns);
            var contextMessages = _services.Repository.GetMessagesForContext(_sessionId, session.ContextBoundaryId, global.MaxContextTurns);
            var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global);

            var hasReasoning = !string.IsNullOrWhiteSpace(live?.CurrentReasoning) ||
                               recentMessages.Any(m => !string.IsNullOrWhiteSpace(m.ReasoningContent));

            Title = session.Title;
            Icon = IconCatalog.GetStatusOrProviderIcon(effectiveStatus, session.ProviderId);
            AccentColor = IconCatalog.GetPageAccentColor(effectiveStatus, session.ProviderId);
            IsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;

            var formatOptions = new ConversationFormatOptions(
                CollapseCompletedReasoning: collapseReasoning,
                IncludeInlineHeader: false,
                IncludeInlineStreamingStatus: false,
                ShowMermaidSourceWhenRendered: false);

            _markdownContent.Body = BuildConversationMarkdownLocked(
                session,
                recentMessages,
                live,
                stats,
                global,
                formatOptions);

            UpdateStreamingStatusLocked(effectiveStatus, live);

            var shouldRebuildCommands = rebuildCommands ||
                                        _lastBuiltCommandsStatus != effectiveStatus ||
                                        _lastBuiltTurnCount != session.TurnCount ||
                                        !string.Equals(_lastBuiltModel, session.Model, StringComparison.Ordinal) ||
                                        _lastBuiltPinned != session.IsPinned ||
                                        _lastBuiltHasReasoning != hasReasoning ||
                                        _lastBuiltReasoningCollapsed != collapseReasoning;

            if (shouldRebuildCommands)
            {
                _lastBuiltCommandsStatus = effectiveStatus;
                _lastBuiltTurnCount = session.TurnCount;
                _lastBuiltModel = session.Model;
                _lastBuiltPinned = session.IsPinned;
                _lastBuiltHasReasoning = hasReasoning;
                _lastBuiltReasoningCollapsed = collapseReasoning;

                Details = BuildSessionDetails(session, effectiveStatus, live, stats, hasReasoning, collapseReasoning);
                Commands = SessionCommandBuilder.BuildSessionCommands(
                    _services,
                    session,
                    effectiveStatus,
                    () => RefreshView(rebuildCommands: true),
                    hasReasoningContent: hasReasoning,
                    isReasoningCollapsed: collapseReasoning,
                    onToggleReasoning: ToggleReasoningExpanded);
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
            HideStreamingStatusLocked();
            if (_subscribed)
            {
                _subscribed = false;
                _services.TaskManager.SessionUpdated -= OnSessionUpdated;
                _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
            }
        }
    }

    private void ToggleReasoningExpanded()
    {
        lock (_refreshLock)
        {
            var current = _collapseReasoningOverride ?? _services.SettingsManager.GetSnapshot().CollapseReasoningWhenDone;
            _collapseReasoningOverride = !current;
            _cachedPrefixKey = string.Empty;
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
                if (clip.ImageAttachment is not null)
                {
                    attachments.Add(clip.ImageAttachment);
                }

                if (!string.IsNullOrWhiteSpace(clip.Text))
                {
                    finalPrompt = string.IsNullOrWhiteSpace(finalPrompt)
                        ? $"请分析以下剪贴板内容：\n\n```\n{clip.Text}\n```"
                        : $"{finalPrompt}\n\n---\n剪贴板文本：\n```\n{clip.Text}\n```";
                }
            }

            if (string.IsNullOrWhiteSpace(finalPrompt) && attachments.Count == 0)
            {
                finalPrompt = "你好，请问有什么我可以协助的？";
            }

            var session = _services.TaskManager.CreateQuickSessionAndSend(
                finalPrompt,
                req.ProviderId,
                req.Model,
                req.SystemPrompt,
                attachments.Count > 0 ? attachments : null);

            _sessionId = session.Id;
            Id = $"quickask.session.{session.Id}";
            _services.PageRegistry.RegisterOrReplace(session.Id, this);
            EnsureSubscribedLocked();
        }
    }

    private string BuildConversationMarkdownLocked(
        ChatSession session,
        IReadOnlyList<ChatMessage> recentMessages,
        ChatRuntimeSnapshot? live,
        ContextWindowStats stats,
        GlobalChatSettings global,
        ConversationFormatOptions formatOptions)
    {
        // During active streaming, cache the formatted prefix of all older stable messages
        // so we don't re-run Mermaid regex scans on every streaming delta tick.
        if (live is not null && recentMessages.Count > 1 && recentMessages[^1].Id == live.ActiveMessageId)
        {
            var stableCount = recentMessages.Count - 1;
            var lastStable = recentMessages[stableCount - 1];
            var key = $"{session.Id}|{session.TurnCount}|{global.MaxRenderedTurns}|{stableCount}|{lastStable.Id}|{lastStable.UpdatedAtUtc}|{formatOptions.CollapseCompletedReasoning}|{_mermaidRevision}";

            if (!string.Equals(_cachedPrefixKey, key, StringComparison.Ordinal))
            {
                var prefixBuilder = new StringBuilder(1024);
                if (session.TurnCount > global.MaxRenderedTurns)
                {
                    prefixBuilder.Append("> *已显示最近 ").Append(global.MaxRenderedTurns).Append(" / ").Append(session.TurnCount)
                        .Append(" 轮对话 · 按 `Ctrl+H` 检索完整历史*\n\n");
                }

                var stableSlice = new ChatMessage[stableCount];
                for (var i = 0; i < stableCount; i++)
                {
                    stableSlice[i] = recentMessages[i];
                }

                prefixBuilder.Append(MarkdownConversationFormatter.FormatMessagesSegment(
                    session,
                    stableSlice,
                    liveSnapshot: null,
                    code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                    formatOptions));

                _cachedPrefixKey = key;
                _cachedPrefixMarkdown = prefixBuilder.ToString();
            }

            var activeSegment = MarkdownConversationFormatter.FormatMessagesSegment(
                session,
                [recentMessages[^1]],
                live,
                code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                formatOptions);

            return _cachedPrefixMarkdown + activeSegment;
        }

        return MarkdownConversationFormatter.FormatConversation(
            session,
            recentMessages,
            live,
            stats,
            global.MaxRenderedTurns,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global),
            formatOptions);
    }

    private void UpdateStreamingStatusLocked(SessionRunStatus effectiveStatus, ChatRuntimeSnapshot? live)
    {
        var isStreaming = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var isViewingThis = string.Equals(_services.TaskManager.CurrentlyViewingSessionId, _sessionId, StringComparison.Ordinal);

        if (isStreaming && isViewingThis)
        {
            var text = effectiveStatus == SessionRunStatus.Pending || live is null
                ? "正在连接模型并等待首字返回…"
                : $"生成中 · 已输出 {live.TotalGeneratedChars} 字 · {IconCatalog.FormatElapsedSeconds(live.ElapsedMs)} · 按 Esc 转后台 / Enter 停止";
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
            bodySb.Append("> **[最近错误]** ").Append(session.LastError);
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
            bodySb.Append("按 `Enter` 极速追问，`Ctrl+Shift+C` 复制完整回复，`Ctrl+Shift+K` 复制代码块，`Ctrl+M` 切换模型。");
        }

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = "状态与模型",
                Data = new DetailsTags { Tags = [.. tags] },
            },
            new DetailsElement
            {
                Key = "上下文窗口",
                Data = new DetailsLink { Text = $"{stats.ActiveTurns}/{stats.MaxTurns} 轮 · ~{stats.EstimatedTokens} tokens" },
            },
            new DetailsElement
            {
                Key = "历史轮次",
                Data = new DetailsLink { Text = $"共 {session.TurnCount} 轮（{session.MessageCount} 条消息）" },
            },
        };

        if (hasReasoning)
        {
            metadata.Add(new DetailsElement
            {
                Key = "思考链显示",
                Data = new DetailsLink { Text = collapseReasoning ? "已折叠（Ctrl+Shift+T 展开）" : "已展开（Ctrl+Shift+T 收起）" },
            });
        }

        metadata.Add(new DetailsElement { Data = new DetailsSeparator() });
        metadata.Add(new DetailsElement
        {
            Key = "最近更新",
            Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
        });

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetProviderIcon(session.ProviderId),
            Body = bodySb.ToString(),
            Size = ContentSize.Small,
            Metadata = [.. metadata],
        };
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

    private void OnFollowUpSubmitted()
    {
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
