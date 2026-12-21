using System;
using System.Collections.Generic;
using System.Threading;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Dock;

internal sealed partial class AiChatDockManager : IDisposable
{
    public const string DockBandId = "com.quickask.aichat.dock.statusband";

    private readonly AppServices _services;
    private readonly QuickAskLauncherPage _quickAskLauncherPage;
    private readonly QuickAskPage _quickAskFormPage;
    private readonly SessionsListPage _sessionsListPage;
    private readonly ActiveTasksPage _activeTasksPage;
    private readonly ProviderConfigListPage _providerConfigPage;
    private readonly TokenUsageStatsPage _tokenUsageStatsPage;
    private readonly MemoriesListPage _memoriesListPage;
    private readonly TodoListPage _todoListPage;
    private readonly ListItem _primaryStatusItem;
    private readonly ListItem _quickAskIconButton;
    private readonly LocalizedDockBand _dockBand;
    private readonly Lock _updateLock = new();
    private bool _disposed;

    public AiChatDockManager(
        AppServices services,
        QuickAskLauncherPage quickAskLauncherPage,
        QuickAskPage quickAskFormPage,
        SessionsListPage sessionsListPage,
        ActiveTasksPage activeTasksPage,
        ProviderConfigListPage providerConfigPage,
        TokenUsageStatsPage tokenUsageStatsPage,
        MemoriesListPage memoriesListPage,
        TodoListPage todoListPage)
    {
        _services = services;
        _quickAskLauncherPage = quickAskLauncherPage;
        _quickAskFormPage = quickAskFormPage;
        _sessionsListPage = sessionsListPage;
        _activeTasksPage = activeTasksPage;
        _providerConfigPage = providerConfigPage;
        _tokenUsageStatsPage = tokenUsageStatsPage;
        _memoriesListPage = memoriesListPage;
        _todoListPage = todoListPage;

        _primaryStatusItem = new ListItem(_quickAskLauncherPage)
        {
            Title = UiStrings.DockIdleTitle,
            Subtitle = UiStrings.DockQuickAskInitialSub,
            Icon = IconCatalog.AppBrand,
        };

        _quickAskIconButton = new ListItem(_quickAskLauncherPage)
        {
            Title = string.Empty,
            Subtitle = UiStrings.DockQuickAskButtonTooltip,
            Icon = IconCatalog.QuickAsk,
        };

        _dockBand = new LocalizedDockBand(
            [_primaryStatusItem, _quickAskIconButton],
            DockBandId,
            UiStrings.DockBandTitle)
        {
            Icon = IconCatalog.AppBrand,
        };

        _services.TaskManager.DockStateChanged += RefreshDockState;
        AppLocalization.LanguageChanged += OnLanguageChanged;
        RefreshDockState();
    }

    public ICommandItem DockBand => _dockBand;

    public void RefreshDockState()
    {
        lock (_updateLock)
        {
            if (_disposed)
            {
                return;
            }

            var summary = _services.TaskManager.GetDockSummary();
            var multiTasks = summary.TotalAttentionCount > 1;

            if (summary.IsAllIdle)
            {
                _primaryStatusItem.Icon = IconCatalog.AppBrand;
                _primaryStatusItem.Title = UiStrings.DockIdleTitle;
                _primaryStatusItem.Subtitle = UiStrings.DockIdleSubtitle;
                _primaryStatusItem.Command = _quickAskLauncherPage;
            }
            else if (multiTasks)
            {
                var parts = new List<string>(3);
                if (summary.StreamingCount > 0)
                {
                    parts.Add(UiStrings.DockMultiStreaming(summary.StreamingCount));
                }

                if (summary.UnreadCount > 0)
                {
                    parts.Add(UiStrings.DockMultiUnread(summary.UnreadCount));
                }

                if (summary.ErrorCount > 0)
                {
                    parts.Add(UiStrings.DockMultiError(summary.ErrorCount));
                }

                _primaryStatusItem.Icon = summary.StreamingCount > 0
                    ? IconCatalog.StatusStreaming
                    : summary.ErrorCount > 0
                        ? IconCatalog.StatusError
                        : IconCatalog.StatusUnread;
                _primaryStatusItem.Title = string.Join(" · ", parts);
                _primaryStatusItem.Subtitle = UiStrings.TopViewActiveTasksTitle;
                _primaryStatusItem.Command = _activeTasksPage;
            }
            else if (summary.StreamingCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                var snap = summary.PrimaryFocusSnapshot;
                _primaryStatusItem.Icon = IconCatalog.StatusStreaming;
                _primaryStatusItem.Title = UiStrings.DockStreamingTitle(IconCatalog.FormatShortTitle(focus.Title, 10));
                _primaryStatusItem.Subtitle = snap is not null
                    ? UiStrings.DockStreamingProgress(snap.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(snap.ElapsedMs))
                    : UiStrings.DockConnecting;
                _primaryStatusItem.Command = _services.PageRegistry.GetOrCreate(focus.Id);
            }
            else if (summary.UnreadCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                _primaryStatusItem.Icon = IconCatalog.StatusUnread;
                _primaryStatusItem.Title = UiStrings.DockUnreadTitle(IconCatalog.FormatShortTitle(focus.Title, 10));
                _primaryStatusItem.Subtitle = UiStrings.DockUnreadSubtitle;
                _primaryStatusItem.Command = _services.PageRegistry.GetOrCreate(focus.Id);
            }
            else if (summary.ErrorCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                _primaryStatusItem.Icon = IconCatalog.StatusError;
                _primaryStatusItem.Title = UiStrings.DockErrorTitle;
                _primaryStatusItem.Subtitle = UiStrings.DockErrorSubtitle(IconCatalog.FormatShortTitle(focus.Title, 12));
                _primaryStatusItem.Command = _services.PageRegistry.GetOrCreate(focus.Id);
            }
            else if (summary.PausedCount > 0 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                _primaryStatusItem.Icon = IconCatalog.StatusPaused;
                _primaryStatusItem.Title = UiStrings.DockPausedTitle(summary.PausedCount);
                _primaryStatusItem.Subtitle = UiStrings.DockPausedSubtitle(IconCatalog.FormatShortTitle(focus.Title, 12));
                _primaryStatusItem.Command = summary.PausedCount == 1
                    ? _services.PageRegistry.GetOrCreate(focus.Id)
                    : _activeTasksPage;
            }

            _primaryStatusItem.MoreCommands = BuildDockContextMenu(summary);
        }
    }

