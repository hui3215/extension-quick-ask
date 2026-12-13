using System;
using System.Collections.Generic;
using System.Threading;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Dock;

internal sealed partial class AiChatDockManager : IDisposable
{
    public const string DockBandId = "com.quickask.aichat.dock.statusband";

    private readonly AppServices _services;
    private readonly QuickAskLauncherPage _quickAskLauncherPage;
    private readonly QuickAskPage _quickAskFormPage;
    private readonly SessionsListPage _sessionsListPage;
    private readonly ActiveTasksPage _activeTasksPage;
    private readonly ProviderConfigListPage _providerConfigPage;
    private readonly TokenUsageStatsPage _tokenUsageStatsPage;
    private readonly MemoriesListPage _memoriesListPage;
    private readonly TodoListPage _todoListPage;
    private readonly ListItem _primaryStatusItem;
    private readonly ListItem _quickAskIconButton;
    private readonly WrappedDockItem _dockBand;
    private readonly Lock _updateLock = new();
    private bool _disposed;

    public AiChatDockManager(
        AppServices services,
        QuickAskLauncherPage quickAskLauncherPage,
        QuickAskPage quickAskFormPage,
        SessionsListPage sessionsListPage,
        ActiveTasksPage activeTasksPage,
        ProviderConfigListPage providerConfigPage,
        TokenUsageStatsPage tokenUsageStatsPage,
        MemoriesListPage memoriesListPage,
        TodoListPage todoListPage)
    {
        _services = services;
        _quickAskLauncherPage = quickAskLauncherPage;
        _quickAskFormPage = quickAskFormPage;
        _sessionsListPage = sessionsListPage;
        _activeTasksPage = activeTasksPage;
        _providerConfigPage = providerConfigPage;
        _tokenUsageStatsPage = tokenUsageStatsPage;
        _memoriesListPage = memoriesListPage;
        _todoListPage = todoListPage;

        _primaryStatusItem = new ListItem(_quickAskLauncherPage)
        {
            Title = "AI 对话",
            Subtitle = "快速提问",
            Icon = IconCatalog.AppBrand,
        };

        _quickAskIconButton = new ListItem(_quickAskLauncherPage)
        {
            Title = string.Empty,
            Subtitle = "发起新的快速提问",
            Icon = IconCatalog.QuickAsk,
        };

        _dockBand = new WrappedDockItem(
            [_primaryStatusItem, _quickAskIconButton],
            DockBandId,
            "AI 对话状态栏")
        {
            Icon = IconCatalog.AppBrand,
        };

        _services.TaskManager.DockStateChanged += RefreshDockState;
        RefreshDockState();
    }

    public ICommandItem DockBand => _dockBand;

