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
    private readonly SwitchModelPage _switchDefaultModelPage;
    private readonly ClearAllSessionsCommand _clearAllCommand;
    private readonly CommandItem _continueRecentItem;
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
        _switchDefaultModelPage = new SwitchModelPage(_services, sessionId: null);
        _fallbackAskItem = new QuickAskFallbackItem(_services);

        _dockManager = new AiChatDockManager(
            _services,
            _quickAskLauncherPage,
            _quickAskFormPage,
            _sessionsListPage,
            _activeTasksPage,
            _providerConfigPage);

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
        RefreshContinueRecentItem();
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
                    Icon = IconCatalog.GetStatusOrProviderIcon(session.Status, session.ProviderId),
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
            _dockManager.Dispose();
            _quickAskLauncherPage.Dispose();
            _quickAskFormPage.Dispose();
            _newSessionPage.Dispose();
            _sessionsListPage.Dispose();
            _activeTasksPage.Dispose();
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
        _continueRecentItem.Icon = IconCatalog.GetStatusOrProviderIcon(effStatus, target.ProviderId);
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
