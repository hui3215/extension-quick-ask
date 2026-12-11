using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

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
        PlaceholderText = "搜索要清理的会话（回车：清空消息保留配置 · Ctrl+K / Delete：彻底删除会话）…";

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

        var items = new IListItem[sessions.Count];
        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            var isRunning = _services.TaskManager.IsSessionRunning(session.Id);
            var tags = new List<ITag>
            {
                IconCatalog.CreateModelTag(session.ProviderId, session.Model),
                new Tag($"{session.TurnCount} 轮"),
            };

            if (isRunning)
            {
                tags.Insert(0, new Tag("后台运行中") { Icon = IconCatalog.StatusStreaming, Foreground = IconCatalog.StreamingColor });
            }

            var clearCmd = SessionCommandBuilder.CreateClearMessagesCommand(_services, session, () => RaiseItemsChanged());
            var deleteCmd = SessionCommandBuilder.CreateDeleteSessionCommand(_services, session, () => RaiseItemsChanged(), goBackAfterDelete: false);

            var runningNotice = isRunning ? "[运行中，清理前自动中止] · " : string.Empty;

            items[i] = new ListItem(clearCmd)
            {
                Title = IconCatalog.FormatShortTitle(session.Title, 20),
                Subtitle = $"{runningNotice}回车：清空消息保留配置 · Delete / Ctrl+K：彻底删除会话",
                Icon = isRunning ? IconCatalog.StatusStreaming : IconCatalog.GetProviderIcon(session.ProviderId),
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
                        RequestedShortcut = KeyChordHelpers.FromModifiers(vkey: VirtualKey.Delete),
                    },
                ],
            };
        }

        return items;
    }
}
