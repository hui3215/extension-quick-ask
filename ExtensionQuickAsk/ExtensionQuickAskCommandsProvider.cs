using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Commands;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Dock;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk;

public partial class ExtensionQuickAskCommandsProvider : CommandProvider, ICommandProvider2
{
    private const string SessionIdPrefix = "quickask.session.";

    private readonly AppServices _services;
    private readonly QuickAskLauncherPage _quickAskLauncherPage;
    private readonly QuickAskPage _quickAskFormPage;
    private readonly NewSessionPage _newSessionPage;
    private readonly SessionsListPage _sessionsListPage;
    private readonly ActiveTasksPage _activeTasksPage;
    private readonly ClearSessionPickerPage _clearSessionPickerPage;
    private readonly ProviderConfigListPage _providerConfigPage;
    private readonly ToolsListPage _toolsListPage;
    private readonly TokenUsageStatsPage _tokenUsageStatsPage;
    private readonly MemoriesListPage _memoriesListPage;
    private readonly TodoListPage _todoListPage;
    private readonly RenderDebuggerPage _renderDebuggerPage;
    private readonly SwitchModelPage _switchDefaultModelPage;
    private readonly ClearAllSessionsCommand _clearAllCommand;
    private readonly CommandItem _quickAskItem;
    private readonly CommandItem _continueRecentItem;
    private readonly CommandItem _sessionsItem;
    private readonly CommandItem _activeTasksItem;
    private readonly CommandItem _tokenUsageItem;
    private readonly CommandItem _memoriesItem;
    private readonly CommandItem _todoItem;
    private readonly CommandItem _providerConfigItem;
    private readonly CommandItem _renderDebuggerItem;
    private readonly QuickAskFallbackItem _fallbackAskItem;
    private readonly AiChatDockManager _dockManager;
    private ICommandItem[] _topLevelCommands;
    private readonly IFallbackCommandItem[] _fallbackCommands;
    private string? _lastContinueSessionId;
    private ChatSessionPage? _lastContinueSessionPage;
    private bool _disposed;

    public ExtensionQuickAskCommandsProvider()
        : this(new AppServices())
    {
    }

