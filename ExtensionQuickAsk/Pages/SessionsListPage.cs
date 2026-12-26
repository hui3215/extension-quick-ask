using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class SessionsListPage : DynamicListPage, IDisposable
{
    private readonly AppServices _services;
    private SessionListFilters _filters;
    private bool _disposed;

    public SessionsListPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.sessions";
        Name = UiStrings.SessionsPageName;
        Title = UiStrings.SessionsPageTitle;
        Icon = IconCatalog.Sessions;
        PlaceholderText = UiStrings.SessionsPlaceholder;
        ShowDetails = true;

        _filters = CreateFilters("all");
        Filters = _filters;

        EmptyContent = BuildEmptyContent();

        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

    internal void RefreshLocalizedChrome()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.SessionsPageName;
        Title = UiStrings.SessionsPageTitle;
        PlaceholderText = UiStrings.SessionsPlaceholder;
        _filters = CreateFilters(_filters.CurrentFilterId);
        Filters = _filters;
        EmptyContent = BuildEmptyContent();
        RaiseItemsChanged();
    }

    private SessionListFilters CreateFilters(string? currentFilterId)
    {
        var filters = new SessionListFilters(_services, currentFilterId);
        filters.PropChanged += (_, _) => RaiseItemsChanged();
        return filters;
    }

    private CommandItem BuildEmptyContent() => new(_services.GetSharedLauncherPage())
    {
        Title = UiStrings.SessionsEmptyTitle,
        Subtitle = UiStrings.SessionsEmptySub,
        Icon = IconCatalog.QuickAsk,
    };

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var sessions = _services.Repository.QuerySessions(SearchText, Filters?.CurrentFilterId, limit: 150);
        if (sessions.Count == 0)
        {
            return [];
        }

        // Batch-load latest turn Q&A in one SQL roundtrip to avoid N+1 latency
        var latestTurns = _services.Repository.GetLatestTurnsBySessionIds([.. sessions.Select(s => s.Id)]);
        var todayStart = DateTimeOffset.Now.Date;
        var sevenDaysAgo = todayStart.AddDays(-7);

        var ordered = sessions
            .Select(s =>
            {
                var live = _services.TaskManager.GetLiveSnapshot(s.Id);
                var effStatus = live?.Status ?? s.Status;
                var (bucketRank, sectionName) = ResolveSection(s, effStatus, todayStart, sevenDaysAgo);
                return (Session: s, Live: live, Status: effStatus, BucketRank: bucketRank, Section: sectionName);
            })
            .OrderBy(x => x.BucketRank)
            .ThenByDescending(x => x.Session.UpdatedAtUtc)
            .ToList();

        var items = new IListItem[ordered.Count];
        for (var i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            latestTurns.TryGetValue(entry.Session.Id, out var latestTurn);
            items[i] = BuildSessionListItem(entry.Session, entry.Status, entry.Live, latestTurn, entry.Section);
        }

        return items;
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

    private ListItem BuildSessionListItem(
        ChatSession session,
        SessionRunStatus effectiveStatus,
        ChatRuntimeSnapshot? live,
        ChatTurn? latestTurn,
        string sectionName)
    {
        var itemIcon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model);
        var page = _services.PageRegistry.GetLazyOrExisting(session.Id, session.Title, itemIcon);

        // Keep row tags restrained (<= 3)
        var tags = new List<ITag>(3);
        var statusTag = IconCatalog.CreateStatusTag(effectiveStatus, live);
        if (statusTag is not null)
        {
            tags.Add(statusTag);
        }

        if (session.IsPinned && tags.Count < 2)
        {
            tags.Add(IconCatalog.CreatePinnedTag());
        }

        tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));

        var subtitle = BuildSessionSubtitle(session, effectiveStatus, live);
        var details = BuildSessionDetails(session, effectiveStatus, live, latestTurn);
        var moreCommands = BuildContextMenu(session, effectiveStatus, page);

        return new ListItem(page)
        {
            Section = sectionName,
            Title = IconCatalog.FormatShortTitle(session.Title, 22),
            Subtitle = subtitle,
            Icon = itemIcon,
            Tags = [.. tags],
            Details = details,
            MoreCommands = moreCommands,
        };
    }

    private IContextItem[] BuildContextMenu(ChatSession session, SessionRunStatus effectiveStatus, ChatSessionPage page)
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(new QuickFollowUpPage(_services, session.Id, () => RaiseItemsChanged(), initialTitle: session.Title, initialProviderId: session.ProviderId))
            {
                Title = UiStrings.TopDirectFollowUp,
                Subtitle = UiStrings.SessionsDirectFollowUpSub,
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: false))
            {
                Title = UiStrings.TopCopyFullReply,
                Subtitle = UiStrings.SessionsCopyReplySub,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: true))
            {
                Title = UiStrings.TopCopyCodeBlock,
                Icon = IconCatalog.CodeBlock,
                RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
            },
        };

        if (effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                _services.TaskManager.StopSession(session.Id);
                RaiseItemsChanged();
            })
            {
                Name = UiStrings.CmdStopGen,
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.SessionsStoppedBgToast(session.Title),
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = UiStrings.SessionsStopBgTitle,
                Subtitle = UiStrings.SessionsStopBgSub,
                RequestedShortcut = KeyboardShortcuts.StopGeneration,
            });
        }
        else if (effectiveStatus == SessionRunStatus.Paused)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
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
                Title = UiStrings.SessionsContinueBgTitle,
                RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
            });
        }
        else if (effectiveStatus == SessionRunStatus.Error)
        {
            if (_services.TaskManager.CanContinueSession(session.Id))
            {
                list.Add(new CommandContextItem(new AnonymousCommand(() =>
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
                    Title = UiStrings.SessionsContinueBgTitle,
                    RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
                });
            }

            list.Add(new CommandContextItem(new AnonymousCommand(() =>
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
                Title = UiStrings.SessionsRegenLastTurn,
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            });
        }

        list.Add(new Separator());

        list.Add(new CommandContextItem(_services.GetSharedLauncherPage())
        {
            Title = UiStrings.CmdNewQuickAsk,
            Icon = IconCatalog.QuickAsk,
            RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
        });

        list.Add(new CommandContextItem(new SessionHistoryPage(_services, session.Id, initialTitle: session.Title, initialProviderId: session.ProviderId))
        {
            Title = UiStrings.SessionsBrowseHistoryShort(session.TurnCount),
            Icon = IconCatalog.History,
            RequestedShortcut = KeyboardShortcuts.OpenHistory,
        });

        list.Add(new CommandContextItem(new RenameSessionPage(_services, session.Id, () => RaiseItemsChanged(), initialTitle: session.Title, isTemporary: session.IsTemporary))
        {
            Title = session.IsTemporary ? UiStrings.SessionsRenameArchive : UiStrings.CmdRenameSession,
            Icon = IconCatalog.Rename,
            RequestedShortcut = KeyboardShortcuts.Rename,
        });

        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            _services.TaskManager.TogglePinSession(session.Id);
            RaiseItemsChanged();
        })
        {
            Name = session.IsPinned ? UiStrings.CmdUnpinSession : UiStrings.CmdPinSession,
            Icon = session.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = session.IsPinned ? UiStrings.CmdUnpinSession : UiStrings.CmdPinSession,
            RequestedShortcut = KeyboardShortcuts.TogglePin,
        });

        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            var fresh = _services.Repository.GetSession(session.Id);
            if (fresh is null)
            {
                return;
            }

            var msgs = _services.Repository.GetAllMessagesForExport(session.Id);
            var file = _services.ExportService.ExportToMarkdownFile(fresh, msgs);
            ClipboardHelper.SetText(file);
        })
        {
            Name = UiStrings.SessionsExportMdName,
            Icon = IconCatalog.Export,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.SessionsExportedToast(session.Title),
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = UiStrings.SessionsExportMdTitle,
        });

        list.Add(new CommandContextItem(page)
        {
            Title = UiStrings.SessionsOpenFullPage,
            Icon = IconCatalog.Sessions,
        });

        list.Add(new Separator());

        list.Add(new CommandContextItem(SessionCommandBuilder.CreateClearMessagesCommand(_services, session, () => RaiseItemsChanged()))
        {
            Title = UiStrings.CmdClearMessagesTitle,
            Icon = IconCatalog.ClearMessages,
        });

        list.Add(new CommandContextItem(SessionCommandBuilder.CreateDeleteSessionCommand(_services, session, () => RaiseItemsChanged(), goBackAfterDelete: false))
        {
            Title = UiStrings.CmdDeleteSessionName,
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
        });

        list.Add(new CommandContextItem(SessionCommandBuilder.CreateDeleteAllSessionsCommand(_services, () => RaiseItemsChanged()))
        {
            Title = UiStrings.CmdDeleteAllSessionsTitle,
            Subtitle = UiStrings.CmdDeleteAllSessionsSub,
            Icon = IconCatalog.Delete,
            IsCritical = true,
        });

        return [.. list];
    }

    private static (int Rank, string SectionName) ResolveSection(
        ChatSession session,
        SessionRunStatus status,
        DateTime todayStart,
        DateTime sevenDaysAgo)
    {
        if (status is SessionRunStatus.Pending or SessionRunStatus.Streaming or SessionRunStatus.CompletedUnread or SessionRunStatus.Error)
        {
            return (0, UiStrings.SessionsSectionActive);
        }

        if (session.IsPinned)
        {
            return (1, UiStrings.SessionsSectionPinned);
        }

        var localDate = session.UpdatedAtUtc > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(session.UpdatedAtUtc).ToLocalTime().Date
            : DateTime.MinValue;

        if (localDate >= todayStart)
        {
            return (2, UiStrings.SessionsSectionToday);
        }

        if (localDate >= sevenDaysAgo)
        {
            return (3, UiStrings.SessionsSectionLast7Days);
        }

        return (4, UiStrings.SessionsSectionOlder);
    }

    private static string BuildSessionSubtitle(ChatSession session, SessionRunStatus status, ChatRuntimeSnapshot? live)
    {
        if (status is SessionRunStatus.Pending or SessionRunStatus.Streaming && live is not null)
        {
            return UiStrings.DockStreamingProgress(live.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(live.ElapsedMs));
        }

        if (status == SessionRunStatus.Error && !string.IsNullOrWhiteSpace(session.LastError))
        {
            return session.LastError.Length <= 48 ? session.LastError : session.LastError[..47] + "…";
        }

        var preview = string.IsNullOrWhiteSpace(session.LastMessagePreview)
            ? UiStrings.SessionsNoMessagesYet
            : (session.LastMessagePreview.Length <= 42 ? session.LastMessagePreview : session.LastMessagePreview[..41] + "…");
        var rel = MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc);
        return $"{preview} · {UiStrings.FormatTurnsCount(session.TurnCount)} · {rel}";
    }

    private static Details BuildSessionDetails(
        ChatSession session,
        SessionRunStatus status,
        ChatRuntimeSnapshot? live,
        ChatTurn? latestTurn)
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

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = UiStrings.CommonStatusAndModel,
                Data = new DetailsTags { Tags = [.. tags] },
            },
            new DetailsElement
            {
                Key = UiStrings.SessionsStatsKey,
                Data = new DetailsLink { Text = UiStrings.ChatDetailHistoryValue(session.TurnCount, session.MessageCount) },
            },
            new DetailsElement { Data = new DetailsSeparator() },
            new DetailsElement
            {
                Key = UiStrings.CommonLastUpdated,
                Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
            },
        };

        if (session.IsTemporary)
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.SessionsTypeKey,
                Data = new DetailsLink { Text = UiStrings.SessionsTempHint },
            });
        }

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
            Body = MarkdownConversationFormatter.FormatSessionPreviewMarkdown(session, latestTurn, live),
            Size = ContentSize.Medium,
            Metadata = [.. metadata],
        };
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh)
        {
            RaiseItemsChanged();
        }
    }

    private sealed partial class SessionListFilters : Filters
    {
        private readonly AppServices _services;

        public SessionListFilters(AppServices services, string? initialFilterId = null)
        {
            _services = services;
            CurrentFilterId = string.IsNullOrWhiteSpace(initialFilterId) ? "all" : initialFilterId;
        }

        public override IFilterItem[] GetFilters()
        {
            var items = new List<IFilterItem>
            {
                new Filter { Id = "all", Name = UiStrings.SessionsFilterAll, Icon = IconCatalog.Sessions },
                new Filter { Id = "active", Name = UiStrings.SessionsFilterActive, Icon = IconCatalog.StatusStreaming },
                new Filter { Id = "unread", Name = UiStrings.SessionsFilterUnread, Icon = IconCatalog.StatusUnread },
                new Filter { Id = "error", Name = UiStrings.SessionsFilterError, Icon = IconCatalog.StatusError },
                new Separator(UiStrings.SessionsFilterByProvider),
                new Filter { Id = $"provider:{AiProviderMetadata.OpenAiId}", Name = "OpenAI", Icon = IconCatalog.OpenAiBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.AnthropicId}", Name = "Claude", Icon = IconCatalog.ClaudeBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.DeepSeekId}", Name = "DeepSeek", Icon = IconCatalog.DeepSeekBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.GeminiId}", Name = "Gemini", Icon = IconCatalog.GeminiBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.ZhipuId}", Name = CoreStrings.ProviderShortZhipuGlm, Icon = IconCatalog.ZhipuBrand },
            };

            foreach (var cfg in _services.Repository.GetAllProviderConfigs().Where(c => c.IsCustom && c.Enabled))
            {
                items.Add(new Filter
                {
                    Id = $"provider:{cfg.ProviderId}",
                    Name = cfg.GetShortDisplayTag(),
                    Icon = IconCatalog.GetProviderIcon(cfg),
                });
            }

            return [.. items];
        }
    }
}