    public void RefreshDockState()
    {
        lock (_updateLock)
        {
            if (_disposed)
            {
                return;
            }

            var summary = _services.TaskManager.GetDockSummary();
            var multiTasks = summary.TotalAttentionCount > 1;

            if (summary.IsAllIdle)
            {
                _primaryStatusItem.Icon = IconCatalog.AppBrand;
                _primaryStatusItem.Title = "AI 对话";
                _primaryStatusItem.Subtitle = "空闲 · 快速提问";
                _primaryStatusItem.Command = _quickAskLauncherPage;
            }
            else if (multiTasks)
            {
                var parts = new List<string>(3);
                if (summary.StreamingCount > 0)
                {
                    parts.Add($"{summary.StreamingCount} 生成中");
                }

                if (summary.UnreadCount > 0)
                {
                    parts.Add($"{summary.UnreadCount} 未读");
                }

                if (summary.ErrorCount > 0)
                {
                    parts.Add($"{summary.ErrorCount} 异常");
                }

                _primaryStatusItem.Icon = summary.StreamingCount > 0
                    ? IconCatalog.StatusStreaming
                    : summary.ErrorCount > 0
                        ? IconCatalog.StatusError
                        : IconCatalog.StatusUnread;
                _primaryStatusItem.Title = string.Join(" · ", parts);
                _primaryStatusItem.Subtitle = "查看后台活动会话";
                _primaryStatusItem.Command = _activeTasksPage;
            }
            else if (summary.StreamingCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                var snap = summary.PrimaryFocusSnapshot;
                _primaryStatusItem.Icon = IconCatalog.StatusStreaming;
                _primaryStatusItem.Title = $"生成中 · {IconCatalog.FormatShortTitle(focus.Title, 10)}";
                _primaryStatusItem.Subtitle = snap is not null
                    ? $"已输出 {snap.TotalGeneratedChars} 字 · {IconCatalog.FormatElapsedSeconds(snap.ElapsedMs)}"
                    : "正在连接模型…";
                _primaryStatusItem.Command = _services.PageRegistry.GetOrCreate(focus.Id);
            }
            else if (summary.UnreadCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                _primaryStatusItem.Icon = IconCatalog.StatusUnread;
                _primaryStatusItem.Title = $"新回复 · {IconCatalog.FormatShortTitle(focus.Title, 10)}";
                _primaryStatusItem.Subtitle = "后台回复已完成 · 打开查看";
                _primaryStatusItem.Command = _services.PageRegistry.GetOrCreate(focus.Id);
            }
            else if (summary.ErrorCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                _primaryStatusItem.Icon = IconCatalog.StatusError;
                _primaryStatusItem.Title = "AI 异常";
                _primaryStatusItem.Subtitle = $"{IconCatalog.FormatShortTitle(focus.Title, 12)} · 查看错误并重试";
                _primaryStatusItem.Command = _services.PageRegistry.GetOrCreate(focus.Id);
            }
            else if (summary.PausedCount > 0 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                _primaryStatusItem.Icon = IconCatalog.StatusPaused;
                _primaryStatusItem.Title = $"已暂停 ({summary.PausedCount})";
                _primaryStatusItem.Subtitle = $"{IconCatalog.FormatShortTitle(focus.Title, 12)} · 继续生成";
                _primaryStatusItem.Command = summary.PausedCount == 1
                    ? _services.PageRegistry.GetOrCreate(focus.Id)
                    : _activeTasksPage;
            }

            _primaryStatusItem.MoreCommands = BuildDockContextMenu(summary);
        }
    }

    public void Dispose()
    {
        lock (_updateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _services.TaskManager.DockStateChanged -= RefreshDockState;
        }
    }

    private IContextItem[] BuildDockContextMenu(DockStatusSummary summary)
    {
        var items = new List<IContextItem>
        {
            new CommandContextItem(_quickAskLauncherPage)
            {
                Title = "新建快速提问",
                Icon = IconCatalog.QuickAsk,
            },
            new CommandContextItem(_quickAskFormPage)
            {
                Title = "多行与附件提问",
                Icon = IconCatalog.AttachFile,
            },
        };

        if (summary.StreamingCount == 1 && summary.PrimaryFocusSession is not null)
        {
            var focusId = summary.PrimaryFocusSession.Id;
            var focusTitle = summary.PrimaryFocusSession.Title;
            items.Add(new CommandContextItem(new AnonymousCommand(() => _services.TaskManager.StopSession(focusId))
            {
                Name = "停止当前生成",
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已停止「{focusTitle}」的生成并保留片段",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = "停止当前生成",
            });
        }
        else if (summary.StreamingCount > 1)
        {
            items.Add(new CommandContextItem(new AnonymousCommand(() => _services.TaskManager.StopAllTasks())
            {
                Name = "停止全部后台生成",
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = "已停止全部后台生成任务并保留片段",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = $"停止全部后台生成 ({summary.StreamingCount})",
            });
        }

        if (!summary.IsAllIdle)
        {
            items.Add(new CommandContextItem(_activeTasksPage)
            {
                Title = "查看后台活动会话",
                Icon = IconCatalog.ActiveTasks,
            });
        }

        items.Add(new CommandContextItem(_sessionsListPage)
        {
            Title = "查看全部历史会话",
            Icon = IconCatalog.Sessions,
        });

        items.Add(new CommandContextItem(_todoListPage)
        {
            Title = "AI 待办清单 · Todo",
            Icon = IconCatalog.TodoList,
        });

        items.Add(new CommandContextItem(_memoriesListPage)
        {
            Title = "AI 长期记忆库 · Memory",
            Icon = IconCatalog.Memory,
        });

        items.Add(new CommandContextItem(_tokenUsageStatsPage)
        {
            Title = "AI Token 用量统计",
            Icon = IconCatalog.TokenStats,
        });

        items.Add(new CommandContextItem(_providerConfigPage)
        {
            Title = "模型与 API 配置",
            Icon = IconCatalog.ProviderConfig,
        });

        return [.. items];
    }
}