    public void Dispose()
    {
        lock (_updateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _services.TaskManager.DockStateChanged -= RefreshDockState;
            AppLocalization.LanguageChanged -= OnLanguageChanged;
        }
    }

    private void OnLanguageChanged(AppLanguage _)
    {
        lock (_updateLock)
        {
            if (_disposed)
            {
                return;
            }

            _quickAskIconButton.Subtitle = UiStrings.DockQuickAskButtonTooltip;
            _dockBand.NotifyTitleChanged();
        }

        RefreshDockState();
    }

    private IContextItem[] BuildDockContextMenu(DockStatusSummary summary)
    {
        var items = new List<IContextItem>
        {
            new CommandContextItem(_quickAskLauncherPage)
            {
                Title = UiStrings.DockMenuNewQuickAsk,
                Icon = IconCatalog.QuickAsk,
            },
            new CommandContextItem(_quickAskFormPage)
            {
                Title = UiStrings.LegacyPinnedMultilineTitle,
                Icon = IconCatalog.AttachFile,
            },
        };

        if (summary.StreamingCount == 1 && summary.PrimaryFocusSession is not null)
        {
            var focusId = summary.PrimaryFocusSession.Id;
            var focusTitle = summary.PrimaryFocusSession.Title;
            items.Add(new CommandContextItem(new AnonymousCommand(() => _services.TaskManager.StopSession(focusId))
            {
                Name = UiStrings.DockMenuStopCurrent,
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.DockMenuStoppedToast(focusTitle),
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = UiStrings.DockMenuStopCurrent,
            });
        }
        else if (summary.StreamingCount > 1)
        {
            items.Add(new CommandContextItem(new AnonymousCommand(() => _services.TaskManager.StopAllTasks())
            {
                Name = UiStrings.DockMenuStopAll,
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.DockMenuStoppedAllToast,
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = UiStrings.DockMenuStopAllWithCount(summary.StreamingCount),
            });
        }

        if (!summary.IsAllIdle)
        {
            items.Add(new CommandContextItem(_activeTasksPage)
            {
                Title = UiStrings.TopViewActiveTasksTitle,
                Icon = IconCatalog.ActiveTasks,
            });
        }

        items.Add(new CommandContextItem(_sessionsListPage)
        {
            Title = UiStrings.DockMenuViewAllSessions,
            Icon = IconCatalog.Sessions,
        });

        items.Add(new CommandContextItem(_todoListPage)
        {
            Title = UiStrings.TopTodosTitle,
            Icon = IconCatalog.TodoList,
        });

        items.Add(new CommandContextItem(_memoriesListPage)
        {
            Title = UiStrings.TopMemoriesTitle,
            Icon = IconCatalog.Memory,
        });

        items.Add(new CommandContextItem(_tokenUsageStatsPage)
        {
            Title = UiStrings.TopTokenUsageTitle,
            Icon = IconCatalog.TokenStats,
        });

        items.Add(new CommandContextItem(_providerConfigPage)
        {
            Title = UiStrings.TopProviderConfigShort,
            Icon = IconCatalog.ProviderConfig,
        });

        return [.. items];
    }

    private sealed partial class LocalizedDockBand : WrappedDockItem
    {
        public LocalizedDockBand(IListItem[] items, string id, string title)
            : base(items, id, title)
        {
        }

        public override string Title => UiStrings.DockBandTitle;

        public void NotifyTitleChanged() => OnPropertyChanged(nameof(Title));
    }
}
