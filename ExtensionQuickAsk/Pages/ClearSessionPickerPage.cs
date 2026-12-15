using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ClearSessionPickerPage : DynamicListPage
{
    private readonly AppServices _services;

    public ClearSessionPickerPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.clear-one";
        Name = "清除指定会话信息";
        Title = "清除指定会话信息";
        Icon = IconCatalog.ClearMessages;
        PlaceholderText = "搜索要清理的会话（Enter 清空消息保留配置 · Ctrl+Delete 彻底删除）…";

        EmptyContent = new CommandItem(new NoOpCommand())
        {
            Title = "没有可清除的会话",
            Subtitle = "当前历史会话为空",
            Icon = IconCatalog.CheckMark,
        };
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var sessions = _services.Repository.QuerySessions(SearchText, filterId: "all", limit: 150);
        if (sessions.Count == 0)
        {
            return [];
        }

        var ordered = sessions
            .OrderByDescending(s => _services.TaskManager.IsSessionRunning(s.Id))
            .ThenByDescending(s => s.UpdatedAtUtc)
            .ToList();

        var items = new IListItem[ordered.Count];
        for (var i = 0; i < ordered.Count; i++)
        {
            var session = ordered[i];
            var isRunning = _services.TaskManager.IsSessionRunning(session.Id);
            var tags = new List<ITag>(3);
            if (isRunning)
            {
                tags.Add(new Tag("运行中")
                {
                    Icon = IconCatalog.StatusStreaming,
                    Foreground = IconCatalog.StreamingColor,
                    Background = IconCatalog.StreamingBackground,
                });
            }

            tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));
            tags.Add(new Tag($"{session.TurnCount} 轮"));

            var clearCmd = SessionCommandBuilder.CreateClearMessagesCommand(_services, session, () => RaiseItemsChanged());
            var deleteCmd = SessionCommandBuilder.CreateDeleteSessionCommand(_services, session, () => RaiseItemsChanged(), goBackAfterDelete: false);

            var rel = MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc);
            var subtitle = isRunning
                ? $"正在后台运行（清理前将自动中止）· {rel}"
                : $"{session.TurnCount} 轮对话 · 更新于 {rel}";

            items[i] = new ListItem(clearCmd)
            {
                Section = isRunning ? "后台运行中" : "历史会话",
                Title = IconCatalog.FormatShortTitle(session.Title, 22),
                Subtitle = subtitle,
                Icon = isRunning ? IconCatalog.StatusStreaming : IconCatalog.GetModelIcon(session.ProviderId, session.Model),
                Tags = [.. tags],
                MoreCommands =
                [
                    new CommandContextItem(clearCmd)
                    {
                        Title = "清空消息记录（保留会话与模型配置）",
                        Subtitle = "便于后续以相同模型和 System Prompt 继续复用",
                        Icon = IconCatalog.ClearMessages,
                    },
                    new CommandContextItem(deleteCmd)
                    {
                        Title = "彻底删除此会话（移除全部历史）",
                        Subtitle = "永久删除该会话及所有消息",
                        Icon = IconCatalog.Delete,
                        IsCritical = true,
                        RequestedShortcut = KeyboardShortcuts.DeleteSession,
                    },
                ],
            };
        }

        return items;
    }
}
