using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class NewSessionPage : ContentPage, IDisposable
{
    private static readonly Dictionary<string, (string Title, string Prompt)> SystemPromptPresets = new(StringComparer.Ordinal)
    {
        ["default"] = ("使用全局默认 System Prompt", string.Empty),
        ["coder"] = ("资深软件工程师", "你是一名资深全栈与系统架构工程师。请提供准确、可直接运行的代码示例、清晰的边界条件说明与最佳实践，避免冗余废话。"),
        ["translator"] = ("专业中英互译与润色", "你是一名专业技术与商务翻译专家。自动识别输入语言进行自然地道的中英互译，保留专业术语与原有 Markdown 结构。"),
        ["summarizer"] = ("结构化总结与要点提炼", "请用清晰的分层要点、结论先行的方式总结用户输入的内容，必要时给出对比表格与行动建议。"),
        ["analyst"] = ("严谨分析与方案评审", "请以批判性思维拆解问题，从架构、性能、安全、边界条件与可维护性多个维度给出具体可落地的评估。"),
    };

    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new(string.Empty);
    private readonly Lock _lock = new();
    private NewSessionCardForm _createForm;
    private InlineFollowUpForm _followUpForm;
    private string? _activeSessionId;
    private bool? _collapseReasoningOverride;
    private SessionRunStatus _lastCmdStatus = (SessionRunStatus)(-1);
    private int _lastCmdTurns = -1;
    private bool _lastCmdHasReasoning;
    private bool _lastCmdReasoningCollapsed;
    private bool _lastCmdUseWebSearch = true;
    private SessionRunStatus _lastScrollTrackedStatus = (SessionRunStatus)(-1);
    private long _lastScrollTrackedMessageId = -1;
    private bool _disposed;

    public NewSessionPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.new";
        Name = "新建会话";
        Title = "新建 AI 会话";
        Icon = IconCatalog.NewSession;

        _createForm = new NewSessionCardForm(_services, OnSessionCreated);
        _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
    }

    public override IContent[] GetContent()
    {
        IContent[] result;
        string? streamingSessionId = null;
        string? streamingTitle = null;

        lock (_lock)
        {
            if (_activeSessionId is null)
            {
                _services.TaskManager.MarkSessionDismissed();
                _createForm = new NewSessionCardForm(_services, OnSessionCreated);
                Title = "新建 AI 会话";
                Icon = IconCatalog.NewSession;
                IsLoading = false;
                Details = null;
                Commands =
                [
                    new CommandContextItem(new ProviderConfigListPage(_services))
                    {
                        Title = "模型与 API 配置",
                        Icon = IconCatalog.ProviderConfig,
                        RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
                    },
                ];
                return [_createForm];
            }

            _services.TaskManager.MarkSessionViewing(_activeSessionId);
            _ = RefreshActiveSessionLocked(rebuildCommands: true);
            var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
            if (live is not null && live.Status is SessionRunStatus.Pending or SessionRunStatus.Streaming)
            {
                streamingSessionId = _activeSessionId;
                streamingTitle = Title;
            }

            result = [_markdownContent, _followUpForm];
        }

        if (streamingSessionId is not null)
        {
            _services.AutoScrollService.NotifyStreamStartedOrOpened(streamingSessionId, streamingTitle);
        }

        return result;
    }

    public void ResetToCreateForm()
    {
        string? previousSessionId;
        lock (_lock)
        {
            previousSessionId = _activeSessionId;
            _activeSessionId = null;
            _collapseReasoningOverride = null;
            _lastCmdStatus = (SessionRunStatus)(-1);
            _lastCmdTurns = -1;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _createForm = new NewSessionCardForm(_services, OnSessionCreated);
            Title = "新建 AI 会话";
            Icon = IconCatalog.NewSession;
            IsLoading = false;
            Details = null;
        }

        _services.AutoScrollService.ClearSession(previousSessionId);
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
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
        }
    }

    private void ToggleReasoningExpanded()
    {
        StreamScrollNotice scrollNotice;
        lock (_lock)
        {
            var current = _collapseReasoningOverride ?? _services.SettingsManager.GetSnapshot().CollapseReasoningWhenDone;
            _collapseReasoningOverride = !current;
            scrollNotice = RefreshActiveSessionLocked(rebuildCommands: true);
        }

        _services.AutoScrollService.Dispatch(scrollNotice);
    }

    private void OnDiagramRendered()
    {
        var scrollNotice = default(StreamScrollNotice);
        lock (_lock)
        {
            if (!_disposed && _activeSessionId is not null)
            {
                scrollNotice = RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }

        _services.AutoScrollService.Dispatch(scrollNotice);
    }

    private void OnSessionCreated(string sessionId)
    {
        string? pageTitle;
        bool isRunning;
        lock (_lock)
        {
            _activeSessionId = sessionId;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
            _services.TaskManager.MarkSessionViewing(sessionId);
            _ = RefreshActiveSessionLocked(rebuildCommands: true);
            pageTitle = Title;
            isRunning = _services.TaskManager.IsSessionRunning(sessionId);
        }

        RaiseItemsChanged();
        if (isRunning)
        {
            _services.AutoScrollService.NotifyStreamStartedOrOpened(sessionId, pageTitle);
        }
    }

    private void OnFollowUpSubmitted()
    {
        string? sessionId;
        string? pageTitle;
        lock (_lock)
        {
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
            _ = RefreshActiveSessionLocked(rebuildCommands: true);
            sessionId = _activeSessionId;
            pageTitle = Title;
        }

        RaiseItemsChanged();
        _services.AutoScrollService.NotifyStreamStartedOrOpened(sessionId, pageTitle);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        var scrollNotice = default(StreamScrollNotice);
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

            scrollNotice = RefreshActiveSessionLocked(rebuildCommands: !info.IsContentDelta);
        }

        _services.AutoScrollService.Dispatch(scrollNotice);
    }

    private StreamScrollNotice RefreshActiveSessionLocked(bool rebuildCommands)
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
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            Title = "新建 AI 会话";
            IsLoading = false;
            Details = null;
            return new StreamScrollNotice(StreamScrollEventKind.ClearSession, deletedId);
        }

        var global = _services.SettingsManager.GetSnapshot();
        var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
        var effectiveStatus = live?.Status ?? session.Status;
        var collapseReasoning = _collapseReasoningOverride ?? global.CollapseReasoningWhenDone;

        var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_activeSessionId, global.MaxRenderedTurns);
        var contextMessages = _services.Repository.GetMessagesForContext(_activeSessionId, session.ContextBoundaryId, global.MaxContextTurns);
        var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global);
        var hasReasoning = !string.IsNullOrWhiteSpace(live?.CurrentReasoning) ||
                           recentMessages.Any(m => !string.IsNullOrWhiteSpace(m.ReasoningContent));

        Title = session.Title;
        Icon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model);
        AccentColor = IconCatalog.GetPageAccentColor(effectiveStatus, session.ProviderId, session.Model);
        IsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;

        var formatOptions = new ConversationFormatOptions(
            CollapseCompletedReasoning: collapseReasoning,
            IncludeInlineHeader: false,
            IncludeInlineStreamingStatus: false,
            ShowMermaidSourceWhenRendered: false);

        _markdownContent.Body = MarkdownConversationFormatter.FormatConversation(
            session,
            recentMessages,
            live,
            stats,
            global.MaxRenderedTurns,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global),
            formatOptions);

        if (rebuildCommands ||
            _lastCmdStatus != effectiveStatus ||
            _lastCmdTurns != session.TurnCount ||
            _lastCmdHasReasoning != hasReasoning ||
            _lastCmdReasoningCollapsed != collapseReasoning ||
            _lastCmdUseWebSearch != session.UseWebSearch)
        {
            _lastCmdStatus = effectiveStatus;
            _lastCmdTurns = session.TurnCount;
            _lastCmdHasReasoning = hasReasoning;
            _lastCmdReasoningCollapsed = collapseReasoning;
            _lastCmdUseWebSearch = session.UseWebSearch;

            var statusTag = IconCatalog.CreateStatusTag(effectiveStatus, live);
            var tags = new List<ITag>();
            if (statusTag is not null)
            {
                tags.Add(statusTag);
            }

            tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));
            Details = new Details
            {
                Title = session.Title,
                HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
                Body = $"上下文携带 **{stats.ActiveTurns}/{stats.MaxTurns} 轮**（~{stats.EstimatedTokens} tokens）。",
                Size = ContentSize.Small,
                Metadata =
                [
                    new DetailsElement
                    {
                        Key = "状态与模型",
                        Data = new DetailsTags { Tags = [.. tags] },
                    },
                ],
            };

            var newSessionCmd = new AnonymousCommand(ResetToCreateForm)
            {
                Name = "再新建一个会话",
                Icon = IconCatalog.NewSession,
                Result = CommandResult.KeepOpen(),
            };

            Commands = SessionCommandBuilder.BuildSessionCommands(
                _services,
                session,
                effectiveStatus,
                () =>
                {
                    StreamScrollNotice notice;
                    lock (_lock)
                    {
                        notice = RefreshActiveSessionLocked(rebuildCommands: true);
                    }

                    _services.AutoScrollService.Dispatch(notice);
                },
                onDeleted: ResetToCreateForm,
                newQuickAskCommand: newSessionCmd,
                hasReasoningContent: hasReasoning,
                isReasoningCollapsed: collapseReasoning,
                onToggleReasoning: ToggleReasoningExpanded);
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
                    LayoutRebuilt: false);
            }
        }

        _lastScrollTrackedStatus = effectiveStatus;
        _lastScrollTrackedMessageId = activeMessageId;
        return scrollNotice;
    }

    private sealed partial class NewSessionCardForm : FormContent
    {
        private readonly AppServices _services;
        private readonly Action<string> _onCreated;

        public NewSessionCardForm(AppServices services, Action<string> onCreated)
        {
            _services = services;
            _onCreated = onCreated;

            var global = _services.SettingsManager.GetSnapshot();
            var configs = _services.Repository.GetAllProviderConfigs().Where(c => c.Enabled).ToList();
            var modelChoices = new List<string>();
            var defaultVal = string.Empty;

            foreach (var cfg in configs)
            {
                foreach (var resolved in cfg.GetResolvedEnabledModels(_services.ModelCatalog, global))
                {
                    var m = resolved.Id;
                    var val = $"{cfg.ProviderId}||{m}";
                    if (string.IsNullOrEmpty(defaultVal) &&
                        string.Equals(cfg.ProviderId, global.DefaultProviderId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(m, cfg.DefaultModel, StringComparison.OrdinalIgnoreCase))
                    {
                        defaultVal = val;
                    }

                    var label = $"{cfg.GetShortDisplayTag()} · {resolved.DisplayName.Value}";
                    modelChoices.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(label)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(val)}}" }""");
                }
            }

            if (string.IsNullOrEmpty(defaultVal) && configs.Count > 0)
            {
                defaultVal = $"{configs[0].ProviderId}||{configs[0].DefaultModel}";
            }

            var presetChoices = SystemPromptPresets
                .Select(kv => $$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(kv.Value.Title)}}", "value": "{{kv.Key}}" }""");

            // Progressive disclosure via Action.ToggleVisibility keeps first screen calm while
            // ensuring all optional inputs inside the same card are submitted cleanly.
            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "firstPrompt",
                            "label": "首轮问题（可选，填写后创建并立即流式回答）",
                            "placeholder": "可直接输入第一个问题，或留空先进入空会话…",
                            "isMultiline": true
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "providerModel",
                            "label": "AI 服务商与模型",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(defaultVal)}}",
                            "choices": [
                                {{string.Join(",\n", modelChoices)}}
                            ]
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "promptPreset",
                            "label": "角色预设",
                            "style": "compact",
                            "value": "default",
                            "choices": [
                                {{string.Join(",\n", presetChoices)}}
                            ]
                        },
                        {
                            "type": "Container",
                            "id": "advancedSection",
                            "isVisible": false,
                            "style": "emphasis",
                            "spacing": "Medium",
                            "items": [
                                {
                                    "type": "Input.Text",
                                    "id": "title",
                                    "label": "自定义会话标题（可选）",
                                    "placeholder": "留空将在首轮提问后自动生成"
                                },
                                {
                                    "type": "Input.Text",
                                    "id": "customSystemPrompt",
                                    "label": "自定义 System Prompt（填写后覆盖上方预设）",
                                    "placeholder": "例如：请始终用中文简明回答，代码使用 C# 13…",
                                    "isMultiline": true
                                }
                            ]
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "创建并进入会话",
                            "style": "positive"
                        },
                        {
                            "type": "Action.ToggleVisibility",
                            "title": "高级选项（标题 / System Prompt）",
                            "targetElements": [ "advancedSection" ]
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var selected = obj?["providerModel"]?.ToString() ?? string.Empty;
            var title = obj?["title"]?.ToString()?.Trim();
            var presetKey = obj?["promptPreset"]?.ToString() ?? "default";
            var customPrompt = obj?["customSystemPrompt"]?.ToString()?.Trim();
            var firstPrompt = obj?["firstPrompt"]?.ToString()?.Trim();

            string? providerId = null;
            string? model = null;
            var parts = selected.Split("||", StringSplitOptions.None);
            if (parts.Length == 2)
            {
                providerId = parts[0];
                model = parts[1];
            }

            string? resolvedSystemPrompt = null;
            if (!string.IsNullOrWhiteSpace(customPrompt))
            {
                resolvedSystemPrompt = customPrompt;
            }
            else if (SystemPromptPresets.TryGetValue(presetKey, out var preset) && !string.IsNullOrWhiteSpace(preset.Prompt))
            {
                resolvedSystemPrompt = preset.Prompt;
            }

            var session = _services.TaskManager.CreateSession(
                providerId: providerId,
                model: model,
                title: title,
                systemPrompt: resolvedSystemPrompt,
                isTemporary: false);

            if (!string.IsNullOrWhiteSpace(firstPrompt))
            {
                _services.TaskManager.StartPrompt(session.Id, firstPrompt);
            }

            _onCreated(session.Id);
            return CommandResult.KeepOpen();
        }
    }
}
