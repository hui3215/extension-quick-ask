using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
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
        Name = UiStrings.HistoryPageName;
        Title = UiStrings.HistoryPageTitle(IconCatalog.FormatShortTitle(session?.Title, 16));
        Icon = IconCatalog.History;
        PlaceholderText = UiStrings.HistoryPlaceholder;
        ShowDetails = true;
        if (session is not null)
        {
            AccentColor = IconCatalog.GetProviderAccentColor(session.ProviderId);
        }

        EmptyContent = new CommandItem(new NoOpCommand())
        {
            Title = UiStrings.HistoryEmptyTitle,
            Subtitle = UiStrings.HistoryEmptySub,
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
            ? UiStrings.HistoryTitleLoaded(baseName, loaded, total)
            : UiStrings.HistoryTitleSearch(baseName, loaded, more);
    }

    private ListItem BuildTurnListItem(ChatSession session, ChatTurn turn)
    {
        var userText = turn.UserMessage?.Content?.Trim() ?? UiStrings.HistoryNoPrompt;
        var assistantText = turn.AssistantMessage?.Content?.Trim() ?? string.Empty;
        var titlePrompt = IconCatalog.FormatShortTitle(userText.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal), 24);
        var replyPreview = string.IsNullOrWhiteSpace(assistantText)
            ? (turn.AssistantMessage?.Status == MessageStatus.Error ? UiStrings.HistoryReplyFailed : UiStrings.HistoryNoReply)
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
            tags.Add(new Tag(UiStrings.CommonHasReasoningTag)
            {
                Icon = IconCatalog.ReasoningCapability,
                Foreground = IconCatalog.PinnedColor,
                Background = IconCatalog.PinnedBackground,
            });
        }

        var detailsBody = new StringBuilder();
        detailsBody.Append(UiStrings.HistoryPromptHeading)
            .Append(userText.Length <= 300 ? userText : userText[..300] + "…")
            .Append(UiStrings.HistoryReplySummaryHeading)
            .Append(assistantText.Length <= 560 ? assistantText : assistantText[..560] + "…");

        var moreCommands = new List<IContextItem>
        {
            new CommandContextItem(detailPage)
            {
                Title = UiStrings.HistoryViewFullMd,
                Icon = IconCatalog.History,
            },
        };

        if (!string.IsNullOrWhiteSpace(assistantText))
        {
            moreCommands.Add(new CommandContextItem(new CopyHistoryTextCommand(_services, assistantText, UiStrings.HistoryCopyTurnReplyToast(turn.TurnIndex)))
            {
                Title = UiStrings.HistoryCopyTurnReply,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            var lastCode = MarkdownConversationFormatter.ExtractLastCodeBlock(assistantText);
            if (!string.IsNullOrWhiteSpace(lastCode))
            {
                moreCommands.Add(new CommandContextItem(new CopyHistoryTextCommand(_services, lastCode, UiStrings.HistoryCopyTurnCodeToast(turn.TurnIndex)))
                {
                    Title = UiStrings.HistoryCopyTurnCode,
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
                Title = UiStrings.HistoryTurnDetailsTitle(turn.TurnIndex),
                Body = detailsBody.ToString(),
                Size = ContentSize.Medium,
                Metadata =
                [
                    new DetailsElement
                    {
                        Key = UiStrings.HistoryTurnInfoKey,
                        Data = new DetailsTags { Tags = [.. tags] },
                    },
                    new DetailsElement
                    {
                        Key = UiStrings.CommonTime,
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
            Name = UiStrings.CommonCopy;
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() =>
            SessionCommandBuilder.CopyTextWithSettingsFeedback(_services, _text, _message);
    }
}
