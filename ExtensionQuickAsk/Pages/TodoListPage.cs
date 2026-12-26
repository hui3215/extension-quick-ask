using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class TodoListPage : DynamicListPage, IDisposable
{
    public const string CommandId = "quickask.cmd.todos";

    private readonly AppServices _services;
    private TodoListFilters _filters;
    private readonly Action? _onTodosMutated;
    private readonly bool _subscribed;
    private bool _disposed;

    public TodoListPage(AppServices services, Action? onTodosMutated = null, bool subscribeLiveEvents = false)
    {
        _services = services;
        _onTodosMutated = onTodosMutated;
        _subscribed = subscribeLiveEvents;
        Id = CommandId;
        Name = UiStrings.TodoPageName;
        Title = UiStrings.TopTodosTitle;
        Icon = IconCatalog.TodoList;
        AccentColor = IconCatalog.TodoAccent;
        PlaceholderText = UiStrings.TodoPlaceholder;
        ShowDetails = true;

        _filters = CreateFilters("open");
        Filters = _filters;

        if (_subscribed)
        {
            _services.TaskManager.TodosChanged += OnTodosChanged;
        }
    }

    internal void RefreshLocalizedChrome()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.TodoPageName;
        Title = UiStrings.TopTodosTitle;
        PlaceholderText = UiStrings.TodoPlaceholder;
        _filters = CreateFilters(_filters.CurrentFilterId);
        Filters = _filters;
        RaiseItemsChanged();
    }

    private TodoListFilters CreateFilters(string? currentFilterId)
    {
        var filters = new TodoListFilters(currentFilterId);
        filters.PropChanged += (_, _) => RaiseItemsChanged();
        return filters;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();

        var query = SearchText?.Trim() ?? string.Empty;
        var parsedInput = !string.IsNullOrWhiteSpace(query) ? TodoQuickInputParser.Parse(query) : null;
        var todos = _services.Repository.QueryTodos(query, _filters.CurrentFilterId, limit: 200);
        var items = new List<IListItem>(todos.Count + 2);
        var nowLocal = DateTimeOffset.Now;
        var todayEndUtc = new DateTimeOffset(nowLocal.Date.AddDays(1).AddTicks(-1), nowLocal.Offset).ToUnixTimeMilliseconds();
        var nowUtc = nowLocal.ToUnixTimeMilliseconds();

        var newBlankForm = new EditTodoFormPage(_services, existingTodo: null, initialDraft: null, onSaved: NotifyChanged);

        // Zero-form inline quick capture: preview parsed priority, category & due/reminder tags in real time
        if (parsedInput is not null)
        {
            items.Add(BuildQuickCreateItem(parsedInput));
        }

        if (todos.Count == 0 && items.Count == 0)
        {
            items.Add(BuildEmptyGuidanceItem(newBlankForm));
            return [.. items];
        }

        var openTodosForPlan = todos.Where(static t => t.IsOpen).ToList();
        if (openTodosForPlan.Count == 0)
        {
            openTodosForPlan = [.. _services.Repository.QueryTodos(filterId: "open", limit: 30)];
        }

        var ordered = todos
            .Select(t =>
            {
                var (rank, sectionName) = ResolveSection(t, nowUtc, todayEndUtc);
                return (Todo: t, Rank: rank, Section: sectionName);
            })
            .OrderBy(x => x.Rank)
            .ThenByDescending(x => x.Todo.Priority)
            .ThenBy(x => x.Todo.DueAtUtc ?? long.MaxValue)
            .ThenByDescending(x => x.Todo.UpdatedAtUtc)
            .ToList();

        var filteredListForCopy = ordered.Select(x => x.Todo).ToList();
        var completedCount = _services.Repository.GetTodoSummaryCounts(nowLocal).CompletedCount;
        var sourceSessionIds = ordered
            .Where(static x => !string.IsNullOrWhiteSpace(x.Todo.SourceSessionId))
            .Select(static x => x.Todo.SourceSessionId!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var sourceSessions = sourceSessionIds.Count > 0
            ? _services.Repository.GetSessionsByIds(sourceSessionIds)
            : (IReadOnlyDictionary<string, ChatSession>)new Dictionary<string, ChatSession>(StringComparer.Ordinal);
        var aiDailyPlanPrompt = openTodosForPlan.Count > 0
            ? TodoExtractorService.BuildAiDailyPlanPrompt(openTodosForPlan)
            : null;

        foreach (var entry in ordered)
        {
            items.Add(BuildTodoListItem(
                entry.Todo,
                entry.Section,
                nowLocal,
                nowUtc,
                todayEndUtc,
                newBlankForm,
                filteredListForCopy,
                openTodosForPlan.Count,
                aiDailyPlanPrompt,
                completedCount,
                sourceSessions));
        }

        return [.. items];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_subscribed)
        {
            _services.TaskManager.TodosChanged -= OnTodosChanged;
        }
    }

    private ListItem BuildQuickCreateItem(ParsedTodoInput parsed)
    {
        var tags = new List<ITag>(3);
        if (parsed.HasExplicitPriority || parsed.Priority >= TodoPriority.High)
        {
            tags.Add(CreatePriorityTag(parsed.Priority));
        }

        if (!string.IsNullOrWhiteSpace(parsed.Category))
        {
            tags.Add(IconCatalog.CreateSemanticTag(
                $"#{parsed.Category}",
                IconCatalog.PinnedColor,
                IconCatalog.PinnedBackground));
        }

        if (!string.IsNullOrWhiteSpace(parsed.DueDisplayLabel))
        {
            tags.Add(IconCatalog.CreateSemanticTag(
                parsed.DueDisplayLabel,
                parsed.RemindAtUtc.HasValue ? IconCatalog.StreamingColor : IconCatalog.PausedColor,
                parsed.RemindAtUtc.HasValue ? IconCatalog.StreamingBackground : IconCatalog.PausedBackground,
                parsed.RemindAtUtc.HasValue ? IconCatalog.ReminderBell : IconCatalog.Calendar));
        }

        var quickAddCmd = new AnonymousCommand(() =>
        {
            var todo = parsed.ToTodoItem();
            _services.Repository.SaveTodo(todo);
            SetSearchNoUpdate(string.Empty);
            _services.TaskManager.NotifyTodosChanged();
            NotifyChanged();
        })
        {
            Name = UiStrings.LauncherQuickAddTodoName,
            Icon = IconCatalog.NewSession,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.FallbackCreatedTodoToast(IconCatalog.FormatShortTitle(parsed.Title, 18)),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var draftFormPage = new EditTodoFormPage(_services, existingTodo: null, initialDraft: parsed, onSaved: () =>
        {
            SetSearchNoUpdate(string.Empty);
            NotifyChanged();
        });

        var previewSb = new StringBuilder();
        previewSb.Append(UiStrings.TodoPreviewTitleLabel).Append(parsed.Title).Append("\n\n");
        previewSb.Append(UiStrings.TodoPreviewPriorityLabel).Append(TodoMetadata.GetPriorityDisplayName(parsed.Priority));
        if (!string.IsNullOrWhiteSpace(parsed.Category))
        {
            previewSb.Append(UiStrings.TodoPreviewCategoryPrefix).Append(parsed.Category).Append('`');
        }

        if (parsed.DueAtUtc.HasValue)
        {
            previewSb.Append(UiStrings.TodoPreviewDueLabel).Append(TodoQuickInputParser.FormatEditableDateTime(parsed.DueAtUtc));
            if (parsed.RemindAtUtc.HasValue)
            {
                previewSb.Append(UiStrings.TodoPreviewRemindHint);
            }
        }

        previewSb.Append(UiStrings.TodoPreviewFooterHint);

        return new ListItem(quickAddCmd)
        {
            Section = UiStrings.TodoSectionQuickCreate,
            Title = UiStrings.TodoQuickCreateTitle(IconCatalog.FormatShortTitle(parsed.Title, 32)),
            Subtitle = UiStrings.TodoQuickCreateSub,
            Icon = IconCatalog.NewSession,
            Tags = [.. tags],
            Details = new Details
            {
                Title = UiStrings.TodoQuickPreviewDetailsTitle,
                Body = previewSb.ToString(),
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(draftFormPage)
                {
                    Title = UiStrings.LauncherEditTodoFormAction,
                    Icon = IconCatalog.Edit,
                    RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                },
            ],
        };
    }

    private ListItem BuildEmptyGuidanceItem(EditTodoFormPage newFormPage)
    {
        var filterLabel = _filters.CurrentFilterId switch
        {
            "today_overdue" => UiStrings.TodoFilterTodayOverdue,
            "high" => UiStrings.TodoFilterHigh,
            "in_progress" => UiStrings.TodoFilterInProgress,
            "completed" => UiStrings.TodoFilterCompleted,
            "all" => UiStrings.TodoFilterAllShort,
            _ => UiStrings.TodoFilterOpen,
        };

        return new ListItem(newFormPage)
        {
            Section = UiStrings.MemoriesSectionStart,
            Title = UiStrings.TodoEmptyViewTitle(filterLabel),
            Subtitle = UiStrings.TodoEmptyViewSub,
            Icon = IconCatalog.NewSession,
            Details = new Details
            {
                Title = UiStrings.TodoEmptyDetailsTitle,
                Body = UiStrings.TodoEmptyDetailsBody,
                Size = ContentSize.Small,
            },
        };
    }

    private ListItem BuildTodoListItem(
        TodoItem todo,
        string sectionName,
        DateTimeOffset nowLocal,
        long nowUtc,
        long todayEndUtc,
        EditTodoFormPage newBlankForm,
        List<TodoItem> filteredTodos,
        int openTodosPlanCount,
        string? aiDailyPlanPrompt,
        int completedCount,
        IReadOnlyDictionary<string, ChatSession> sourceSessions)
    {
        var captured = todo;
        var isCompleted = captured.Status == TodoStatus.Completed;
        var isOverdue = captured.IsOpen && captured.DueAtUtc.HasValue && captured.DueAtUtc.Value < nowUtc;
        var isDueToday = captured.IsOpen && captured.DueAtUtc.HasValue && captured.DueAtUtc.Value >= nowUtc && captured.DueAtUtc.Value <= todayEndUtc;

        var tags = new List<ITag>(3);
        if (captured.Status == TodoStatus.InProgress)
        {
            tags.Add(IconCatalog.CreateSemanticTag(UiStrings.TodoFilterInProgress, IconCatalog.StreamingColor, IconCatalog.StreamingBackground, IconCatalog.ContinuePlay));
        }
        else if (!isCompleted && captured.Priority >= TodoPriority.High)
        {
            tags.Add(CreatePriorityTag(captured.Priority));
        }

        if (!string.IsNullOrWhiteSpace(captured.Category) && tags.Count < 3)
        {
            tags.Add(IconCatalog.CreateSemanticTag($"#{captured.Category}", IconCatalog.PinnedColor, IconCatalog.PinnedBackground));
        }

        var dueBadge = TodoQuickInputParser.FormatDueBadge(captured.DueAtUtc, nowLocal);
        if (!string.IsNullOrWhiteSpace(dueBadge) && !isCompleted && tags.Count < 3)
        {
            var dueFg = isOverdue
                ? IconCatalog.ErrorColor
                : isDueToday
                    ? IconCatalog.PausedColor
                    : IconCatalog.MutedColor;
            var dueBg = isOverdue
                ? IconCatalog.ErrorBackground
                : isDueToday
                    ? IconCatalog.PausedBackground
                    : IconCatalog.MutedBackground;
            tags.Add(IconCatalog.CreateSemanticTag(dueBadge, dueFg, dueBg, captured.RemindAtUtc.HasValue && !captured.IsReminded ? IconCatalog.ReminderBell : IconCatalog.Calendar));
        }

        var subParts = new List<string>(4)
        {
            TodoMetadata.GetPriorityDisplayName(captured.Priority),
        };
        if (!string.IsNullOrWhiteSpace(dueBadge))
        {
            subParts.Add(dueBadge);
        }

        if (!string.IsNullOrWhiteSpace(captured.Category))
        {
            subParts.Add($"#{captured.Category}");
        }

        if (!string.IsNullOrWhiteSpace(captured.Notes))
        {
            var notePreview = captured.Notes.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
            subParts.Add(IconCatalog.FormatShortTitle(notePreview, 24));
        }

        // Primary Enter: toggle completed <-> pending
        var toggleCompleteCmd = new AnonymousCommand(() =>
        {
            var next = isCompleted ? TodoStatus.Pending : TodoStatus.Completed;
            _services.Repository.SetTodoStatus(captured.Id, next);
            _services.TaskManager.NotifyTodosChanged();
            NotifyChanged();
        })
        {
            Name = isCompleted ? UiStrings.TodoToggleRestoreName : UiStrings.TodoToggleDoneName,
            Icon = isCompleted ? IconCatalog.TodoUnchecked : IconCatalog.TodoChecked,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = isCompleted
                    ? UiStrings.TodoRestoredToast(IconCatalog.FormatShortTitle(captured.Title, 18))
                    : UiStrings.TodoCompletedToast(IconCatalog.FormatShortTitle(captured.Title, 18)),
                Result = CommandResult.KeepOpen(),
            }),
        };

        // Ctrl+Enter: Let AI break down / assist with this Todo (automatically benefits from Long-Term Memory)
        var aiBreakdownPage = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: TodoExtractorService.BuildAiBreakdownPrompt(captured)));

        var editPage = new EditTodoFormPage(_services, captured, initialDraft: null, onSaved: NotifyChanged);

        var nextPriority = TodoMetadata.NextPriority(captured.Priority);
        var nextPriorityLabel = TodoMetadata.GetPriorityDisplayName(nextPriority);
        var cyclePriorityCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SetTodoPriority(captured.Id, nextPriority);
            _services.TaskManager.NotifyTodosChanged();
            NotifyChanged();
        })
        {
            Name = UiStrings.TodoCyclePriorityName(nextPriorityLabel),
            Icon = IconCatalog.PriorityFlag,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.TodoPriorityChangedToast(nextPriorityLabel),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var nextWorkStatus = captured.Status == TodoStatus.InProgress ? TodoStatus.Pending : TodoStatus.InProgress;
        var toggleInProgressCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SetTodoStatus(captured.Id, nextWorkStatus);
            _services.TaskManager.NotifyTodosChanged();
            NotifyChanged();
        })
        {
            Name = captured.Status == TodoStatus.InProgress ? UiStrings.TodoUnmarkInProgressName : UiStrings.TodoMarkInProgressName,
            Icon = IconCatalog.ContinuePlay,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = captured.Status == TodoStatus.InProgress ? UiStrings.TodoBackToPendingToast : UiStrings.TodoMarkedInProgressToast,
                Result = CommandResult.KeepOpen(),
            }),
        };

        var copySingleCmd = new AnonymousCommand(() =>
        {
            var md = TodoExtractorService.FormatChecklistMarkdown([captured]);
            ClipboardHelper.SetText(md);
        })
        {
            Name = UiStrings.TodoCopySingleName,
            Icon = IconCatalog.Copy,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.TodoCopiedSingleToast,
                Result = CommandResult.KeepOpen(),
            }),
        };

        var copyAllFilteredCmd = new AnonymousCommand(() =>
        {
            var md = TodoExtractorService.FormatChecklistMarkdown(filteredTodos, UiStrings.TodoPageName);
            ClipboardHelper.SetText(md);
        })
        {
            Name = UiStrings.TodoCopyFilteredName(filteredTodos.Count),
            Icon = IconCatalog.Copy,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.TodoCopiedFilteredToast(filteredTodos.Count),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var deleteCmd = new AnonymousCommand(null)
        {
            Name = UiStrings.TodoDeleteName,
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.TodoDeleteConfirmTitle(IconCatalog.FormatShortTitle(captured.Title, 20)),
                Description = UiStrings.CommonIrreversible,
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.Repository.DeleteTodo(captured.Id);
                    _services.TaskManager.NotifyTodosChanged();
                    NotifyChanged();
                })
                {
                    Name = UiStrings.CommonConfirmDelete,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.TodoDeletedToast(IconCatalog.FormatShortTitle(captured.Title, 18)),
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        var more = new List<IContextItem>
        {
            new CommandContextItem(aiBreakdownPage)
            {
                Title = UiStrings.TodoAiBreakdownTitle,
                Subtitle = UiStrings.TodoAiBreakdownSub,
                Icon = IconCatalog.AiSparkle,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(editPage)
            {
                Title = UiStrings.TodoEditAction,
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
            new CommandContextItem(newBlankForm)
            {
                Title = UiStrings.TodoNewFormAction,
                Icon = IconCatalog.NewSession,
                RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
            },
            new CommandContextItem(cyclePriorityCmd)
            {
                Title = UiStrings.TodoCyclePriorityTitle(nextPriorityLabel),
                Icon = IconCatalog.PriorityFlag,
                RequestedShortcut = KeyboardShortcuts.TogglePin,
            },
            new CommandContextItem(toggleInProgressCmd)
            {
                Title = captured.Status == TodoStatus.InProgress ? UiStrings.TodoBackToPendingTitle : UiStrings.TodoMarkInProgressName,
                Icon = IconCatalog.ContinuePlay,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(copySingleCmd)
            {
                Title = UiStrings.TodoCopySingleTitle,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new CommandContextItem(copyAllFilteredCmd)
            {
                Title = UiStrings.TodoCopyFilteredTitle(filteredTodos.Count),
                Icon = IconCatalog.Copy,
            },
        };

        ChatSession? sourceSession = null;
        if (!string.IsNullOrWhiteSpace(captured.SourceSessionId) &&
            sourceSessions.TryGetValue(captured.SourceSessionId, out sourceSession))
        {
            more.Add(new CommandContextItem(_services.PageRegistry.GetLazyOrExisting(sourceSession.Id, sourceSession.Title, IconCatalog.Sessions))
            {
                Title = UiStrings.CommonOpenSourceSession(IconCatalog.FormatShortTitle(sourceSession.Title, 16)),
                Icon = IconCatalog.Sessions,
            });
        }

        if (openTodosPlanCount > 0 && !string.IsNullOrWhiteSpace(aiDailyPlanPrompt))
        {
            var aiPlanPage = ChatSessionPage.CreateForDeferredPrompt(
                _services,
                new DeferredPromptRequest(
                    Prompt: aiDailyPlanPrompt));
            more.Add(new Separator());
            more.Add(new CommandContextItem(aiPlanPage)
            {
                Title = UiStrings.TodoAiDailyPlanTitle(openTodosPlanCount),
                Subtitle = UiStrings.TodoAiDailyPlanSub,
                Icon = IconCatalog.AiSparkle,
            });
        }

        if (completedCount > 0)
        {
            var clearCompletedCmd = new AnonymousCommand(null)
            {
                Name = UiStrings.TodoClearCompletedName,
                Icon = IconCatalog.ClearMessages,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = UiStrings.TodoClearCompletedConfirmTitle(completedCount),
                    Description = UiStrings.TodoClearCompletedConfirmDesc,
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() =>
                    {
                        var removed = _services.Repository.DeleteCompletedTodos();
                        _services.TaskManager.NotifyTodosChanged();
                        NotifyChanged();
                        _ = removed;
                    })
                    {
                        Name = UiStrings.TodoClearCompletedConfirmPrimary(completedCount),
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = UiStrings.TodoClearedCompletedToast(completedCount),
                            Result = CommandResult.KeepOpen(),
                        }),
                    },
                }),
            };
            more.Add(new CommandContextItem(clearCompletedCmd)
            {
                Title = UiStrings.TodoClearCompletedTitle(completedCount),
                Icon = IconCatalog.ClearMessages,
            });
        }

        more.Add(new Separator());
        more.Add(new CommandContextItem(deleteCmd)
        {
            Title = UiStrings.TodoDeleteTitle,
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
        });

        var detailsBody = string.IsNullOrWhiteSpace(captured.Notes)
            ? UiStrings.TodoNoNotesHint
            : captured.Notes;

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = UiStrings.TodoStatusPriorityKey,
                Data = new DetailsLink { Text = $"{TodoMetadata.GetStatusDisplayName(captured.Status)} · {TodoMetadata.GetPriorityDisplayName(captured.Priority)}" },
            },
        };
        if (!string.IsNullOrWhiteSpace(captured.Category))
        {
            metadata.Add(new DetailsElement { Key = UiStrings.EditMemoryCategoryLabel, Data = new DetailsLink { Text = $"#{captured.Category}" } });
        }

        if (captured.DueAtUtc.HasValue)
        {
            metadata.Add(new DetailsElement
            {
                Key = UiStrings.TodoDueTimeKey,
                Data = new DetailsLink { Text = $"{TodoQuickInputParser.FormatEditableDateTime(captured.DueAtUtc)} ({dueBadge})" },
            });
        }

        if (captured.RemindAtUtc.HasValue)
        {
            var remindText = $"{TodoQuickInputParser.FormatEditableDateTime(captured.RemindAtUtc)}{(captured.IsReminded ? UiStrings.TodoRemindedSuffix : UiStrings.TodoRemindPendingSuffix)}";
            metadata.Add(new DetailsElement { Key = UiStrings.TodoReminderKey, Data = new DetailsLink { Text = remindText } });
        }

        if (sourceSession is not null)
        {
            metadata.Add(new DetailsElement { Key = UiStrings.CommonSourceSessionKey, Data = new DetailsLink { Text = sourceSession.Title } });
        }

        metadata.Add(new DetailsElement
        {
            Key = isCompleted && captured.CompletedAtUtc.HasValue ? UiStrings.TodoCompletedAtKey : UiStrings.TodoCreatedAtKey,
            Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(isCompleted && captured.CompletedAtUtc.HasValue ? captured.CompletedAtUtc.Value : captured.CreatedAtUtc) },
        });

        return new ListItem(toggleCompleteCmd)
        {
            Section = sectionName,
            Title = IconCatalog.FormatShortTitle(captured.Title, 32),
            Subtitle = string.Join(" · ", subParts),
            Icon = isCompleted
                ? IconCatalog.TodoChecked
                : captured.Status == TodoStatus.InProgress
                    ? IconCatalog.ContinuePlay
                    : IconCatalog.TodoUnchecked,
            Tags = [.. tags],
            Details = new Details
            {
                Title = captured.Title,
                Body = detailsBody,
                Size = ContentSize.Medium,
                Metadata = [.. metadata],
            },
            MoreCommands = [.. more],
        };
    }

    private static (int Rank, string SectionName) ResolveSection(TodoItem todo, long nowUtc, long todayEndUtc)
    {
        if (todo.Status == TodoStatus.Completed)
        {
            return (4, UiStrings.TodoFilterCompleted);
        }

        if (todo.DueAtUtc.HasValue && todo.DueAtUtc.Value < nowUtc)
        {
            return (0, UiStrings.TodoSectionOverdue);
        }

        if (todo.DueAtUtc.HasValue && todo.DueAtUtc.Value <= todayEndUtc)
        {
            return (1, UiStrings.TodoSectionDueToday);
        }

        if (todo.Status == TodoStatus.InProgress)
        {
            return (2, UiStrings.TodoFilterInProgress);
        }

        return (3, UiStrings.TodoSectionPending);
    }

    private static Tag CreatePriorityTag(TodoPriority priority) => priority switch
    {
        TodoPriority.Urgent => IconCatalog.CreateSemanticTag(UiStrings.TodoPriorityShortUrgent, IconCatalog.ErrorColor, IconCatalog.ErrorBackground, IconCatalog.PriorityFlag),
        TodoPriority.High => IconCatalog.CreateSemanticTag(UiStrings.TodoPriorityShortHigh, IconCatalog.PausedColor, IconCatalog.PausedBackground, IconCatalog.PriorityFlag),
        TodoPriority.Low => IconCatalog.CreateSemanticTag(UiStrings.TodoPriorityShortLow, IconCatalog.MutedColor, IconCatalog.MutedBackground),
        _ => new Tag(UiStrings.TodoPriorityShortMedium),
    };

    private void NotifyChanged()
    {
        RaiseItemsChanged();
        _onTodosMutated?.Invoke();
    }

    private void OnTodosChanged()
    {
        if (!_disposed)
        {
            RaiseItemsChanged();
        }
    }

    private sealed partial class TodoListFilters : Filters
    {
        public TodoListFilters(string? initialFilterId = null)
        {
            CurrentFilterId = string.IsNullOrWhiteSpace(initialFilterId) ? "open" : initialFilterId;
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "open", Name = UiStrings.TodoFilterOpen, Icon = IconCatalog.TodoUnchecked },
            new Filter { Id = "today_overdue", Name = UiStrings.TodoFilterTodayOverdue, Icon = IconCatalog.Calendar },
            new Filter { Id = "high", Name = UiStrings.TodoFilterHigh, Icon = IconCatalog.PriorityFlag },
            new Filter { Id = "in_progress", Name = UiStrings.TodoFilterInProgress, Icon = IconCatalog.ContinuePlay },
            new Filter { Id = "completed", Name = UiStrings.TodoFilterCompleted, Icon = IconCatalog.TodoChecked },
            new Filter { Id = "all", Name = UiStrings.TodoFilterAll, Icon = IconCatalog.TodoList },
        ];
    }
}
