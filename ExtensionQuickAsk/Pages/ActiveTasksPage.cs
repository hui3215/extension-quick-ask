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
        PlaceholderText = "定位正在生成、未读新回复、已暂停或异常的会话…";
        ShowDetails = true;
        AccentColor = IconCatalog.StreamingColor;

        EmptyContent = new CommandItem(new QuickAskLauncherPage(_services))
        {
            Title = "当前没有后台或待处理会话",
            Subtitle = "所有 AI 任务均已空闲，按 Enter 发起新的快速提问",
            Icon = IconCatalog.QuickAsk,
        };

        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var allSessions = _services.Repository.QuerySessions(limit: 200);
        var active = allSessions
            .Select(s =>
            {
                var live = _services.TaskManager.GetLiveSnapshot(s.Id);
                var eff = live?.Status ?? s.Status;
                return (Session: s, Live: live, Status: eff);
            })
            .Where(x => x.Status is SessionRunStatus.Pending
                or SessionRunStatus.Streaming
                or SessionRunStatus.Paused
                or SessionRunStatus.CompletedUnread
                or SessionRunStatus.Error)
            .OrderBy(x => GetSectionRank(x.Status))
            .ThenByDescending(x => x.Session.UpdatedAtUtc)
            .ToList();

        if (active.Count == 0)
        {
            return [];
        }

        var latestTurns = _services.Repository.GetLatestTurnsBySessionIds([.. active.Select(x => x.Session.Id)]);
        var items = new List<IListItem>(active.Count + 1);
        var runningCount = _services.TaskManager.RunningTaskCount;

        if (runningCount > 0)
        {
            items.Add(new ListItem(new AnonymousCommand(() =>
            {
                _ = _services.TaskManager.StopAllTasks();
                RaiseItemsChanged();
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
                Section = "全局控制",
                Title = $"停止全部后台任务（{runningCount} 个正在生成）",
                Subtitle = "安全中止全部并发流式生成并完整保留已输出片段",
                Icon = IconCatalog.Stop,
                Tags =
                [
                    new Tag("全局控制")
                    {
                        Foreground = IconCatalog.ErrorColor,
                        Background = IconCatalog.ErrorBackground,
                    },
                ],
                Details = new Details
                {
                    Title = "并发任务控制",
                    Body = $"当前共有 **{runningCount}** 个 AI 生成任务正在后台运行。停止后所有已生成片段均会安全持久化，随时可继续生成。",
                    Size = ContentSize.Small,
                },
            });
        }

        foreach (var entry in active)
        {
            var session = entry.Session;
            var live = entry.Live;
            var eff = entry.Status;
            var page = _services.PageRegistry.GetOrCreate(session.Id);
            latestTurns.TryGetValue(session.Id, out var latestTurn);

            var tags = new List<ITag>(2);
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
                    RequestedShortcut = KeyboardShortcuts.StopGeneration,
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
                    RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
                });
            }
            else if (eff == SessionRunStatus.Error)
            {
                if (_services.TaskManager.CanContinueSession(session.Id))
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
                        RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
                    });
                }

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
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                });
            }

            more.Add(new CommandContextItem(new QuickFollowUpPage(_services, session.Id, () => RaiseItemsChanged()))
            {
                Title = "继续追问",
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });

            more.Add(new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: false))
            {
                Title = "复制最新完整回复",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            more.Add(new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: true))
            {
                Title = "复制最新代码块",
                Icon = IconCatalog.CodeBlock,
                RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
            });

            if (eff is not (SessionRunStatus.Pending or SessionRunStatus.Streaming))
            {
                more.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.TaskManager.DismissSessionAttention(session.Id);
                    RaiseItemsChanged();
                })
                {
                    Name = "忽略提醒",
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
                    $"已输出 {live.TotalGeneratedChars} 字 · {IconCatalog.FormatElapsedSeconds(live.ElapsedMs)}",
                SessionRunStatus.CompletedUnread =>
                    $"{IconCatalog.FormatShortTitle(session.LastMessagePreview, 40)} · {MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc)}",
                SessionRunStatus.Paused =>
                    $"已暂停并保留片段 · {MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc)}",
                SessionRunStatus.Error =>
                    IconCatalog.FormatShortTitle(session.LastError, 48),
                _ => session.LastMessagePreview,
            };

            items.Add(new ListItem(page)
            {
                Section = GetSectionTitle(eff),
                Title = IconCatalog.FormatShortTitle(session.Title, 22),
                Subtitle = subtitle,
                Icon = IconCatalog.GetStatusOrModelIcon(eff, session.ProviderId, session.Model),
                Tags = [.. tags],
                Details = new Details
                {
                    Title = session.Title,
                    HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
                    Body = MarkdownConversationFormatter.FormatSessionPreviewMarkdown(session, latestTurn, live),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "任务状态",
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                        new DetailsElement
                        {
                            Key = "最近更新",
                            Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
                        },
                    ],
                },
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

    private static int GetSectionRank(SessionRunStatus status) => status switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => 0,
        SessionRunStatus.CompletedUnread => 1,
        _ => 2,
    };

    private static string GetSectionTitle(SessionRunStatus status) => status switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => "正在生成",
        SessionRunStatus.CompletedUnread => "待查看新回复",
        _ => "已暂停与异常",
    };

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh)
        {
            RaiseItemsChanged();
        }
    }
}
