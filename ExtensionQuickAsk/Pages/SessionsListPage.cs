using System;
using System.Collections.Generic;
using System.Text;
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
        PlaceholderText = "搜索会话标题、模型或历史消息内容…";
        ShowDetails = true;

        _filters = new SessionListFilters();
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;

        EmptyContent = new CommandItem(new QuickAskPage(_services))
        {
            Title = "暂无匹配的 AI 会话",
            Subtitle = "按回车立即发起一次「快速提问」或清空搜索条件",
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

        var items = new IListItem[sessions.Count];
        for (var i = 0; i < sessions.Count; i++)
        {
            items[i] = BuildSessionListItem(sessions[i]);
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

    private ListItem BuildSessionListItem(ChatSession session)
    {
        var live = _services.TaskManager.GetLiveSnapshot(session.Id);
        var effectiveStatus = live?.Status ?? session.Status;
        var page = _services.PageRegistry.GetOrCreate(session.Id);

        var tags = new List<ITag>();
        if (session.IsPinned)
        {
            tags.Add(new Tag("置顶") { Icon = IconCatalog.Pin, Foreground = IconCatalog.PinnedColor });
        }

        var statusTag = IconCatalog.CreateStatusTag(effectiveStatus, live);
        if (statusTag is not null)
        {
            tags.Add(statusTag);
        }

        tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));

        var subtitle = BuildSessionSubtitle(session, effectiveStatus, live);
        var details = BuildSessionDetails(session, effectiveStatus, live);
        var moreCommands = BuildContextMenu(session, effectiveStatus, page);

        return new ListItem(page)
        {
            Title = IconCatalog.FormatShortTitle(session.Title, 20),
            Subtitle = subtitle,
            Icon = IconCatalog.GetStatusOrProviderIcon(effectiveStatus, session.ProviderId),
            Tags = [.. tags],
            Details = details,
            MoreCommands = moreCommands,
        };
    }

    private IContextItem[] BuildContextMenu(ChatSession session, SessionRunStatus effectiveStatus, ChatSessionPage page)
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(page)
            {
                Title = "打开会话",
                Icon = IconCatalog.Sessions,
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
            });
        }

        list.Add(new CommandContextItem(new SessionHistoryPage(_services, session.Id))
        {
            Title = $"分页浏览历史消息（{session.TurnCount} 轮）",
            Icon = IconCatalog.History,
        });

        list.Add(new CommandContextItem(new RenameSessionPage(_services, session.Id, () => RaiseItemsChanged()))
        {
            Title = session.IsTemporary ? "重命名并归档" : "重命名会话",
            Icon = IconCatalog.Rename,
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
        });

        return [.. list];
    }

    private static string BuildSessionSubtitle(ChatSession session, SessionRunStatus status, ChatRuntimeSnapshot? live)
    {
        if (status is SessionRunStatus.Pending or SessionRunStatus.Streaming && live is not null)
        {
            return $"[生成中] 已输出 {live.TotalGeneratedChars} 字 · {IconCatalog.FormatElapsedSeconds(live.ElapsedMs)}";
        }

        if (status == SessionRunStatus.Error && !string.IsNullOrWhiteSpace(session.LastError))
        {
            var err = session.LastError.Length <= 42 ? session.LastError : session.LastError[..41] + "…";
            return $"[异常] {err}";
        }

        var preview = string.IsNullOrWhiteSpace(session.LastMessagePreview)
            ? "尚无消息记录"
            : (session.LastMessagePreview.Length <= 40 ? session.LastMessagePreview : session.LastMessagePreview[..39] + "…");
        var rel = MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc);
        return $"{preview} · {session.TurnCount} 轮 · {rel}";
    }

    private static Details BuildSessionDetails(ChatSession session, SessionRunStatus status, ChatRuntimeSnapshot? live)
    {
        var body = new StringBuilder();
        if (live is not null && !string.IsNullOrWhiteSpace(live.CurrentContent))
        {
            var snippet = live.CurrentContent.Length <= 420 ? live.CurrentContent : live.CurrentContent[^420..];
            body.Append("**实时生成片段：**\n\n").Append(snippet);
        }
        else if (status == SessionRunStatus.Error && !string.IsNullOrWhiteSpace(session.LastError))
        {
            body.Append("> **[最近一次错误]**\n>\n> ").Append(session.LastError);
        }
        else if (!string.IsNullOrWhiteSpace(session.LastMessagePreview))
        {
            body.Append("**最新摘要：**\n\n").Append(session.LastMessagePreview);
        }
        else
        {
            body.Append("*该会话尚无对话内容，回车即可开始提问。*");
        }

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = "模型",
                Data = new DetailsLink { Text = $"{AiProviderMetadata.GetDefaultDisplayName(AiProviderMetadata.ParseProviderId(session.ProviderId))} / {session.Model}" },
            },
            new DetailsElement
            {
                Key = "对话统计",
                Data = new DetailsLink { Text = $"共 {session.TurnCount} 轮（{session.MessageCount} 条消息）" },
            },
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
                Key = "类型",
                Data = new DetailsLink { Text = "临时快速提问（可在菜单中重命名归档）" },
            });
        }

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetProviderIcon(session.ProviderId),
            Body = body.ToString(),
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
        public SessionListFilters()
        {
            CurrentFilterId = "all";
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = "全部会话", Icon = IconCatalog.Sessions },
            new Filter { Id = "active", Name = "后台进行中 / 暂停", Icon = IconCatalog.StatusStreaming },
            new Filter { Id = "unread", Name = "未读新回复", Icon = IconCatalog.StatusUnread },
            new Filter { Id = "error", Name = "请求异常", Icon = IconCatalog.StatusError },
            new Separator("按 AI 平台筛选"),
            new Filter { Id = $"provider:{AiProviderMetadata.OpenAiId}", Name = "OpenAI", Icon = IconCatalog.OpenAiBrand },
            new Filter { Id = $"provider:{AiProviderMetadata.AnthropicId}", Name = "Claude", Icon = IconCatalog.AnthropicBrand },
            new Filter { Id = $"provider:{AiProviderMetadata.DeepSeekId}", Name = "DeepSeek", Icon = IconCatalog.DeepSeekBrand },
            new Filter { Id = $"provider:{AiProviderMetadata.GeminiId}", Name = "Gemini", Icon = IconCatalog.GeminiBrand },
            new Filter { Id = $"provider:{AiProviderMetadata.ZhipuId}", Name = "智谱 GLM", Icon = IconCatalog.ZhipuBrand },
        ];
    }
}
