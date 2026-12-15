using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Commands;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Dock;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk;

public partial class ExtensionQuickAskCommandsProvider : CommandProvider
{
    private const string SessionIdPrefix = "quickask.session.";

    private readonly AppServices _services;
    private readonly QuickAskLauncherPage _quickAskLauncherPage;
    private readonly QuickAskPage _quickAskFormPage;
    private readonly NewSessionPage _newSessionPage;
    private readonly SessionsListPage _sessionsListPage;
    private readonly ActiveTasksPage _activeTasksPage;
    private readonly ClearSessionPickerPage _clearSessionPickerPage;
    private readonly ProviderConfigListPage _providerConfigPage;
    private readonly ToolsListPage _toolsListPage;
    private readonly TokenUsageStatsPage _tokenUsageStatsPage;
    private readonly MemoriesListPage _memoriesListPage;
    private readonly TodoListPage _todoListPage;
    private readonly SwitchModelPage _switchDefaultModelPage;
    private readonly ClearAllSessionsCommand _clearAllCommand;
    private readonly CommandItem _continueRecentItem;
    private readonly CommandItem _tokenUsageItem;
    private readonly CommandItem _memoriesItem;
    private readonly CommandItem _todoItem;
    private readonly QuickAskFallbackItem _fallbackAskItem;
    private readonly AiChatDockManager _dockManager;
    private readonly ICommandItem[] _topLevelCommands;
    private readonly IFallbackCommandItem[] _fallbackCommands;
    private bool _disposed;

    public ExtensionQuickAskCommandsProvider()
        : this(new AppServices())
    {
    }

