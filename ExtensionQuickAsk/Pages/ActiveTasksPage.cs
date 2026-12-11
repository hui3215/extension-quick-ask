using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ActiveTasksPage : ListPage, IDisposable
{
    private readonly AppServices _services;
    private bool _disposed;

    public ActiveTasksPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.active";
        Name = "后台活动会话";
        Title = "后台与活动会话";
        Icon = IconCatalog.ActiveTasks;
        PlaceholderText = "快速定位正在生成、未读、已暂停或异常的会话…";

        EmptyContent = new CommandItem(new QuickAskPage(_services))
        {
            Title = "当前没有后台或待处理会话",
            Subtitle = "所有 AI 任务均已空闲，回车发起新的快速提问",
            Icon = IconCatalog.QuickAsk,
        };

        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var allSessions = _services.Repository.QuerySessions(limit: 200);
        var active = allSessions.Where(s =>
        {
            var eff = _services.TaskManager.GetLiveSnapshot(s.Id)?.Status ?? s.Status;
            return eff is SessionRunStatus.Pending
                or SessionRunStatus.Streaming
                or SessionRunStatus.Paused
                or SessionRunStatus.CompletedUnread
                or SessionRunStatus.Error;
        }).ToList();

        if (active.Count == 0)
        {
            return [];
        }

        var items = new List<IListItem>(active.Count + 1);
        var runningCount = _services.TaskManager.RunningTaskCount;

        if (runningCount > 0)
        {
            items.Add(new ListItem(new AnonymousCommand(() =>
            {
                var stopped = _services.TaskManager.StopAllTasks();
                RaiseItemsChanged();
                _ = stopped;
            })
            {
                Name = "停止全部后台任务",
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已向全部 {runningCount} 个后台任务发送停止信号并保留已输出内容",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = $"停止全部后台任务（{runningCount} 个正在生成）",
                Subtitle = "安全中止全部并发流式生成并完整保留已输出片段",
                Icon = IconCatalog.Stop,
                Tags = [new Tag("全局控制") { Foreground = IconCatalog.ErrorColor }],
            });
        }

        foreach (var session in active)
        {
            var live = _services.TaskManager.GetLiveSnapshot(session.Id);
            var eff = live?.Status ?? session.Status;
            var page = _services.PageRegistry.GetOrCreate(session.Id);

            var tags = new List<ITag>();
            var statusTag = IconCatalog.CreateStatusTag(eff, live);
            if (statusTag is not null)
            {
                tags.Add(statusTag);
            }

            tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));

            var more = new List<IContextItem>();
            if (eff is SessionRunStatus.Pending or SessionRunStatus.Streaming)
            {
                more.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.TaskManager.StopSession(session.Id);
                    RaiseItemsChanged();
                })
                {
                    Name = "停止此任务",
                    Icon = IconCatalog.Stop,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "停止当前生成",
                });
            }
            else if (eff == SessionRunStatus.Paused)
            {
                more.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.TaskManager.ContinueGeneration(session.Id);
                    RaiseItemsChanged();
                })
                {
                    Name = "继续生成",
                    Icon = IconCatalog.ContinuePlay,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "继续生成",
                });
            }
            else if (eff == SessionRunStatus.Error)
            {
                more.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.TaskManager.RegenerateLastTurn(session.Id);
                    RaiseItemsChanged();
                })
                {
                    Name = "重试",
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "立即重试",
                });
            }

            if (eff is not (SessionRunStatus.Pending or SessionRunStatus.Streaming))
            {
                more.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.TaskManager.DismissSessionAttention(session.Id);
                    RaiseItemsChanged();
                })
                {
                    Name = "忽略/关闭提醒",
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "关闭此任务提醒（标为空闲）",
                });
            }

            var subtitle = eff switch
            {
                SessionRunStatus.Pending => "排队等待首字返回…",
                SessionRunStatus.Streaming when live is not null =>
                    $"生成中 · 已输出 {live.TotalGeneratedChars} 字 · 耗时 {IconCatalog.FormatElapsedSeconds(live.ElapsedMs)} · 回车查看实时流",
                SessionRunStatus.CompletedUnread =>
                    $"后台已完成 · {IconCatalog.FormatShortTitle(session.LastMessagePreview, 36)} · 回车查看并标已读",
                SessionRunStatus.Paused =>
                    $"已中止并保留片段 · {MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc)}",
                SessionRunStatus.Error =>
                    $"异常：{IconCatalog.FormatShortTitle(session.LastError, 46)}",
                _ => session.LastMessagePreview,
            };

            items.Add(new ListItem(page)
            {
                Title = IconCatalog.FormatShortTitle(session.Title, 20),
                Subtitle = subtitle,
                Icon = IconCatalog.GetStatusOrProviderIcon(eff, session.ProviderId),
                Tags = [.. tags],
                MoreCommands = [.. more],
            });
        }

        return [.. items];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _services.TaskManager.SessionUpdated -= OnSessionUpdated;
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh)
        {
            RaiseItemsChanged();
        }
    }
}
