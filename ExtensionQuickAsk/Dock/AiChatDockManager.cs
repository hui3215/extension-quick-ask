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
    private string _lastDockMenuSignature = string.Empty;
    private string? _lastFocusSessionId;
    private ChatSessionPage? _lastFocusSessionPage;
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
            IIconInfo? nextIcon = _primaryStatusItem.Icon;
            string nextTitle = _primaryStatusItem.Title;
            string nextSubtitle = _primaryStatusItem.Subtitle;
            ICommand? nextCommand = _primaryStatusItem.Command;

            if (summary.IsAllIdle)
            {
                nextIcon = IconCatalog.AppBrand;
                nextTitle = UiStrings.DockIdleTitle;
                nextSubtitle = UiStrings.DockIdleSubtitle;
                nextCommand = _quickAskLauncherPage;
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

                nextIcon = summary.StreamingCount > 0
                    ? IconCatalog.StatusStreaming
                    : summary.ErrorCount > 0
                        ? IconCatalog.StatusError
                        : IconCatalog.StatusUnread;
                nextTitle = string.Join(" · ", parts);
                nextSubtitle = UiStrings.TopViewActiveTasksTitle;
                nextCommand = _activeTasksPage;
            }
            else if (summary.StreamingCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                var snap = summary.PrimaryFocusSnapshot;
                nextIcon = IconCatalog.StatusStreaming;
                nextTitle = UiStrings.DockStreamingTitle(IconCatalog.FormatShortTitle(focus.Title, 10));
                nextSubtitle = snap is not null
                    ? UiStrings.DockStreamingProgress(snap.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(snap.ElapsedMs))
                    : UiStrings.DockConnecting;
                nextCommand = GetOrReuseFocusSessionPageLocked(focus, IconCatalog.StatusStreaming);
            }
            else if (summary.UnreadCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                nextIcon = IconCatalog.StatusUnread;
                nextTitle = UiStrings.DockUnreadTitle(IconCatalog.FormatShortTitle(focus.Title, 10));
                nextSubtitle = UiStrings.DockUnreadSubtitle;
                nextCommand = GetOrReuseFocusSessionPageLocked(focus, IconCatalog.StatusUnread);
            }
            else if (summary.ErrorCount == 1 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                nextIcon = IconCatalog.StatusError;
                nextTitle = UiStrings.DockErrorTitle;
                nextSubtitle = UiStrings.DockErrorSubtitle(IconCatalog.FormatShortTitle(focus.Title, 12));
                nextCommand = GetOrReuseFocusSessionPageLocked(focus, IconCatalog.StatusError);
            }
            else if (summary.PausedCount > 0 && summary.PrimaryFocusSession is not null)
            {
                var focus = summary.PrimaryFocusSession;
                nextIcon = IconCatalog.StatusPaused;
                nextTitle = UiStrings.DockPausedTitle(summary.PausedCount);
                nextSubtitle = UiStrings.DockPausedSubtitle(IconCatalog.FormatShortTitle(focus.Title, 12));
                nextCommand = summary.PausedCount == 1
                    ? GetOrReuseFocusSessionPageLocked(focus, IconCatalog.StatusPaused)
                    : _activeTasksPage;
            }

            if (!ReferenceEquals(_primaryStatusItem.Icon, nextIcon))
            {
                _primaryStatusItem.Icon = nextIcon;
            }

            if (!string.Equals(_primaryStatusItem.Title, nextTitle, StringComparison.Ordinal))
            {
                _primaryStatusItem.Title = nextTitle;
            }

            if (!string.Equals(_primaryStatusItem.Subtitle, nextSubtitle, StringComparison.Ordinal))
            {
                _primaryStatusItem.Subtitle = nextSubtitle;
            }

            if (!ReferenceEquals(_primaryStatusItem.Command, nextCommand))
            {
                _primaryStatusItem.Command = nextCommand;
            }

            var menuSig = $"{AppLocalization.CurrentLanguageTag}|{summary.IsAllIdle}|{summary.StreamingCount}|{summary.PrimaryFocusSession?.Id}|{summary.PrimaryFocusSession?.Title}";
            if (!string.Equals(_lastDockMenuSignature, menuSig, StringComparison.Ordinal))
            {
                _lastDockMenuSignature = menuSig;
                _primaryStatusItem.MoreCommands = BuildDockContextMenu(summary);
            }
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

    private ChatSessionPage GetOrReuseFocusSessionPageLocked(Core.Models.ChatSession focus, IconInfo icon)
    {
        var existing = _services.PageRegistry.TryGet(focus.Id);
        if (existing is not null)
        {
            _lastFocusSessionId = focus.Id;
            _lastFocusSessionPage = existing;
            return existing;
        }

        if (string.Equals(_lastFocusSessionId, focus.Id, StringComparison.Ordinal) && _lastFocusSessionPage is not null)
        {
            return _lastFocusSessionPage;
        }

        _lastFocusSessionId = focus.Id;
        _lastFocusSessionPage = ChatSessionPage.CreateLazy(_services, focus.Id, focus.Title, icon);
        return _lastFocusSessionPage;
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
