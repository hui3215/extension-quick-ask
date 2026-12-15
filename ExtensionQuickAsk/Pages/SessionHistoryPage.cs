using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class SessionHistoryPage : DynamicListPage
{
    private const int PageSize = 20;

    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Lock _stateLock = new();
    private readonly List<IListItem> _loadedItems = [];
    private int? _cursorBeforeTurn;
    private bool _hasMore;
    private string _activeQuery = string.Empty;
    private int _totalTurnCount;

    public SessionHistoryPage(AppServices services, string sessionId)
    {
        _services = services;
        _sessionId = sessionId;

        var session = _services.Repository.GetSession(sessionId);
        Id = $"quickask.history.{sessionId}";
        Name = "浏览全部历史消息";
        Title = $"历史记录 · {IconCatalog.FormatShortTitle(session?.Title, 16)}";
        Icon = IconCatalog.History;
        PlaceholderText = "在当前会话内按关键词检索历史问答…";
        ShowDetails = true;
        if (session is not null)
        {
            AccentColor = IconCatalog.GetProviderAccentColor(session.ProviderId);
        }

        EmptyContent = new CommandItem(new NoOpCommand())
        {
            Title = "未找到匹配的历史问答轮次",
            Subtitle = "尝试更换关键词或清空搜索框查看全部历史",
            Icon = IconCatalog.History,
        };

        ResetAndLoadFirstPage(string.Empty);
    }

    public override bool HasMoreItems
    {
        get
        {
            lock (_stateLock)
            {
                return _hasMore;
            }
        }
        set => base.HasMoreItems = value;
    }

    public override IListItem[] GetItems()
    {
        lock (_stateLock)
        {
            return [.. _loadedItems];
        }
    }

    public override void LoadMore()
    {
        int newTotal;
        lock (_stateLock)
        {
            if (!_hasMore)
            {
                return;
            }

            AppendNextPageLocked();
            newTotal = _loadedItems.Count;
        }

        UpdateTitleAndMoreFlag();
        RaiseItemsChanged(newTotal);
    }

    public override void UpdateSearchText(string oldSearch, string newSearch)
    {
        ResetAndLoadFirstPage(newSearch ?? string.Empty);
        RaiseItemsChanged(GetItems().Length);
    }

    private void ResetAndLoadFirstPage(string query)
    {
        lock (_stateLock)
        {
            _activeQuery = query.Trim();
            _loadedItems.Clear();
            _cursorBeforeTurn = null;
            _hasMore = true;
            AppendNextPageLocked();
        }

        UpdateTitleAndMoreFlag();
    }

    private void AppendNextPageLocked()
    {
        var session = _services.Repository.GetSession(_sessionId);
        if (session is null)
        {
            _hasMore = false;
            return;
        }

        var page = _services.Repository.GetSessionTurnsPage(
            _sessionId,
            _cursorBeforeTurn,
            PageSize,
            string.IsNullOrWhiteSpace(_activeQuery) ? null : _activeQuery);

        _totalTurnCount = page.TotalTurnCount;
        _hasMore = page.HasMore;

        if (page.Turns.Count > 0)
        {
            _cursorBeforeTurn = page.Turns[^1].TurnIndex;
            foreach (var turn in page.Turns)
            {
                _loadedItems.Add(BuildTurnListItem(session, turn));
            }
        }
    }

    private void UpdateTitleAndMoreFlag()
    {
        int loaded;
        int total;
        bool more;
        string query;
        lock (_stateLock)
        {
            loaded = _loadedItems.Count;
            total = _totalTurnCount;
            more = _hasMore;
            query = _activeQuery;
        }

        base.HasMoreItems = more;
        var session = _services.Repository.GetSession(_sessionId);
        var baseName = IconCatalog.FormatShortTitle(session?.Title, 14);
        Title = string.IsNullOrWhiteSpace(query)
            ? $"历史记录 · {baseName}（已加载 {loaded}/{total} 轮）"
            : $"检索 · {baseName}（命中 {loaded} 轮{(more ? "+" : string.Empty)}）";
    }

    private ListItem BuildTurnListItem(ChatSession session, ChatTurn turn)
    {
        var userText = turn.UserMessage?.Content?.Trim() ?? "（无提问内容）";
        var assistantText = turn.AssistantMessage?.Content?.Trim() ?? string.Empty;
        var titlePrompt = IconCatalog.FormatShortTitle(userText.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal), 24);
        var replyPreview = string.IsNullOrWhiteSpace(assistantText)
            ? (turn.AssistantMessage?.Status == MessageStatus.Error ? "[回复失败]" : "（无回复内容）")
            : IconCatalog.FormatShortTitle(assistantText.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal), 42);

        var detailPage = new TurnDetailPage(_services, _sessionId, turn.TurnIndex);
        var tags = new List<ITag>(3)
        {
            new Tag($"#{turn.TurnIndex}"),
        };

        if (!string.IsNullOrWhiteSpace(turn.AssistantMessage?.Model))
        {
            tags.Add(IconCatalog.CreateModelTag(turn.AssistantMessage.ProviderId ?? session.ProviderId, turn.AssistantMessage.Model));
        }

        if (!string.IsNullOrWhiteSpace(turn.AssistantMessage?.ReasoningContent))
        {
            tags.Add(new Tag("含思考")
            {
                Icon = IconCatalog.ReasoningCapability,
                Foreground = IconCatalog.PinnedColor,
                Background = IconCatalog.PinnedBackground,
            });
        }

        var detailsBody = new StringBuilder();
        detailsBody.Append("**提问**\n\n")
            .Append(userText.Length <= 300 ? userText : userText[..300] + "…")
            .Append("\n\n---\n\n**回复摘要**\n\n")
            .Append(assistantText.Length <= 560 ? assistantText : assistantText[..560] + "…");

        var moreCommands = new List<IContextItem>
        {
            new CommandContextItem(detailPage)
            {
                Title = "查看本轮完整 Markdown",
                Icon = IconCatalog.History,
            },
        };

        if (!string.IsNullOrWhiteSpace(assistantText))
        {
            moreCommands.Add(new CommandContextItem(new CopyHistoryTextCommand(_services, assistantText, $"已复制第 {turn.TurnIndex} 轮完整回复"))
            {
                Title = "复制本轮回复",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            var lastCode = MarkdownConversationFormatter.ExtractLastCodeBlock(assistantText);
            if (!string.IsNullOrWhiteSpace(lastCode))
            {
                moreCommands.Add(new CommandContextItem(new CopyHistoryTextCommand(_services, lastCode, $"已复制第 {turn.TurnIndex} 轮代码块"))
                {
                    Title = "复制本轮代码块",
                    Icon = IconCatalog.CodeBlock,
                    RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
                });
            }
        }

        return new ListItem(detailPage)
        {
            Title = $"#{turn.TurnIndex} · {titlePrompt}",
            Subtitle = $"{replyPreview} · {MarkdownConversationFormatter.FormatRelativeTime(turn.CreatedAtUtc)}",
            Icon = IconCatalog.GetModelIcon(turn.AssistantMessage?.ProviderId ?? session.ProviderId, turn.AssistantMessage?.Model ?? session.Model),
            Tags = [.. tags],
            Details = new Details
            {
                Title = $"第 {turn.TurnIndex} 轮问答",
                Body = detailsBody.ToString(),
                Size = ContentSize.Medium,
                Metadata =
                [
                    new DetailsElement
                    {
                        Key = "轮次信息",
                        Data = new DetailsTags { Tags = [.. tags] },
                    },
                    new DetailsElement
                    {
                        Key = "时间",
                        Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(turn.CreatedAtUtc) },
                    },
                ],
            },
            MoreCommands = [.. moreCommands],
        };
    }

    private sealed partial class CopyHistoryTextCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly string _text;
        private readonly string _message;

        public CopyHistoryTextCommand(AppServices services, string text, string message)
        {
            _services = services;
            _text = text;
            _message = message;
            Name = "复制";
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() =>
            SessionCommandBuilder.CopyTextWithSettingsFeedback(_services, _text, _message);
    }
}
