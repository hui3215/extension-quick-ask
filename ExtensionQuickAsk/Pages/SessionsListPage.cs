using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class SessionsListPage : DynamicListPage, IDisposable
{
    private readonly AppServices _services;
    private readonly SessionListFilters _filters;
    private bool _disposed;

    public SessionsListPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.sessions";
        Name = "会话列表与历史";
        Title = "AI 会话列表";
        Icon = IconCatalog.Sessions;
        PlaceholderText = "搜索会话标题、模型或历史消息…（↑/↓ 预览末轮问答 · Ctrl+Shift+C 直接复制）";
        ShowDetails = true;

        _filters = new SessionListFilters(_services);
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;

        EmptyContent = new CommandItem(new QuickAskLauncherPage(_services))
        {
            Title = "暂无匹配的 AI 会话",
            Subtitle = "按 Enter 发起「快速提问」或清空搜索条件",
            Icon = IconCatalog.QuickAsk,
        };

        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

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
        var page = _services.PageRegistry.GetOrCreate(session.Id);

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
            Icon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model),
            Tags = [.. tags],
            Details = details,
            MoreCommands = moreCommands,
        };
    }

    private IContextItem[] BuildContextMenu(ChatSession session, SessionRunStatus effectiveStatus, ChatSessionPage page)
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(new QuickFollowUpPage(_services, session.Id, () => RaiseItemsChanged()))
            {
                Title = "直接继续追问",
                Subtitle = "打开极速追问台并自动对照本会话上轮回复",
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: false))
            {
                Title = "复制最新完整回复",
                Subtitle = "无需进入页面即可拷贝最新一条 AI 回答",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: true))
            {
                Title = "复制最新代码块",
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
                Name = "停止生成",
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已停止「{session.Title}」的后台生成",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = "停止后台生成",
                Subtitle = "保留已生成片段并标记为已暂停",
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
                Name = "继续生成",
                Icon = IconCatalog.ContinuePlay,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "继续生成（后台）",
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
                    Name = "继续生成",
                    Icon = IconCatalog.ContinuePlay,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "继续生成（后台）",
                    RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
                });
            }

            list.Add(new CommandContextItem(new AnonymousCommand(() =>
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
                Title = "重新生成上一轮",
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            });
        }

        list.Add(new Separator());

        list.Add(new CommandContextItem(new QuickAskLauncherPage(_services))
        {
            Title = "发起新的快速提问",
            Icon = IconCatalog.QuickAsk,
            RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
        });

        list.Add(new CommandContextItem(new SessionHistoryPage(_services, session.Id))
        {
            Title = $"分页浏览历史消息（{session.TurnCount} 轮）",
            Icon = IconCatalog.History,
            RequestedShortcut = KeyboardShortcuts.OpenHistory,
        });

        list.Add(new CommandContextItem(new RenameSessionPage(_services, session.Id, () => RaiseItemsChanged()))
        {
            Title = session.IsTemporary ? "重命名并归档" : "重命名会话",
            Icon = IconCatalog.Rename,
            RequestedShortcut = KeyboardShortcuts.Rename,
        });

        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            _services.TaskManager.TogglePinSession(session.Id);
            RaiseItemsChanged();
        })
        {
            Name = session.IsPinned ? "取消置顶" : "置顶会话",
            Icon = session.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = session.IsPinned ? "取消置顶" : "置顶会话",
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
            Name = "导出 Markdown",
            Icon = IconCatalog.Export,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已导出「{session.Title}」为 .md 文件（路径已复制）",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = "导出为 Markdown 文件",
        });

        list.Add(new CommandContextItem(page)
        {
            Title = "打开完整会话页",
            Icon = IconCatalog.Sessions,
        });

        list.Add(new Separator());

        list.Add(new CommandContextItem(SessionCommandBuilder.CreateClearMessagesCommand(_services, session, () => RaiseItemsChanged()))
        {
            Title = "清空消息记录（保留配置）",
            Icon = IconCatalog.ClearMessages,
        });

        list.Add(new CommandContextItem(SessionCommandBuilder.CreateDeleteSessionCommand(_services, session, () => RaiseItemsChanged(), goBackAfterDelete: false))
        {
            Title = "彻底删除会话",
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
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
            return (0, "进行中与待查看");
        }

        if (session.IsPinned)
        {
            return (1, "已置顶");
        }

        var localDate = session.UpdatedAtUtc > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(session.UpdatedAtUtc).ToLocalTime().Date
            : DateTime.MinValue;

        if (localDate >= todayStart)
        {
            return (2, "今天");
        }

        if (localDate >= sevenDaysAgo)
        {
            return (3, "近 7 天");
        }

        return (4, "更早");
    }

    private static string BuildSessionSubtitle(ChatSession session, SessionRunStatus status, ChatRuntimeSnapshot? live)
    {
        if (status is SessionRunStatus.Pending or SessionRunStatus.Streaming && live is not null)
        {
            return $"已输出 {live.TotalGeneratedChars} 字 · {IconCatalog.FormatElapsedSeconds(live.ElapsedMs)}";
        }

        if (status == SessionRunStatus.Error && !string.IsNullOrWhiteSpace(session.LastError))
        {
            return session.LastError.Length <= 48 ? session.LastError : session.LastError[..47] + "…";
        }

        var preview = string.IsNullOrWhiteSpace(session.LastMessagePreview)
            ? "尚无消息记录"
            : (session.LastMessagePreview.Length <= 42 ? session.LastMessagePreview : session.LastMessagePreview[..41] + "…");
        var rel = MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc);
        return $"{preview} · {session.TurnCount} 轮 · {rel}";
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
                Key = "状态与模型",
                Data = new DetailsTags { Tags = [.. tags] },
            },
            new DetailsElement
            {
                Key = "对话统计",
                Data = new DetailsLink { Text = $"共 {session.TurnCount} 轮（{session.MessageCount} 条消息）" },
            },
            new DetailsElement { Data = new DetailsSeparator() },
            new DetailsElement
            {
                Key = "最近更新",
                Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
            },
        };

        if (session.IsTemporary)
        {
            metadata.Add(new DetailsElement
            {
                Key = "会话类型",
                Data = new DetailsLink { Text = "临时快速提问（按 F2 重命名归档）" },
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

        public SessionListFilters(AppServices services)
        {
            _services = services;
            CurrentFilterId = "all";
        }

        public override IFilterItem[] GetFilters()
        {
            var items = new List<IFilterItem>
            {
                new Filter { Id = "all", Name = "全部会话", Icon = IconCatalog.Sessions },
                new Filter { Id = "active", Name = "后台进行中 / 暂停", Icon = IconCatalog.StatusStreaming },
                new Filter { Id = "unread", Name = "未读新回复", Icon = IconCatalog.StatusUnread },
                new Filter { Id = "error", Name = "请求异常", Icon = IconCatalog.StatusError },
                new Separator("按 AI 平台筛选"),
                new Filter { Id = $"provider:{AiProviderMetadata.OpenAiId}", Name = "OpenAI", Icon = IconCatalog.OpenAiBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.AnthropicId}", Name = "Claude", Icon = IconCatalog.ClaudeBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.DeepSeekId}", Name = "DeepSeek", Icon = IconCatalog.DeepSeekBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.GeminiId}", Name = "Gemini", Icon = IconCatalog.GeminiBrand },
                new Filter { Id = $"provider:{AiProviderMetadata.ZhipuId}", Name = "智谱 GLM", Icon = IconCatalog.ZhipuBrand },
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