    internal ExtensionQuickAskCommandsProvider(AppServices services)
    {
        _services = services;
        Id = "com.quickask.aichat";
        DisplayName = "AI Chat（快捷 AI 对话）";
        Icon = IconCatalog.AppBrand;
        Settings = _services.SettingsManager.Settings;

        _quickAskLauncherPage = new QuickAskLauncherPage(_services);
        _quickAskFormPage = new QuickAskPage(_services);
        _newSessionPage = new NewSessionPage(_services);
        _sessionsListPage = new SessionsListPage(_services);
        _activeTasksPage = new ActiveTasksPage(_services);
        _clearSessionPickerPage = new ClearSessionPickerPage(_services);
        _providerConfigPage = new ProviderConfigListPage(_services);
        _toolsListPage = new ToolsListPage(_services);
        _tokenUsageStatsPage = new TokenUsageStatsPage(_services, RefreshTokenUsageItem, subscribeLiveEvents: true);
        _memoriesListPage = new MemoriesListPage(_services, RefreshMemoriesItem, subscribeLiveEvents: true);
        _todoListPage = new TodoListPage(_services, RefreshTodoItem, subscribeLiveEvents: true);
        _switchDefaultModelPage = new SwitchModelPage(_services, sessionId: null);
        _fallbackAskItem = new QuickAskFallbackItem(_services);

        _dockManager = new AiChatDockManager(
            _services,
            _quickAskLauncherPage,
            _quickAskFormPage,
            _sessionsListPage,
            _activeTasksPage,
            _providerConfigPage,
            _tokenUsageStatsPage,
            _memoriesListPage,
            _todoListPage);

        _clearAllCommand = new ClearAllSessionsCommand(_services, () =>
        {
            _dockManager.RefreshDockState();
            RefreshContinueRecentItem();
        });

        _continueRecentItem = new CommandItem(_quickAskLauncherPage)
        {
            Title = "继续最近 AI 对话",
            Subtitle = "尚无历史会话，按 Enter 发起快速提问",
            Icon = IconCatalog.Sessions,
        };

        _tokenUsageItem = new CommandItem(_tokenUsageStatsPage)
        {
            Title = "AI Token 用量统计",
            Subtitle = "今日 0 Tokens · 本月 0 Tokens",
            Icon = IconCatalog.TokenStats,
        };

        _memoriesItem = new CommandItem(_memoriesListPage)
        {
            Title = "AI 长期记忆库 · Memory",
            Subtitle = "暂无长期记忆 · 按 Enter 新建或用 /mem 速记",
            Icon = IconCatalog.Memory,
        };

        _todoItem = new CommandItem(_todoListPage)
        {
            Title = "AI 待办清单 · Todo",
            Subtitle = "待完成 0 · 今日到期 0 · 逾期 0",
            Icon = IconCatalog.TodoList,
        };

        _topLevelCommands =
        [
            new CommandItem(_quickAskLauncherPage)
            {
                Title = "快速提问 · AI Chat",
                Subtitle = "打开即打字回车提问 · Tab 补全 /tr /fix @ds · Ctrl+Enter 附带剪贴板",
                Icon = IconCatalog.QuickAsk,
                MoreCommands =
                [
                    new CommandContextItem(_quickAskFormPage)
                    {
                        Title = "多行输入与文件 / 图片附件",
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(_newSessionPage)
                    {
                        Title = "新建定制 AI 会话",
                        Icon = IconCatalog.NewSession,
                    },
                    new CommandContextItem(_switchDefaultModelPage)
                    {
                        Title = "快速切换默认 AI 模型",
                        Icon = IconCatalog.SwitchModel,
                        RequestedShortcut = KeyboardShortcuts.SwitchModel,
                    },
                    new CommandContextItem(_providerConfigPage)
                    {
                        Title = "模型与 API 配置",
                        Icon = IconCatalog.ProviderConfig,
                    },
                    new CommandContextItem(_toolsListPage)
                    {
                        Title = "AI 工具管理（Tools）",
                        Icon = IconCatalog.Tools,
                    },
                    new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
                    {
                        Title = "打开扩展全局设置",
                        Icon = IconCatalog.Settings,
                    },
                ],
            },
            _continueRecentItem,
            new CommandItem(_sessionsListPage)
            {
                Title = "AI 会话列表与历史",
                Subtitle = "按时间/状态分组浏览、末轮问答预览与快捷复制",
                Icon = IconCatalog.Sessions,
                MoreCommands =
                [
                    new CommandContextItem(_newSessionPage)
                    {
                        Title = "新建定制 AI 会话",
                        Icon = IconCatalog.NewSession,
                    },
                    new CommandContextItem(_activeTasksPage)
                    {
                        Title = "查看后台活动会话",
                        Icon = IconCatalog.ActiveTasks,
                    },
                    new Separator(),
                    new CommandContextItem(_clearSessionPickerPage)
                    {
                        Title = "清除指定会话信息",
                        Icon = IconCatalog.ClearMessages,
                    },
                    new CommandContextItem(_clearAllCommand)
                    {
                        Title = "清除所有会话信息",
                        Icon = IconCatalog.Delete,
                        IsCritical = true,
                    },
                ],
            },
            new CommandItem(_activeTasksPage)
            {
                Title = "后台活动 AI 会话",
                Subtitle = "实时扫读正在生成、未读新回复、已暂停或异常任务",
                Icon = IconCatalog.ActiveTasks,
            },
            _todoItem,
            _memoriesItem,
            _tokenUsageItem,
            new CommandItem(_providerConfigPage)
            {
                Title = "AI 模型与 API 配置",
                Subtitle = "配置 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 与自动拉取模型",
                Icon = IconCatalog.ProviderConfig,
                MoreCommands =
                [
                    new CommandContextItem(_switchDefaultModelPage)
                    {
                        Title = "快捷切换默认模型",
                        Icon = IconCatalog.SwitchModel,
                        RequestedShortcut = KeyboardShortcuts.SwitchModel,
                    },
                    new CommandContextItem(_toolsListPage)
                    {
                        Title = "AI 工具管理（Tools）",
                        Icon = IconCatalog.Tools,
                    },
                    new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
                    {
                        Title = "打开全局扩展设置",
                        Icon = IconCatalog.Settings,
                    },
                ],
            },
        ];

        _fallbackCommands = [_fallbackAskItem];
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.TaskManager.TokenUsageRecorded += RefreshTokenUsageItem;
        _services.TaskManager.MemoriesChanged += RefreshMemoriesItem;
        _services.TaskManager.TodosChanged += RefreshTodoItem;
        RefreshContinueRecentItem();
        RefreshTokenUsageItem();
        RefreshMemoriesItem();
        RefreshTodoItem();
    }

    public override ICommandItem[] TopLevelCommands() => _topLevelCommands;

    public override IFallbackCommandItem[] FallbackCommands() => _fallbackCommands;

    public override ICommandItem[] GetDockBands() => [_dockManager.DockBand];

    public override ICommandItem? GetCommandItem(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        if (string.Equals(id, AiChatDockManager.DockBandId, StringComparison.Ordinal))
        {
            return _dockManager.DockBand;
        }

        foreach (var item in _topLevelCommands)
        {
            if (item.Command is ICommand cmd && string.Equals(cmd.Id, id, StringComparison.Ordinal))
            {
                return item;
            }
        }

        // Preserve 100% backward compatibility for nested/legacy IDs pinned to Dock
        if (string.Equals(id, _quickAskFormPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_quickAskFormPage)
            {
                Title = "多行与附件提问",
                Icon = IconCatalog.AttachFile,
            };
        }

        if (string.Equals(id, _newSessionPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_newSessionPage)
            {
                Title = "新建 AI 会话",
                Icon = IconCatalog.NewSession,
            };
        }

        if (string.Equals(id, _clearSessionPickerPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_clearSessionPickerPage)
            {
                Title = "清除指定 AI 会话",
                Icon = IconCatalog.ClearMessages,
            };
        }

        if (string.Equals(id, _clearAllCommand.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_clearAllCommand)
            {
                Title = "清除所有 AI 会话",
                Icon = IconCatalog.Delete,
            };
        }

        if (string.Equals(id, _switchDefaultModelPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_switchDefaultModelPage)
            {
                Title = "快捷切换默认 AI 模型",
                Icon = IconCatalog.SwitchModel,
            };
        }

        // Allow pinning any individual AI chat session directly to the Command Palette Dock
        if (id.StartsWith(SessionIdPrefix, StringComparison.Ordinal))
        {
            var sessionId = id[SessionIdPrefix.Length..];
            var session = _services.Repository.GetSession(sessionId);
            if (session is not null)
            {
                var page = _services.PageRegistry.GetOrCreate(session.Id);
                return new CommandItem(page)
                {
                    Title = IconCatalog.FormatShortTitle(session.Title, 16),
                    Subtitle = $"{session.Model} · {session.TurnCount} 轮",
                    Icon = IconCatalog.GetStatusOrModelIcon(session.Status, session.ProviderId, session.Model),
                };
            }
        }

        return null;
    }

    public override void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.TaskManager.TokenUsageRecorded -= RefreshTokenUsageItem;
            _services.TaskManager.MemoriesChanged -= RefreshMemoriesItem;
            _services.TaskManager.TodosChanged -= RefreshTodoItem;
            _dockManager.Dispose();
            _quickAskLauncherPage.Dispose();
            _quickAskFormPage.Dispose();
            _newSessionPage.Dispose();
            _sessionsListPage.Dispose();
            _activeTasksPage.Dispose();
            _tokenUsageStatsPage.Dispose();
            _memoriesListPage.Dispose();
            _todoListPage.Dispose();
        }