    internal ExtensionQuickAskCommandsProvider(AppServices services)
    {
        _services = services;
        Id = "com.quickask.aichat";
        DisplayName = UiStrings.ProviderDisplayName;
        Icon = IconCatalog.AppBrand;
        Settings = _services.CommandSettings;

        _quickAskLauncherPage = new QuickAskLauncherPage(_services, subscribeLiveEvents: true);
        _quickAskFormPage = new QuickAskPage(_services, subscribeLiveEvents: true);
        _newSessionPage = new NewSessionPage(_services, subscribeLiveEvents: true);
        _services.RegisterSharedPages(_quickAskLauncherPage, _quickAskFormPage, _newSessionPage);
        _sessionsListPage = new SessionsListPage(_services);
        _activeTasksPage = new ActiveTasksPage(_services);
        _clearSessionPickerPage = new ClearSessionPickerPage(_services);
        _providerConfigPage = new ProviderConfigListPage(_services);
        _toolsListPage = new ToolsListPage(_services);
        _tokenUsageStatsPage = new TokenUsageStatsPage(_services, RefreshTokenUsageItem, subscribeLiveEvents: true);
        _memoriesListPage = new MemoriesListPage(_services, RefreshMemoriesItem, subscribeLiveEvents: true);
        _todoListPage = new TodoListPage(_services, RefreshTodoItem, subscribeLiveEvents: true);
        _renderDebuggerPage = new RenderDebuggerPage(_services);
        _switchDefaultModelPage = new SwitchModelPage(_services, sessionId: null);
        _fallbackAskItem = new QuickAskFallbackItem(_services);

        _dockManager = new AiChatDockManager(
            _services,
            _quickAskLauncherPage,
            _quickAskFormPage,
            _sessionsListPage,
            _activeTasksPage,
            _providerConfigPage,
            _tokenUsageStatsPage,
            _memoriesListPage,
            _todoListPage);

        _clearAllCommand = new ClearAllSessionsCommand(_services, () =>
        {
            _dockManager.RefreshDockState();
            RefreshContinueRecentItem();
        });

        _quickAskItem = new CommandItem(_quickAskLauncherPage)
        {
            Icon = IconCatalog.QuickAsk,
        };

        _continueRecentItem = new CommandItem(_quickAskLauncherPage)
        {
            Title = UiStrings.TopContinueRecentTitle,
            Subtitle = UiStrings.TopContinueRecentEmptySubtitle,
            Icon = IconCatalog.Sessions,
        };

        _sessionsItem = new CommandItem(_sessionsListPage)
        {
            Icon = IconCatalog.Sessions,
        };

        _activeTasksItem = new CommandItem(_activeTasksPage)
        {
            Icon = IconCatalog.ActiveTasks,
        };

        _tokenUsageItem = new CommandItem(_tokenUsageStatsPage)
        {
            Title = UiStrings.TopTokenUsageTitle,
            Subtitle = UiStrings.TopTokenUsageInitialSubtitle,
            Icon = IconCatalog.TokenStats,
        };

        _memoriesItem = new CommandItem(_memoriesListPage)
        {
            Title = UiStrings.TopMemoriesTitle,
            Subtitle = UiStrings.TopMemoriesInitialSubtitle,
            Icon = IconCatalog.Memory,
        };

        _todoItem = new CommandItem(_todoListPage)
        {
            Title = UiStrings.TopTodosTitle,
            Subtitle = UiStrings.TopTodosInitialSubtitle,
            Icon = IconCatalog.TodoList,
        };

        _providerConfigItem = new CommandItem(_providerConfigPage)
        {
            Icon = IconCatalog.ProviderConfig,
        };

        _renderDebuggerItem = new CommandItem(_renderDebuggerPage)
        {
            Icon = IconCatalog.Tools,
        };

        ApplyLocalizedTopLevelChrome();

        _topLevelCommands = BuildTopLevelCommands(_services.SettingsManager.GetSnapshot().GetRenderFeatureFlags());

        _fallbackCommands = [_fallbackAskItem];
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.TaskManager.TokenUsageRecorded += RefreshTokenUsageItem;
        _services.TaskManager.MemoriesChanged += RefreshMemoriesItem;
        _services.TaskManager.TodosChanged += RefreshTodoItem;
        _services.RenderSettingsChanged += OnRenderSettingsChanged;
        _services.DataRestored += OnDataRestored;
        AppLocalization.LanguageChanged += OnLanguageChanged;
        RefreshContinueRecentItem();
        RefreshTokenUsageItem();
        RefreshMemoriesItem();
        RefreshTodoItem();
    }

    public override ICommandItem[] TopLevelCommands() => _topLevelCommands;

    public override IFallbackCommandItem[] FallbackCommands() => _fallbackCommands;

    public override ICommandItem[] GetDockBands() => [_dockManager.DockBand];

    /// <summary>
    /// Registers <see cref="IFallbackCommandItem2"/> in Command Palette's WinRT type cache so the
    /// host reliably reads <see cref="QuickAskFallbackItem.FallbackId"/> across the out-of-proc ABI
    /// (missing from SDK 0.11's default stubs, which caused fallback ID drift on every keystroke).
    /// </summary>
    object[] ICommandProvider2.GetApiExtensionStubs() =>
    [
        .. base.GetApiExtensionStubs(),
        new SupportFallbackCommandItem2Stub(),
    ];

