using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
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
        Name = UiStrings.ActiveTasksName;
        Title = UiStrings.ActiveTasksTitle;
        Icon = IconCatalog.ActiveTasks;
        PlaceholderText = UiStrings.ActiveTasksPlaceholder;
        ShowDetails = true;
        AccentColor = IconCatalog.StreamingColor;

        EmptyContent = BuildEmptyContent();

        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

    internal void RefreshLocalizedChrome()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.ActiveTasksName;
        Title = UiStrings.ActiveTasksTitle;
        PlaceholderText = UiStrings.ActiveTasksPlaceholder;
        EmptyContent = BuildEmptyContent();
        RaiseItemsChanged();
    }

    private CommandItem BuildEmptyContent() => new(_services.GetSharedLauncherPage())
    {
        Title = UiStrings.ActiveTasksEmptyTitle,
        Subtitle = UiStrings.ActiveTasksEmptySub,
        Icon = IconCatalog.QuickAsk,
    };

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
                Name = UiStrings.ActiveTasksStopAllName,
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ActiveTasksStopAllToast(runningCount),
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Section = UiStrings.ActiveTasksGlobalControl,
                Title = UiStrings.ActiveTasksStopAllTitle(runningCount),
                Subtitle = UiStrings.ActiveTasksStopAllSub,
                Icon = IconCatalog.Stop,
                Tags =
                [
                    new Tag(UiStrings.ActiveTasksGlobalControl)
                    {
                        Foreground = IconCatalog.ErrorColor,
                        Background = IconCatalog.ErrorBackground,
                    },
                ],
                Details = new Details
                {
                    Title = UiStrings.ActiveTasksConcurrentTitle,
                    Body = UiStrings.ActiveTasksConcurrentBody(runningCount),
                    Size = ContentSize.Small,
                },
            });
        }

        foreach (var entry in active)
        {
            var session = entry.Session;
            var live = entry.Live;
            var eff = entry.Status;
            var itemIcon = IconCatalog.GetStatusOrModelIcon(eff, session.ProviderId, session.Model);
            var page = _services.PageRegistry.GetLazyOrExisting(session.Id, session.Title, itemIcon);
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
                    Name = UiStrings.ActiveTasksStopThisName,
                    Icon = IconCatalog.Stop,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.DockMenuStopCurrent,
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
                    Name = UiStrings.CmdContinueGen,
                    Icon = IconCatalog.ContinuePlay,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.CmdContinueGen,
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
                        Name = UiStrings.CmdContinueGen,
                        Icon = IconCatalog.ContinuePlay,
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Title = UiStrings.CmdContinueGen,
                        RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
                    });
                }

                more.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.TaskManager.RegenerateLastTurn(session.Id);
                    RaiseItemsChanged();
                })
                {
                    Name = UiStrings.SessionsRetryName,
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.ActiveTasksRetryNow,
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                });
            }

            more.Add(new CommandContextItem(new QuickFollowUpPage(_services, session.Id, () => RaiseItemsChanged(), initialTitle: session.Title, initialProviderId: session.ProviderId))
            {
                Title = UiStrings.QuickFollowUpName,
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });

            more.Add(new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: false))
            {
                Title = UiStrings.TopCopyFullReply,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            more.Add(new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: true))
            {
                Title = UiStrings.TopCopyCodeBlock,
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
                    Name = UiStrings.ActiveTasksDismissName,
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.ActiveTasksDismissTitle,
                });
            }

            var subtitle = eff switch
            {
                SessionRunStatus.Pending => UiStrings.ActiveTasksPendingSub,
                SessionRunStatus.Streaming when live is not null =>
                    UiStrings.DockStreamingProgress(live.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(live.ElapsedMs)),
                SessionRunStatus.CompletedUnread =>
                    $"{IconCatalog.FormatShortTitle(session.LastMessagePreview, 40)} · {MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc)}",
                SessionRunStatus.Paused =>
                    UiStrings.ActiveTasksPausedSub(MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc)),
                SessionRunStatus.Error =>
                    IconCatalog.FormatShortTitle(session.LastError, 48),
                _ => session.LastMessagePreview,
            };

            items.Add(new ListItem(page)
            {
                Section = GetSectionTitle(eff),
                Title = IconCatalog.FormatShortTitle(session.Title, 22),
                Subtitle = subtitle,
                Icon = itemIcon,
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
                            Key = UiStrings.ActiveTasksStatusKey,
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                        new DetailsElement
                        {
                            Key = UiStrings.CommonLastUpdated,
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
        SessionRunStatus.Pending or SessionRunStatus.Streaming => UiStrings.ActiveTasksSectionStreaming,
        SessionRunStatus.CompletedUnread => UiStrings.ActiveTasksSectionUnread,
        _ => UiStrings.ActiveTasksSectionPausedError,
    };

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh)
        {
            RaiseItemsChanged();
        }
    }
}
