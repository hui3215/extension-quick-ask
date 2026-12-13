using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class TodoListPage : DynamicListPage, IDisposable
{
    public const string CommandId = "quickask.cmd.todos";

    private readonly AppServices _services;
    private readonly TodoListFilters _filters;
    private readonly Action? _onTodosMutated;
    private readonly bool _subscribed;
    private bool _disposed;

    public TodoListPage(AppServices services, Action? onTodosMutated = null, bool subscribeLiveEvents = false)
    {
        _services = services;
        _onTodosMutated = onTodosMutated;
        _subscribed = subscribeLiveEvents;
        Id = CommandId;
        Name = "AI 待办清单";
        Title = "AI 待办清单 · Todo";
        Icon = IconCatalog.TodoList;
        AccentColor = IconCatalog.TodoAccent;
        PlaceholderText = "输入快速新建（支持 !高 #工作 @明天 14:00）· Enter 勾选完成 · Ctrl+Enter AI 拆解";
        ShowDetails = true;

        _filters = new TodoListFilters();
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;

        if (_subscribed)
        {
            _services.TaskManager.TodosChanged += OnTodosChanged;
        }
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

        foreach (var entry in ordered)
        {
            items.Add(BuildTodoListItem(
                entry.Todo,
                entry.Section,
                nowLocal,
                nowUtc,
                newBlankForm,
                filteredListForCopy,
                openTodosForPlan,
                completedCount));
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
            Name = "快速新建待办",
            Icon = IconCatalog.NewSession,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已新建待办「{IconCatalog.FormatShortTitle(parsed.Title, 18)}」",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var draftFormPage = new EditTodoFormPage(_services, existingTodo: null, initialDraft: parsed, onSaved: () =>
        {
            SetSearchNoUpdate(string.Empty);
            NotifyChanged();
        });

        var previewSb = new StringBuilder();
        previewSb.Append("**标题**：").Append(parsed.Title).Append("\n\n");
        previewSb.Append("**优先级**：").Append(TodoMetadata.GetPriorityDisplayName(parsed.Priority));
        if (!string.IsNullOrWhiteSpace(parsed.Category))
        {
            previewSb.Append(" · **分类**：`#").Append(parsed.Category).Append('`');
        }

        if (parsed.DueAtUtc.HasValue)
        {
            previewSb.Append("\n\n**截止**：").Append(TodoQuickInputParser.FormatEditableDateTime(parsed.DueAtUtc));
            if (parsed.RemindAtUtc.HasValue)
            {
                previewSb.Append("（同时开启本地到期提醒）");
            }
        }

        previewSb.Append("\n\n> 按 `Enter` 立即落库并清空继续录入下一条；按 `Ctrl+L` 带入草稿至完整表单补充备注。");

        return new ListItem(quickAddCmd)
        {
            Section = "快速新建",
            Title = $"快速新建待办：{IconCatalog.FormatShortTitle(parsed.Title, 32)}",
            Subtitle = "Enter 立即创建并继续录入 · 支持 !高 !紧急 #标签 @今天 @明天 14:00 · Ctrl+L 完整表单",
            Icon = IconCatalog.NewSession,
            Tags = [.. tags],
            Details = new Details
            {
                Title = "自然速记实时预览",
                Body = previewSb.ToString(),
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(draftFormPage)
                {
                    Title = "转入完整表单补充备注与提醒",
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
            "today_overdue" => "今日与逾期",
            "high" => "高优先级",
            "in_progress" => "进行中",
            "completed" => "已完成",
            "all" => "全部",
            _ => "未完成",
        };

        return new ListItem(newFormPage)
        {
            Section = "开始使用",
            Title = $"「{filterLabel}」视图暂无待办事项",
            Subtitle = "直接在上方搜索框输入并回车速记（如：写周报 !高 #工作 @明天 14:00），或按 Enter 打开新建表单",
            Icon = IconCatalog.NewSession,
            Details = new Details
            {
                Title = "AI 赋能待办清单（纯键盘流）",
                Body = "- **零表单速记**：直接打字支持 `!高` / `!紧急` / `!p1`、`#工作`、`@明天 14:00`\n- **AI 拆解**：选中待办按 `Ctrl+Enter` 让 AI 生成分步执行方案\n- **对话提取**：任意 AI 会话中按 `Ctrl+Shift+L` 一键提取行动项",
                Size = ContentSize.Small,
            },
        };
    }

    private ListItem BuildTodoListItem(
        TodoItem todo,
        string sectionName,
        DateTimeOffset nowLocal,
        long nowUtc,
        EditTodoFormPage newBlankForm,
        List<TodoItem> filteredTodos,
        List<TodoItem> openTodosForPlan,
        int completedCount)
    {
        var captured = todo;
        var isCompleted = captured.Status == TodoStatus.Completed;
        var isOverdue = captured.IsOpen && captured.DueAtUtc.HasValue && captured.DueAtUtc.Value < nowUtc;

        var tags = new List<ITag>(3);
        if (captured.Status == TodoStatus.InProgress)
        {
            tags.Add(IconCatalog.CreateSemanticTag("进行中", IconCatalog.StreamingColor, IconCatalog.StreamingBackground, IconCatalog.ContinuePlay));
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
                : dueBadge.StartsWith('今')
                    ? IconCatalog.PausedColor
                    : IconCatalog.MutedColor;
            var dueBg = isOverdue
                ? IconCatalog.ErrorBackground
                : dueBadge.StartsWith('今')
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
            Name = isCompleted ? "恢复为未完成" : "勾选完成",
            Icon = isCompleted ? IconCatalog.TodoUnchecked : IconCatalog.TodoChecked,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = isCompleted
                    ? $"已恢复待办「{IconCatalog.FormatShortTitle(captured.Title, 18)}」"
                    : $"已完成「{IconCatalog.FormatShortTitle(captured.Title, 18)}」",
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
        var cyclePriorityCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SetTodoPriority(captured.Id, nextPriority);
            _services.TaskManager.NotifyTodosChanged();
            NotifyChanged();
        })
        {
            Name = $"切换优先级为{TodoMetadata.GetPriorityDisplayName(nextPriority)}",
            Icon = IconCatalog.PriorityFlag,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"优先级已切换为：{TodoMetadata.GetPriorityDisplayName(nextPriority)}",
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
            Name = captured.Status == TodoStatus.InProgress ? "取消进行中标记" : "标记为进行中",
            Icon = IconCatalog.ContinuePlay,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = captured.Status == TodoStatus.InProgress ? "已恢复为待办状态" : "已标记为进行中",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var copySingleCmd = new AnonymousCommand(() =>
        {
            var md = TodoExtractorService.FormatChecklistMarkdown([captured]);
            ClipboardHelper.SetText(md);
        })
        {
            Name = "复制此待办为 Markdown",
            Icon = IconCatalog.Copy,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = "已复制待办条目为 Markdown Checklist",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var copyAllFilteredCmd = new AnonymousCommand(() =>
        {
            var md = TodoExtractorService.FormatChecklistMarkdown(filteredTodos, "AI 待办清单");
            ClipboardHelper.SetText(md);
        })
        {
            Name = $"复制当前筛选清单（{filteredTodos.Count} 条）",
            Icon = IconCatalog.Copy,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已复制 {filteredTodos.Count} 条待办为 Markdown Checklist",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var deleteCmd = new AnonymousCommand(null)
        {
            Name = "删除待办",
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = $"确认删除待办「{IconCatalog.FormatShortTitle(captured.Title, 20)}」？",
                Description = "此操作不可撤销。",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.Repository.DeleteTodo(captured.Id);
                    _services.TaskManager.NotifyTodosChanged();
                    NotifyChanged();
                })
                {
                    Name = "确认删除",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已删除待办「{IconCatalog.FormatShortTitle(captured.Title, 18)}」",
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        var more = new List<IContextItem>
        {
            new CommandContextItem(aiBreakdownPage)
            {
                Title = "让 AI 拆解 / 协助完成此待办",
                Subtitle = "携带标题、备注与长期记忆开启新 AI 对话生成执行步骤",
                Icon = IconCatalog.AiSparkle,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(editPage)
            {
                Title = "编辑待办详情、备注与提醒",
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
            new CommandContextItem(newBlankForm)
            {
                Title = "新建待办事项（表单）",
                Icon = IconCatalog.NewSession,
                RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
            },
            new CommandContextItem(cyclePriorityCmd)
            {
                Title = $"轮换优先级（→ {TodoMetadata.GetPriorityDisplayName(nextPriority)}）",
                Icon = IconCatalog.PriorityFlag,
                RequestedShortcut = KeyboardShortcuts.TogglePin,
            },
            new CommandContextItem(toggleInProgressCmd)
            {
                Title = captured.Status == TodoStatus.InProgress ? "切回待办状态" : "标记为进行中",
                Icon = IconCatalog.ContinuePlay,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(copySingleCmd)
            {
                Title = "复制此待办（Markdown）",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            },
            new CommandContextItem(copyAllFilteredCmd)
            {
                Title = $"复制当前筛选清单（共 {filteredTodos.Count} 条）",
                Icon = IconCatalog.Copy,
            },
        };

        ChatSession? sourceSession = null;
        if (!string.IsNullOrWhiteSpace(captured.SourceSessionId))
        {
            sourceSession = _services.Repository.GetSession(captured.SourceSessionId);
            if (sourceSession is not null)
            {
                more.Add(new CommandContextItem(_services.PageRegistry.GetOrCreate(sourceSession.Id))
                {
                    Title = $"打开来源会话：{IconCatalog.FormatShortTitle(sourceSession.Title, 16)}",
                    Icon = IconCatalog.Sessions,
                });
            }
        }

        if (openTodosForPlan.Count > 0)
        {
            var aiPlanPage = ChatSessionPage.CreateForDeferredPrompt(
                _services,
                new DeferredPromptRequest(
                    Prompt: TodoExtractorService.BuildAiDailyPlanPrompt(openTodosForPlan)));
            more.Add(new Separator());
            more.Add(new CommandContextItem(aiPlanPage)
            {
                Title = $"让 AI 规划今日待办优先级（{openTodosForPlan.Count} 项未完成）",
                Subtitle = "按紧急度、截止时间与依赖生成今日 Top 3 聚焦计划",
                Icon = IconCatalog.AiSparkle,
            });
        }

        if (completedCount > 0)
        {
            var clearCompletedCmd = new AnonymousCommand(null)
            {
                Name = "一键清理已完成项",
                Icon = IconCatalog.ClearMessages,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = $"确认清理全部 {completedCount} 条已完成待办？",
                    Description = "仅删除状态为已完成的待办记录，未完成与进行中任务不受影响。",
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() =>
                    {
                        var removed = _services.Repository.DeleteCompletedTodos();
                        _services.TaskManager.NotifyTodosChanged();
                        NotifyChanged();
                        _ = removed;
                    })
                    {
                        Name = $"确认清理 ({completedCount})",
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = $"已清理 {completedCount} 条已完成待办",
                            Result = CommandResult.KeepOpen(),
                        }),
                    },
                }),
            };
            more.Add(new CommandContextItem(clearCompletedCmd)
            {
                Title = $"一键清理已完成项（{completedCount} 条）",
                Icon = IconCatalog.ClearMessages,
            });
        }

        more.Add(new Separator());
        more.Add(new CommandContextItem(deleteCmd)
        {
            Title = "彻底删除此待办",
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
        });

        var detailsBody = string.IsNullOrWhiteSpace(captured.Notes)
            ? "*暂无补充备注。按 `Ctrl+Enter` 让 AI 拆解此待办并生成可执行步骤，或按 `Ctrl+E` 编辑备注。*"
            : captured.Notes;

        var metadata = new List<IDetailsElement>
        {
            new DetailsElement
            {
                Key = "状态与优先级",
                Data = new DetailsLink { Text = $"{TodoMetadata.GetStatusDisplayName(captured.Status)} · {TodoMetadata.GetPriorityDisplayName(captured.Priority)}" },
            },
        };
        if (!string.IsNullOrWhiteSpace(captured.Category))
        {
            metadata.Add(new DetailsElement { Key = "分类", Data = new DetailsLink { Text = $"#{captured.Category}" } });
        }

        if (captured.DueAtUtc.HasValue)
        {
            metadata.Add(new DetailsElement
            {
                Key = "截止时间",
                Data = new DetailsLink { Text = $"{TodoQuickInputParser.FormatEditableDateTime(captured.DueAtUtc)}（{dueBadge}）" },
            });
        }

        if (captured.RemindAtUtc.HasValue)
        {
            var remindText = $"{TodoQuickInputParser.FormatEditableDateTime(captured.RemindAtUtc)}{(captured.IsReminded ? " · 已提醒" : " · 待提醒")}";
            metadata.Add(new DetailsElement { Key = "桌面提醒", Data = new DetailsLink { Text = remindText } });
        }

        if (sourceSession is not null)
        {
            metadata.Add(new DetailsElement { Key = "来源会话", Data = new DetailsLink { Text = sourceSession.Title } });
        }

        metadata.Add(new DetailsElement
        {
            Key = isCompleted && captured.CompletedAtUtc.HasValue ? "完成时间" : "创建时间",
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
            return (4, "已完成");
        }

        if (todo.DueAtUtc.HasValue && todo.DueAtUtc.Value < nowUtc)
        {
            return (0, "已逾期");
        }

        if (todo.DueAtUtc.HasValue && todo.DueAtUtc.Value <= todayEndUtc)
        {
            return (1, "今日到期");
        }

        if (todo.Status == TodoStatus.InProgress)
        {
            return (2, "进行中");
        }

        return (3, "待办");
    }

    private static Tag CreatePriorityTag(TodoPriority priority) => priority switch
    {
        TodoPriority.Urgent => IconCatalog.CreateSemanticTag("紧急", IconCatalog.ErrorColor, IconCatalog.ErrorBackground, IconCatalog.PriorityFlag),
        TodoPriority.High => IconCatalog.CreateSemanticTag("高优", IconCatalog.PausedColor, IconCatalog.PausedBackground, IconCatalog.PriorityFlag),
        TodoPriority.Low => IconCatalog.CreateSemanticTag("低优", IconCatalog.MutedColor, IconCatalog.MutedBackground),
        _ => new Tag("中优"),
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
        public TodoListFilters()
        {
            CurrentFilterId = "open";
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "open", Name = "未完成", Icon = IconCatalog.TodoUnchecked },
            new Filter { Id = "today_overdue", Name = "今日与逾期", Icon = IconCatalog.Calendar },
            new Filter { Id = "high", Name = "高优先级", Icon = IconCatalog.PriorityFlag },
            new Filter { Id = "in_progress", Name = "进行中", Icon = IconCatalog.ContinuePlay },
            new Filter { Id = "completed", Name = "已完成", Icon = IconCatalog.TodoChecked },
            new Filter { Id = "all", Name = "全部待办", Icon = IconCatalog.TodoList },
        ];
    }
}