    public override ICommandItem? GetCommandItem(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        if (string.Equals(id, AiChatDockManager.DockBandId, StringComparison.Ordinal))
        {
            return _dockManager.DockBand;
        }

        foreach (var item in _topLevelCommands)
        {
            if (item.Command is ICommand cmd && string.Equals(cmd.Id, id, StringComparison.Ordinal))
            {
                return item;
            }
        }

        // Preserve 100% backward compatibility for nested/legacy IDs pinned to Dock
        if (string.Equals(id, _quickAskFormPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_quickAskFormPage)
            {
                Title = UiStrings.LegacyPinnedMultilineTitle,
                Icon = IconCatalog.AttachFile,
            };
        }

        if (string.Equals(id, _newSessionPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_newSessionPage)
            {
                Title = UiStrings.LegacyPinnedNewSessionTitle,
                Icon = IconCatalog.NewSession,
            };
        }

        if (string.Equals(id, _clearSessionPickerPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_clearSessionPickerPage)
            {
                Title = UiStrings.LegacyPinnedClearSessionTitle,
                Icon = IconCatalog.ClearMessages,
            };
        }

        if (string.Equals(id, _clearAllCommand.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_clearAllCommand)
            {
                Title = UiStrings.LegacyPinnedClearAllTitle,
                Icon = IconCatalog.Delete,
            };
        }

        if (string.Equals(id, _switchDefaultModelPage.Id, StringComparison.Ordinal))
        {
            return new CommandItem(_switchDefaultModelPage)
            {
                Title = UiStrings.LegacyPinnedSwitchModelTitle,
                Icon = IconCatalog.SwitchModel,
            };
        }

        // Allow pinning any individual AI chat session directly to the Command Palette Dock
        if (id.StartsWith(SessionIdPrefix, StringComparison.Ordinal))
        {
            var sessionId = id[SessionIdPrefix.Length..];
            var session = _services.Repository.GetSession(sessionId);
            if (session is not null)
            {
                var itemIcon = IconCatalog.GetStatusOrModelIcon(session.Status, session.ProviderId, session.Model);
                var page = _services.PageRegistry.GetLazyOrExisting(session.Id, session.Title, itemIcon);
                return new CommandItem(page)
                {
                    Title = IconCatalog.FormatShortTitle(session.Title, 16),
                    Subtitle = UiStrings.PinnedSessionSubtitle(session.Model, session.TurnCount),
                    Icon = itemIcon,
                };
            }
        }

        return null;
    }