        GC.SuppressFinalize(this);
        base.Dispose();
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh)
        {
            RefreshContinueRecentItem();
        }
    }

    private void RefreshTodoItem()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var counts = _services.Repository.GetTodoSummaryCounts();
            _todoItem.Subtitle = counts.OpenCount == 0 && counts.CompletedCount == 0
                ? "暂无待办事项 · 支持 /todo 速记与 Ctrl+Enter AI 拆解"
                : $"待完成 {counts.OpenCount} · 今日到期 {counts.DueTodayCount} · 逾期 {counts.OverdueCount}";
        }
        catch
        {
            _todoItem.Subtitle = "自然速记、AI 任务拆解与到期提醒";
        }
    }

    private void RefreshMemoriesItem()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var counts = _services.Repository.GetMemorySummaryCounts();
            _memoriesItem.Subtitle = counts.Total == 0
                ? "暂无长期记忆 · 支持 /mem 速记与会话内 Ctrl+Shift+M 提炼"
                : $"共 {counts.Total} 条记忆 · {counts.Enabled} 条已启用 · {counts.Pinned} 条常驻";
        }
        catch
        {
            _memoriesItem.Subtitle = "管理偏好、项目与长期约束记忆（支持 FTS5 检索与备份）";
        }
    }

    private void RefreshTokenUsageItem()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var summary = _services.Repository.GetQuickTokenSummary();
            var today = TokenUsageReportFormatter.FormatChineseTokens(summary.TodayTokens);
            var month = TokenUsageReportFormatter.FormatChineseTokens(summary.MonthTokens);
            _tokenUsageItem.Subtitle = summary.MonthRequests == 0
                ? "暂无用量记录 · 查看活跃度热力图与多模型用量趋势"
                : $"今日 {today} Tokens · 本月 {month} Tokens";
        }
        catch
        {
            _tokenUsageItem.Subtitle = "查看活跃度热力图、缓存命中率与多模型用量趋势";
        }
    }

    private void RefreshContinueRecentItem()
    {
        var sessions = _services.Repository.QuerySessions(limit: 20);
        if (sessions.Count == 0)
        {
            _continueRecentItem.Command = _quickAskLauncherPage;
            _continueRecentItem.Title = "继续最近 AI 对话";
            _continueRecentItem.Subtitle = "尚无历史会话，按 Enter 发起快速提问";
            _continueRecentItem.Icon = IconCatalog.Sessions;
            _continueRecentItem.MoreCommands = [];
            return;
        }

        var target = sessions
            .OrderByDescending(s =>
            {
                var eff = _services.TaskManager.GetLiveSnapshot(s.Id)?.Status ?? s.Status;
                return eff switch
                {
                    SessionRunStatus.CompletedUnread => 4,
                    SessionRunStatus.Streaming or SessionRunStatus.Pending => 3,
                    SessionRunStatus.Error or SessionRunStatus.Paused => 2,
                    _ => 1,
                };
            })
            .ThenByDescending(s => s.UpdatedAtUtc)
            .First();

        var live = _services.TaskManager.GetLiveSnapshot(target.Id);
        var effStatus = live?.Status ?? target.Status;
        var page = _services.PageRegistry.GetOrCreate(target.Id);

        var statusPrefix = effStatus switch
        {
            SessionRunStatus.CompletedUnread => "新回复 · ",
            SessionRunStatus.Streaming or SessionRunStatus.Pending => "生成中 · ",
            SessionRunStatus.Error => "异常 · ",
            SessionRunStatus.Paused => "已暂停 · ",
            _ => string.Empty,
        };

        _continueRecentItem.Command = page;
        _continueRecentItem.Title = $"继续对话 · {statusPrefix}{IconCatalog.FormatShortTitle(target.Title, 18)}";
        _continueRecentItem.Subtitle = $"{AiProviderMetadata.GetShortTagName(target.ProviderId)} · {target.Model} · {target.TurnCount} 轮 · {MarkdownConversationFormatter.FormatRelativeTime(target.UpdatedAtUtc)}";
        _continueRecentItem.Icon = IconCatalog.GetStatusOrModelIcon(effStatus, target.ProviderId, target.Model);
        _continueRecentItem.MoreCommands =
        [
            new CommandContextItem(new QuickFollowUpPage(_services, target.Id))
            {
                Title = "直接继续追问",
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, target.Id, codeBlockOnly: false))
            {
                Title = "复制最新完整回复",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, target.Id, codeBlockOnly: true))
            {
                Title = "复制最新代码块",
                Icon = IconCatalog.CodeBlock,
                RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
            },
        ];
    }

    private sealed partial class ClearAllSessionsCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly Action _afterClear;

        public ClearAllSessionsCommand(AppServices services, Action afterClear)
        {
            _services = services;
            _afterClear = afterClear;
            Id = "quickask.cmd.clear-all";
            Name = "清除所有会话";
            Icon = IconCatalog.Delete;
        }

        public override ICommandResult Invoke()
        {
            var totalSessions = _services.Repository.GetSessionCount();
            var runningTasks = _services.TaskManager.RunningTaskCount;

            if (totalSessions == 0 && runningTasks == 0)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "当前没有任何可清除的 AI 会话",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var runningWarning = runningTasks > 0
                ? $"\n\n注意：当前有 {runningTasks} 个后台 AI 生成任务正在运行，确认后将先安全中止全部任务再清空数据。"
                : string.Empty;

            return CommandResult.Confirm(new ConfirmationArgs
            {
                Title = $"确认永久清除全部 {totalSessions} 个 AI 会话？",
                Description = $"此操作将删除所有会话及历史消息记录，且不可撤销（您的 AI 平台 API Key 与全局设置将被保留）。{runningWarning}",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.TaskManager.DeleteAllSessions();
                    _services.PageRegistry.ClearAll();
                    _afterClear();
                })
                {
                    Name = $"确认清除全部 ({totalSessions})",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已安全中止后台任务并清除全部 {totalSessions} 个 AI 会话",
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            });
        }
    }
}
