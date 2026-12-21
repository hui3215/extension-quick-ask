using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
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
        Name = UiStrings.TopClearSpecificSessionTitle;
        Title = UiStrings.TopClearSpecificSessionTitle;
        Icon = IconCatalog.ClearMessages;
        PlaceholderText = UiStrings.ClearPickerPlaceholder;

        EmptyContent = BuildEmptyContent();
    }

    internal void RefreshLocalizedChrome()
    {
        Name = UiStrings.TopClearSpecificSessionTitle;
        Title = UiStrings.TopClearSpecificSessionTitle;
        PlaceholderText = UiStrings.ClearPickerPlaceholder;
        EmptyContent = BuildEmptyContent();
        RaiseItemsChanged();
    }

    private static CommandItem BuildEmptyContent() => new(new NoOpCommand())
    {
        Title = UiStrings.ClearPickerEmptyTitle,
        Subtitle = UiStrings.ClearPickerEmptySub,
        Icon = IconCatalog.CheckMark,
    };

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
                tags.Add(new Tag(UiStrings.ClearPickerRunningTag)
                {
                    Icon = IconCatalog.StatusStreaming,
                    Foreground = IconCatalog.StreamingColor,
                    Background = IconCatalog.StreamingBackground,
                });
            }

            tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));
            tags.Add(new Tag(UiStrings.FormatTurnsCount(session.TurnCount)));

            var clearCmd = SessionCommandBuilder.CreateClearMessagesCommand(_services, session, () => RaiseItemsChanged());
            var deleteCmd = SessionCommandBuilder.CreateDeleteSessionCommand(_services, session, () => RaiseItemsChanged(), goBackAfterDelete: false);

            var rel = MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc);
            var subtitle = isRunning
                ? UiStrings.ClearPickerRunningSub(rel)
                : UiStrings.ClearPickerHistorySub(session.TurnCount, rel);

            items[i] = new ListItem(clearCmd)
            {
                Section = isRunning ? UiStrings.ClearPickerSectionRunning : UiStrings.ClearPickerSectionHistory,
                Title = IconCatalog.FormatShortTitle(session.Title, 22),
                Subtitle = subtitle,
                Icon = isRunning ? IconCatalog.StatusStreaming : IconCatalog.GetModelIcon(session.ProviderId, session.Model),
                Tags = [.. tags],
                MoreCommands =
                [
                    new CommandContextItem(clearCmd)
                    {
                        Title = UiStrings.ClearPickerClearTitle,
                        Subtitle = UiStrings.ClearPickerClearSub,
                        Icon = IconCatalog.ClearMessages,
                    },
                    new CommandContextItem(deleteCmd)
                    {
                        Title = UiStrings.ClearPickerDeleteTitle,
                        Subtitle = UiStrings.ClearPickerDeleteSub,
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