    public override void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            AppLocalization.LanguageChanged -= OnLanguageChanged;
            _services.DataRestored -= OnDataRestored;
            _services.RenderSettingsChanged -= OnRenderSettingsChanged;
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.TaskManager.TokenUsageRecorded -= RefreshTokenUsageItem;
            _services.TaskManager.MemoriesChanged -= RefreshMemoriesItem;
            _services.TaskManager.TodosChanged -= RefreshTodoItem;
            _fallbackAskItem.Dispose();
            _dockManager.Dispose();
            _quickAskLauncherPage.Dispose();
            _quickAskFormPage.Dispose();
            _newSessionPage.Dispose();
            _sessionsListPage.Dispose();
            _activeTasksPage.Dispose();
            _tokenUsageStatsPage.Dispose();
            _memoriesListPage.Dispose();
            _todoListPage.Dispose();
        }

        GC.SuppressFinalize(this);
        base.Dispose();
    }

    private void OnLanguageChanged(AppLanguage _)
    {
        if (_disposed)
        {
            return;
        }

        DisplayName = UiStrings.ProviderDisplayName;
        ApplyLocalizedTopLevelChrome();

        _quickAskLauncherPage.RefreshLocalizedChrome();
        _quickAskFormPage.RefreshLocalizedChrome();
        _newSessionPage.RefreshLocalizedChrome();
        _sessionsListPage.RefreshLocalizedChrome();
        _activeTasksPage.RefreshLocalizedChrome();
        _clearSessionPickerPage.RefreshLocalizedChrome();
        _providerConfigPage.RefreshLocalizedChrome();
        _toolsListPage.RefreshLocalizedChrome();
        _tokenUsageStatsPage.RefreshLocalizedChrome();
        _memoriesListPage.RefreshLocalizedChrome();
        _todoListPage.RefreshLocalizedChrome();
        _renderDebuggerPage.RefreshLocalizedChrome();
        _switchDefaultModelPage.RefreshLocalizedChrome();

        RefreshContinueRecentItem();
        RefreshTokenUsageItem();
        RefreshMemoriesItem();
        RefreshTodoItem();
        RaiseItemsChanged();
    }

    private void ApplyLocalizedTopLevelChrome()
    {
        _clearAllCommand.Name = UiStrings.ClearAllCmdName;

        _quickAskItem.Title = UiStrings.TopQuickAskTitle;
        _quickAskItem.Subtitle = UiStrings.TopQuickAskSubtitle;
        _quickAskItem.MoreCommands =
        [
            new CommandContextItem(_quickAskFormPage)
            {
                Title = UiStrings.TopMultilineFormTitle,
                Icon = IconCatalog.AttachFile,
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            },
            new CommandContextItem(_newSessionPage)
            {
                Title = UiStrings.TopNewSessionTitle,
                Icon = IconCatalog.NewSession,
            },
            new CommandContextItem(_switchDefaultModelPage)
            {
                Title = UiStrings.TopSwitchDefaultModelTitle,
                Icon = IconCatalog.SwitchModel,
                RequestedShortcut = KeyboardShortcuts.SwitchModel,
            },
            new CommandContextItem(_providerConfigPage)
            {
                Title = UiStrings.TopProviderConfigShort,
                Icon = IconCatalog.ProviderConfig,
            },
            new CommandContextItem(_toolsListPage)
            {
                Title = UiStrings.TopToolsTitle,
                Icon = IconCatalog.Tools,
            },
            new CommandContextItem(_services.SettingsPage)
            {
                Title = UiStrings.TopOpenGlobalSettingsTitle,
                Icon = IconCatalog.Settings,
            },
        ];

        _sessionsItem.Title = UiStrings.TopSessionsListTitle;
        _sessionsItem.Subtitle = UiStrings.TopSessionsListSubtitle;
        _sessionsItem.MoreCommands =
        [
            new CommandContextItem(_newSessionPage)
            {
                Title = UiStrings.TopNewSessionTitle,
                Icon = IconCatalog.NewSession,
            },
            new CommandContextItem(_activeTasksPage)
            {
                Title = UiStrings.TopViewActiveTasksTitle,
                Icon = IconCatalog.ActiveTasks,
            },
            new Separator(),
            new CommandContextItem(_clearSessionPickerPage)
            {
                Title = UiStrings.TopClearSpecificSessionTitle,
                Icon = IconCatalog.ClearMessages,
            },
            new CommandContextItem(_clearAllCommand)
            {
                Title = UiStrings.TopClearAllSessionsTitle,
                Icon = IconCatalog.Delete,
                IsCritical = true,
            },
        ];

        _activeTasksItem.Title = UiStrings.TopActiveTasksTitle;
        _activeTasksItem.Subtitle = UiStrings.TopActiveTasksSubtitle;

        _todoItem.Title = UiStrings.TopTodosTitle;
        _memoriesItem.Title = UiStrings.TopMemoriesTitle;
        _tokenUsageItem.Title = UiStrings.TopTokenUsageTitle;

        _providerConfigItem.Title = UiStrings.TopProviderConfigTitle;
        _providerConfigItem.Subtitle = UiStrings.TopProviderConfigSubtitle;
        _renderDebuggerItem.Title = UiStrings.TopRenderDebuggerTitle;
        _renderDebuggerItem.Subtitle = UiStrings.TopRenderDebuggerSubtitle;
        _providerConfigItem.MoreCommands =
        [
            new CommandContextItem(_switchDefaultModelPage)
            {
                Title = UiStrings.TopSwitchDefaultModelShort,
                Icon = IconCatalog.SwitchModel,
                RequestedShortcut = KeyboardShortcuts.SwitchModel,
            },
            new CommandContextItem(_toolsListPage)
            {
                Title = UiStrings.TopToolsTitle,
                Icon = IconCatalog.Tools,
            },
            new CommandContextItem(_services.SettingsPage)
            {
                Title = UiStrings.TopOpenGlobalSettingsTitle,
                Icon = IconCatalog.Settings,
            },
        ];
    }

    private void OnRenderSettingsChanged(RenderFeatureFlags flags)
    {
        if (_disposed)
        {
            return;
        }

        var next = BuildTopLevelCommands(flags);
        if (next.Length != _topLevelCommands.Length)
        {
            _topLevelCommands = next;
            RaiseItemsChanged();
        }
    }

    private void OnDataRestored()
    {
        if (_disposed)
        {
            return;
        }

        _quickAskLauncherPage.RefreshLocalizedChrome();
        _sessionsListPage.RefreshLocalizedChrome();
        _activeTasksPage.RefreshLocalizedChrome();
        _providerConfigPage.RefreshLocalizedChrome();
        _toolsListPage.RefreshLocalizedChrome();
        _tokenUsageStatsPage.RefreshLocalizedChrome();
        _memoriesListPage.RefreshLocalizedChrome();
        _todoListPage.RefreshLocalizedChrome();
        _switchDefaultModelPage.RefreshLocalizedChrome();

        _dockManager.RefreshDockState();
        RefreshContinueRecentItem();
        RefreshTokenUsageItem();
        RefreshMemoriesItem();
        RefreshTodoItem();

        var next = BuildTopLevelCommands(_services.SettingsManager.GetSnapshot().GetRenderFeatureFlags());
        _topLevelCommands = next;
        RaiseItemsChanged();
    }

    private ICommandItem[] BuildTopLevelCommands(RenderFeatureFlags flags)
    {
        var showDebugger = flags.ShowRenderDebugger;
#if DEBUG
        showDebugger = true;
#endif
        if (!showDebugger)
        {
            return
            [
                _quickAskItem,
                _continueRecentItem,
                _sessionsItem,
                _activeTasksItem,
                _todoItem,
                _memoriesItem,
                _tokenUsageItem,
                _providerConfigItem,
            ];
        }

        return
        [
            _quickAskItem,
            _continueRecentItem,
            _sessionsItem,
            _activeTasksItem,
            _todoItem,
            _memoriesItem,
            _tokenUsageItem,
            _providerConfigItem,
            _renderDebuggerItem,
        ];
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh)
        {
            RefreshContinueRecentItem();
        }
    }

    private void RefreshTodoItem()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var counts = _services.Repository.GetTodoSummaryCounts();
            _todoItem.Subtitle = counts.OpenCount == 0 && counts.CompletedCount == 0
                ? UiStrings.TopTodosEmptySubtitle
                : UiStrings.TopTodosCounts(counts.OpenCount, counts.DueTodayCount, counts.OverdueCount);
        }
        catch
        {
            _todoItem.Subtitle = UiStrings.TopTodosFallbackSubtitle;
        }
    }

    private void RefreshMemoriesItem()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var counts = _services.Repository.GetMemorySummaryCounts();
            _memoriesItem.Subtitle = counts.Total == 0
                ? UiStrings.TopMemoriesEmptySubtitle
                : UiStrings.TopMemoriesCounts(counts.Total, counts.Enabled, counts.Pinned);
        }
        catch
        {
            _memoriesItem.Subtitle = UiStrings.TopMemoriesFallbackSubtitle;
        }
    }

    private void RefreshTokenUsageItem()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var summary = _services.Repository.GetQuickTokenSummary();
            var today = TokenUsageReportFormatter.FormatLocalizedTokens(summary.TodayTokens);
            var month = TokenUsageReportFormatter.FormatLocalizedTokens(summary.MonthTokens);
            _tokenUsageItem.Subtitle = summary.MonthRequests == 0
                ? UiStrings.TopTokenUsageEmptySubtitle
                : UiStrings.TopTokenUsageSummary(today, month);
        }
        catch
        {
            _tokenUsageItem.Subtitle = UiStrings.TopTokenUsageFallbackSubtitle;
        }
    }

    private void RefreshContinueRecentItem()
    {
        var sessions = _services.Repository.QuerySessions(limit: 20);
        if (sessions.Count == 0)
        {
            _continueRecentItem.Command = _quickAskLauncherPage;
            _continueRecentItem.Title = UiStrings.TopContinueRecentTitle;
            _continueRecentItem.Subtitle = UiStrings.TopContinueRecentEmptySubtitle;
            _continueRecentItem.Icon = IconCatalog.Sessions;
            _continueRecentItem.MoreCommands = [];
            return;
        }

        var target = sessions
            .OrderByDescending(s =>
            {
                var eff = _services.TaskManager.GetLiveSnapshot(s.Id)?.Status ?? s.Status;
                return eff switch
                {
                    SessionRunStatus.CompletedUnread => 4,
                    SessionRunStatus.Streaming or SessionRunStatus.Pending => 3,
                    SessionRunStatus.Error or SessionRunStatus.Paused => 2,
                    _ => 1,
                };
            })
            .ThenByDescending(s => s.UpdatedAtUtc)
            .First();

        var live = _services.TaskManager.GetLiveSnapshot(target.Id);
        var effStatus = live?.Status ?? target.Status;
        var itemIcon = IconCatalog.GetStatusOrModelIcon(effStatus, target.ProviderId, target.Model);
        var page = GetOrReuseContinueSessionPage(target, itemIcon);

        var statusPrefix = UiStrings.TopContinueStatusPrefix(effStatus);

        if (!ReferenceEquals(_continueRecentItem.Command, page))
        {
            _continueRecentItem.Command = page;
        }

        _continueRecentItem.Title = UiStrings.TopContinueRecentWithTitle(statusPrefix, IconCatalog.FormatShortTitle(target.Title, 18));
        _continueRecentItem.Subtitle = UiStrings.TopContinueRecentSubtitle(
            AiProviderMetadata.GetShortTagName(target.ProviderId),
            target.Model,
            target.TurnCount,
            MarkdownConversationFormatter.FormatRelativeTime(target.UpdatedAtUtc));
        _continueRecentItem.Icon = itemIcon;
        _continueRecentItem.MoreCommands =
        [
            new CommandContextItem(new QuickFollowUpPage(_services, target.Id, initialTitle: target.Title, initialProviderId: target.ProviderId))
            {
                Title = UiStrings.TopDirectFollowUp,
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, target.Id, codeBlockOnly: false))
            {
                Title = UiStrings.TopCopyFullReply,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, target.Id, codeBlockOnly: true))
            {
                Title = UiStrings.TopCopyCodeBlock,
                Icon = IconCatalog.CodeBlock,
                RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
            },
        ];
    }

    private ChatSessionPage GetOrReuseContinueSessionPage(ChatSession target, IconInfo icon)
    {
        var existing = _services.PageRegistry.TryGet(target.Id);
        if (existing is not null)
        {
            _lastContinueSessionId = target.Id;
            _lastContinueSessionPage = existing;
            return existing;
        }

        if (string.Equals(_lastContinueSessionId, target.Id, StringComparison.Ordinal) && _lastContinueSessionPage is not null)
        {
            return _lastContinueSessionPage;
        }

        _lastContinueSessionId = target.Id;
        _lastContinueSessionPage = ChatSessionPage.CreateLazy(_services, target.Id, target.Title, icon);
        return _lastContinueSessionPage;
    }

    private sealed partial class SupportFallbackCommandItem2Stub : IFallbackCommandItem2
    {
        public string Title => string.Empty;

        public string Subtitle => string.Empty;

        public IIconInfo Icon => null!;

        public ICommand Command => null!;

        public IContextItem[] MoreCommands => [];

        public IFallbackHandler FallbackHandler => null!;

        public string DisplayTitle => string.Empty;

        public string Id => string.Empty;

        public event Windows.Foundation.TypedEventHandler<object, IPropChangedEventArgs> PropChanged
        {
            add { }
            remove { }
        }
    }

    private sealed partial class ClearAllSessionsCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly Action _afterClear;

        public ClearAllSessionsCommand(AppServices services, Action afterClear)
        {
            _services = services;
            _afterClear = afterClear;
            Id = "quickask.cmd.clear-all";
            Name = UiStrings.ClearAllCmdName;
            Icon = IconCatalog.Delete;
        }

        public override ICommandResult Invoke()
        {
            var totalSessions = _services.Repository.GetSessionCount();
            var runningTasks = _services.TaskManager.RunningTaskCount;

            if (totalSessions == 0 && runningTasks == 0)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ClearAllNothingToast,
                    Result = CommandResult.KeepOpen(),
                });
            }

            var runningWarning = runningTasks > 0
                ? UiStrings.ClearAllRunningWarning(runningTasks)
                : string.Empty;

            return CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.ClearAllConfirmTitle(totalSessions),
                Description = UiStrings.ClearAllConfirmDesc(runningWarning),
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.TaskManager.DeleteAllSessions();
                    _services.PageRegistry.ClearAll();
                    _afterClear();
                })
                {
                    Name = UiStrings.ClearAllConfirmPrimary(totalSessions),
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.ClearAllSuccessToast(totalSessions),
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            });
        }
    }
}
