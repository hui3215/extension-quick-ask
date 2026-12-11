using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Commands;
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
    private readonly QuickAskPage _quickAskPage;
    private readonly NewSessionPage _newSessionPage;
    private readonly SessionsListPage _sessionsListPage;
    private readonly ActiveTasksPage _activeTasksPage;
    private readonly ClearSessionPickerPage _clearSessionPickerPage;
    private readonly ProviderConfigListPage _providerConfigPage;
    private readonly SwitchModelPage _switchDefaultModelPage;
    private readonly QuickAskFallbackItem _fallbackAskItem;
    private readonly AiChatDockManager _dockManager;
    private readonly ICommandItem[] _topLevelCommands;
    private readonly IFallbackCommandItem[] _fallbackCommands;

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

        _quickAskPage = new QuickAskPage(_services);
        _newSessionPage = new NewSessionPage(_services);
        _sessionsListPage = new SessionsListPage(_services);
        _activeTasksPage = new ActiveTasksPage(_services);
        _clearSessionPickerPage = new ClearSessionPickerPage(_services);
        _providerConfigPage = new ProviderConfigListPage(_services);
        _switchDefaultModelPage = new SwitchModelPage(_services, sessionId: null);
        _fallbackAskItem = new QuickAskFallbackItem(_services);

        _dockManager = new AiChatDockManager(
            _services,
            _quickAskPage,
            _sessionsListPage,
            _activeTasksPage,
            _providerConfigPage);

        var clearAllCommand = new ClearAllSessionsCommand(_services, () =>
        {
            _dockManager.RefreshDockState();
        });

        _topLevelCommands =
        [
            new CommandItem(_quickAskPage)
            {
                Title = "快速提问 · AI Chat",
                Subtitle = "支持多行输入、结合剪贴板提问与后台持续流式回复",
                Icon = IconCatalog.QuickAsk,
                MoreCommands =
                [
                    new CommandContextItem(_switchDefaultModelPage)
                    {
                        Title = "快速切换默认 AI 模型",
                        Icon = IconCatalog.SwitchModel,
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
            new CommandItem(_newSessionPage)
            {
                Title = "新建 AI 会话",
                Subtitle = "选择 AI 服务商/模型、标题与 System Prompt 预设并开始对话",
                Icon = IconCatalog.NewSession,
            },
            new CommandItem(_sessionsListPage)
            {
                Title = "AI 会话列表与历史",
                Subtitle = "搜索、筛选并打开全部历史与后台会话，支持摘要预览与导出",
                Icon = IconCatalog.Sessions,
                MoreCommands =
                [
                    new CommandContextItem(_activeTasksPage)
                    {
                        Title = "查看后台活动会话",
                        Icon = IconCatalog.ActiveTasks,
                    },
                    new CommandContextItem(_clearSessionPickerPage)
                    {
                        Title = "清除指定会话信息",
                        Icon = IconCatalog.ClearMessages,
                    },
                    new CommandContextItem(clearAllCommand)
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
                Subtitle = "查看正在生成、已暂停、未读或异常的任务，支持一键停止全部",
                Icon = IconCatalog.ActiveTasks,
            },
            new CommandItem(_clearSessionPickerPage)
            {
                Title = "清除指定 AI 会话",
                Subtitle = "搜索并选择清空指定会话消息或彻底删除会话（均含二次确认）",
                Icon = IconCatalog.ClearMessages,
            },
            new CommandItem(clearAllCommand)
            {
                Title = "清除所有 AI 会话",
                Subtitle = "安全中止全部后台任务并永久清除全部历史会话（含强制二次确认）",
                Icon = IconCatalog.Delete,
            },
            new CommandItem(_providerConfigPage)
            {
                Title = "AI 模型与 API 配置",
                Subtitle = "配置 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 密钥与测试连通性",
                Icon = IconCatalog.ProviderConfig,
                MoreCommands =
                [
                    new CommandContextItem(_switchDefaultModelPage)
                    {
                        Title = "快捷切换默认模型",
                        Icon = IconCatalog.SwitchModel,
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
        _dockManager.Dispose();
        _quickAskPage.Dispose();
        _newSessionPage.Dispose();
        _sessionsListPage.Dispose();
        _activeTasksPage.Dispose();
        GC.SuppressFinalize(this);
        base.Dispose();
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
