using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Storage;

namespace ExtensionQuickAsk.Core.Services;

public sealed record TodoToolExecutionResult(
    string CallId,
    string ToolName,
    string ResultJson,
    string DisplayNote,
    bool MutatedTodos,
    bool Success = true,
    string? Summary = null,
    string? DetailText = null,
    string? StatusLabel = null,
    int ResultCount = 0,
    bool IsAmbiguous = false,
    string? ErrorMessage = null);

public static class TodoAiToolExecutor
{
    public const string CreateTodoToolName = "create_todo";
    public const string CompleteTodoToolName = "complete_todo";
    public const string SearchTodosToolName = "search_todos";
    public const string UpdateTodoToolName = "update_todo";

    public static IReadOnlyList<AiToolDefinition> ToolDefinitions =>
    [
        new(
            Name: CreateTodoToolName,
            Description: CoreStrings.TodoCreateToolDescription,
            ParametersJsonSchema: CoreStrings.TodoCreateToolSchema),
        new(
            Name: CompleteTodoToolName,
            Description: CoreStrings.TodoCompleteToolDescription,
            ParametersJsonSchema: CoreStrings.TodoCompleteToolSchema),
        new(
            Name: SearchTodosToolName,
            Description: CoreStrings.TodoSearchToolDescription,
            ParametersJsonSchema: CoreStrings.TodoSearchToolSchema),
        new(
            Name: UpdateTodoToolName,
            Description: CoreStrings.TodoUpdateToolDescription,
            ParametersJsonSchema: CoreStrings.TodoUpdateToolSchema),
    ];

    public static string BuildToolSystemHint(
        DateTimeOffset? nowLocal = null,
        IReadOnlyCollection<string>? enabledToolNames = null)
    {
        var now = nowLocal ?? DateTimeOffset.Now;
        var names = enabledToolNames is { Count: > 0 }
            ? string.Join(" / ", enabledToolNames)
            : $"{CreateTodoToolName} / {SearchTodosToolName} / {CompleteTodoToolName} / {UpdateTodoToolName}";
        return CoreStrings.TodoToolSystemHint(now, names);
    }

    public static TodoToolExecutionResult Execute(
        AiToolCall call,
        ITodoRepository repository,
        string? sourceSessionId = null,
        DateTimeOffset? nowLocal = null,
        AiToolConfig? toolConfig = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(repository);

        JsonObject argsObj;
        try
        {
            argsObj = string.IsNullOrWhiteSpace(call.ArgumentsJson)
                ? []
                : (JsonNode.Parse(call.ArgumentsJson)?.AsObject() ?? []);
        }
        catch (JsonException)
        {
            argsObj = [];
        }

        var referenceNow = nowLocal ?? DateTimeOffset.Now;
        var name = call.Name?.Trim().ToLowerInvariant() ?? string.Empty;

        return name switch
        {
            CreateTodoToolName => ExecuteCreateTodo(call.CallId, argsObj, repository, sourceSessionId, referenceNow, CreateTodoToolOptions.Parse(toolConfig?.ConfigJson)),
            CompleteTodoToolName => ExecuteCompleteTodo(call.CallId, argsObj, repository, referenceNow, TodoMatchToolOptions.Parse(toolConfig?.ConfigJson)),
            SearchTodosToolName => ExecuteSearchTodos(call.CallId, argsObj, repository, referenceNow, SearchTodosToolOptions.Parse(toolConfig?.ConfigJson)),
            UpdateTodoToolName => ExecuteUpdateTodo(call.CallId, argsObj, repository, referenceNow, TodoMatchToolOptions.Parse(toolConfig?.ConfigJson)),
            _ => new TodoToolExecutionResult(
                call.CallId,
                call.Name ?? string.Empty,
                BuildErrorJson(CoreStrings.TodoToolUnknownJson(call.Name)),
                CoreStrings.TodoToolUnknownNote(call.Name),
                MutatedTodos: false,
                Success: false,
                Summary: CoreStrings.TodoToolUnknownJson(call.Name),
                StatusLabel: CoreStrings.TracePillFailed,
                ErrorMessage: CoreStrings.TodoToolUnknownJson(call.Name)),
        };
    }

    public static ExecutionTraceNode CreateRunningTraceNode(AiToolCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var name = call.Name?.Trim().ToLowerInvariant() ?? string.Empty;
        return new ExecutionTraceNode
        {
            Kind = ExecutionTraceNodeKind.TodoTool,
            Status = ExecutionTraceStatus.Running,
            ToolName = name,
            Summary = CoreStrings.ToolShortName(name),
        };
    }

    private static TodoToolExecutionResult ExecuteCreateTodo(
        string callId,
        JsonObject args,
        ITodoRepository repository,
        string? sourceSessionId,
        DateTimeOffset nowLocal,
        CreateTodoToolOptions options)
    {
        var rawTitle = GetStringArg(args, "title")?.Trim();
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return new TodoToolExecutionResult(
                callId,
                CreateTodoToolName,
                BuildErrorJson(CoreStrings.TodoToolMissingTitleJson),
                CoreStrings.TodoToolMissingTitleNote,
                MutatedTodos: false,
                Success: false,
                Summary: CoreStrings.ToolShortName(CreateTodoToolName),
                StatusLabel: CoreStrings.TracePillFailed,
                ErrorMessage: CoreStrings.TodoToolMissingTitleJson);
        }

        // Also respect inline syntax if the model passed !高 #工作 @明天 inside title
        var inlineParsed = TodoQuickInputParser.Parse(rawTitle, nowLocal);
        var title = inlineParsed.Title;
        var notes = GetStringArg(args, "notes")?.Trim() ?? string.Empty;
        var defaultPriority = TodoMetadata.ParsePriority(options.DefaultPriority, TodoPriority.Medium);
        var priorityStr = GetStringArg(args, "priority");
        var priority = !string.IsNullOrWhiteSpace(priorityStr)
            ? TodoMetadata.ParsePriority(priorityStr, inlineParsed.HasExplicitPriority ? inlineParsed.Priority : defaultPriority)
            : (inlineParsed.HasExplicitPriority ? inlineParsed.Priority : defaultPriority);

        var categoryArg = GetStringArg(args, "category")?.Trim().TrimStart('#');
        var category = !string.IsNullOrWhiteSpace(categoryArg)
            ? categoryArg
            : (!string.IsNullOrWhiteSpace(inlineParsed.Category)
                ? inlineParsed.Category
                : (string.IsNullOrWhiteSpace(options.DefaultCategory) ? null : options.DefaultCategory.Trim().TrimStart('#')));

        var dueAtUtc = inlineParsed.DueAtUtc;
        var remindAtUtc = options.AutoRemindOnExplicitTime ? inlineParsed.RemindAtUtc : null;

        var dueArg = GetStringArg(args, "due")?.Trim();
        if (!string.IsNullOrWhiteSpace(dueArg) &&
            TodoQuickInputParser.TryParseFormDateTime(dueArg, defaultEndOfDay: true, nowLocal, out var parsedDue) &&
            parsedDue.HasValue)
        {
            dueAtUtc = parsedDue;
            var hasExplicitTime = dueArg.Contains(':', StringComparison.Ordinal) || dueArg.Contains('：', StringComparison.Ordinal);
            if (hasExplicitTime && options.AutoRemindOnExplicitTime)
            {
                remindAtUtc = parsedDue;
            }
        }

        var remindArg = GetStringArg(args, "remind_at")?.Trim();
        if (!string.IsNullOrWhiteSpace(remindArg) &&
            TodoQuickInputParser.TryParseFormDateTime(remindArg, defaultEndOfDay: false, nowLocal, out var parsedRemind) &&
            parsedRemind.HasValue)
        {
            remindAtUtc = parsedRemind;
        }

        var todo = repository.SaveTodo(new TodoItem
        {
            Title = title,
            Notes = notes,
            Status = TodoStatus.Pending,
            Priority = priority,
            Category = string.IsNullOrWhiteSpace(category) ? null : category,
            DueAtUtc = dueAtUtc,
            RemindAtUtc = remindAtUtc,
            SourceSessionId = sourceSessionId,
        });

        var result = new JsonObject
        {
            ["ok"] = true,
            ["action"] = "created",
            ["todo"] = SerializeTodoNode(todo, nowLocal),
        };

        var metaParts = new List<string>(3) { TodoMetadata.GetPriorityDisplayName(todo.Priority) };
        if (!string.IsNullOrWhiteSpace(todo.Category))
        {
            metaParts.Add($"#{todo.Category}");
        }

        if (todo.DueAtUtc.HasValue)
        {
            var badge = TodoQuickInputParser.FormatDueBadge(todo.DueAtUtc, nowLocal);
            metaParts.Add(todo.RemindAtUtc.HasValue ? CoreStrings.TodoToolReminderSetBadge(badge) : badge);
        }

        var metaJoined = string.Join(" · ", metaParts);
        var display = CoreStrings.TodoToolCreatedNote(todo.Title, metaJoined);
        return new TodoToolExecutionResult(
            callId,
            CreateTodoToolName,
            result.ToJsonString(),
            display,
            MutatedTodos: true,
            Success: true,
            Summary: $"{CoreStrings.ToolShortName(CreateTodoToolName)} · {todo.Title}",
            DetailText: string.IsNullOrWhiteSpace(todo.Notes) ? metaJoined : $"{metaJoined}\n{todo.Notes}",
            StatusLabel: CoreStrings.TracePillCreated);
    }

    private static TodoToolExecutionResult ExecuteCompleteTodo(
        string callId,
        JsonObject args,
        ITodoRepository repository,
        DateTimeOffset nowLocal,
        TodoMatchToolOptions options)
    {
        var completed = GetBoolArg(args, "completed") ?? true;
        var targetStatus = completed ? TodoStatus.Completed : TodoStatus.Pending;
        var searchFilter = completed ? "open" : "completed";

        var resolution = ResolveSingleTodo(args, repository, defaultFilter: searchFilter, nowLocal, options.AllowFuzzyQueryMatch);
        if (resolution.ErrorResult is not null)
        {
            var isAmbig = resolution.ErrorResult.Contains("\"ambiguous\":true", StringComparison.Ordinal);
            return new TodoToolExecutionResult(
                callId,
                CompleteTodoToolName,
                resolution.ErrorResult,
                $"> **{CoreStrings.TodoToolTag}** · {resolution.DisplayHint}",
                MutatedTodos: false,
                Success: false,
                Summary: $"{CoreStrings.ToolShortName(CompleteTodoToolName)} · {resolution.DisplayHint}",
                DetailText: resolution.DisplayHint,
                StatusLabel: isAmbig ? CoreStrings.TracePillAmbiguous : CoreStrings.TracePillFailed,
                IsAmbiguous: isAmbig,
                ErrorMessage: resolution.DisplayHint);
        }

        var target = resolution.Todo!;
        repository.SetTodoStatus(target.Id, targetStatus);
        var updated = repository.GetTodo(target.Id) ?? target;

        var result = new JsonObject
        {
            ["ok"] = true,
            ["action"] = completed ? "completed" : "reopened",
            ["todo"] = SerializeTodoNode(updated, nowLocal),
        };

        return new TodoToolExecutionResult(
            callId,
            CompleteTodoToolName,
            result.ToJsonString(),
            CoreStrings.TodoToolCompletedNote(completed, updated.Title),
            MutatedTodos: true,
            Success: true,
            Summary: $"{CoreStrings.TodoToolStatusVerb(completed)} · {updated.Title}",
            DetailText: updated.Title,
            StatusLabel: completed ? CoreStrings.TracePillDone : CoreStrings.TracePillReopened);
    }

    private static TodoToolExecutionResult ExecuteSearchTodos(
        string callId,
        JsonObject args,
        ITodoRepository repository,
        DateTimeOffset nowLocal,
        SearchTodosToolOptions options)
    {
        var query = GetStringArg(args, "query")?.Trim();
        var filter = GetStringArg(args, "filter")?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(filter))
        {
            filter = options.DefaultFilter;
        }

        var limit = Math.Clamp(GetIntArg(args, "limit") ?? options.DefaultLimit, 1, 50);
        var items = repository.QueryTodos(query, filter, limit);
        var summary = repository.GetTodoSummaryCounts(nowLocal);

        var itemsArr = new JsonArray();
        foreach (var item in items)
        {
            itemsArr.Add((JsonNode)SerializeTodoNode(item, nowLocal));
        }

        var result = new JsonObject
        {
            ["ok"] = true,
            ["filter"] = filter,
            ["query"] = query ?? string.Empty,
            ["count"] = items.Count,
            ["summary"] = new JsonObject
            {
                ["open"] = summary.OpenCount,
                ["dueToday"] = summary.DueTodayCount,
                ["overdue"] = summary.OverdueCount,
                ["completed"] = summary.CompletedCount,
            },
            ["items"] = itemsArr,
        };

        var scopeDesc = CoreStrings.TodoToolSearchScope(query, filter);
        var display = CoreStrings.TodoToolSearchedNote(scopeDesc, items.Count, summary.OpenCount, summary.DueTodayCount, summary.OverdueCount);
        var detailLines = items.Count > 0
            ? string.Join('\n', items.Take(8).Select(static it => $"• {it.Title} ({TodoMetadata.GetStatusDisplayName(it.Status)} · {TodoMetadata.GetPriorityDisplayName(it.Priority)})"))
            : display.TrimStart('>', ' ');
        return new TodoToolExecutionResult(
            callId,
            SearchTodosToolName,
            result.ToJsonString(),
            display,
            MutatedTodos: false,
            Success: true,
            Summary: $"{CoreStrings.ToolShortName(SearchTodosToolName)} · {scopeDesc}",
            DetailText: detailLines,
            StatusLabel: CoreStrings.TraceTodoSearchSummary(items.Count),
            ResultCount: items.Count);
    }

    private static TodoToolExecutionResult ExecuteUpdateTodo(
        string callId,
        JsonObject args,
        ITodoRepository repository,
        DateTimeOffset nowLocal,
        TodoMatchToolOptions options)
    {
        var resolution = ResolveSingleTodo(args, repository, defaultFilter: "all", nowLocal, options.AllowFuzzyQueryMatch);
        if (resolution.ErrorResult is not null)
        {
            var isAmbig = resolution.ErrorResult.Contains("\"ambiguous\":true", StringComparison.Ordinal);
            return new TodoToolExecutionResult(
                callId,
                UpdateTodoToolName,
                resolution.ErrorResult,
                $"> **{CoreStrings.TodoToolTag}** · {resolution.DisplayHint}",
                MutatedTodos: false,
                Success: false,
                Summary: $"{CoreStrings.ToolShortName(UpdateTodoToolName)} · {resolution.DisplayHint}",
                DetailText: resolution.DisplayHint,
                StatusLabel: isAmbig ? CoreStrings.TracePillAmbiguous : CoreStrings.TracePillFailed,
                IsAmbiguous: isAmbig,
                ErrorMessage: resolution.DisplayHint);
        }

        var todo = resolution.Todo!;
        var newTitle = GetStringArg(args, "title")?.Trim();
        if (!string.IsNullOrWhiteSpace(newTitle))
        {
            todo.Title = newTitle;
        }

        if (args.ContainsKey("notes"))
        {
            todo.Notes = GetStringArg(args, "notes")?.Trim() ?? string.Empty;
        }

        var newPriority = GetStringArg(args, "priority");
        if (!string.IsNullOrWhiteSpace(newPriority))
        {
            todo.Priority = TodoMetadata.ParsePriority(newPriority, todo.Priority);
        }

        var newStatus = GetStringArg(args, "status")?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(newStatus))
        {
            todo.Status = newStatus switch
            {
                "in_progress" or "进行中" => TodoStatus.InProgress,
                "completed" or "done" or "已完成" => TodoStatus.Completed,
                "pending" or "待办" => TodoStatus.Pending,
                _ => todo.Status,
            };
        }

        if (args.ContainsKey("category"))
        {
            var cat = GetStringArg(args, "category")?.Trim().TrimStart('#');
            todo.Category = string.IsNullOrWhiteSpace(cat) ? null : cat;
        }

        if (args.ContainsKey("due"))
        {
            var dueRaw = GetStringArg(args, "due")?.Trim();
            if (string.IsNullOrEmpty(dueRaw))
            {
                todo.DueAtUtc = null;
            }
            else if (TodoQuickInputParser.TryParseFormDateTime(dueRaw, defaultEndOfDay: true, nowLocal, out var parsedDue))
            {
                todo.DueAtUtc = parsedDue;
            }
        }

        if (args.ContainsKey("remind_at"))
        {
            var remRaw = GetStringArg(args, "remind_at")?.Trim();
            if (string.IsNullOrEmpty(remRaw))
            {
                todo.RemindAtUtc = null;
            }
            else if (TodoQuickInputParser.TryParseFormDateTime(remRaw, defaultEndOfDay: false, nowLocal, out var parsedRem))
            {
                todo.RemindAtUtc = parsedRem;
                todo.IsReminded = false;
            }
        }

        repository.SaveTodo(todo);
        var saved = repository.GetTodo(todo.Id) ?? todo;

        var result = new JsonObject
        {
            ["ok"] = true,
            ["action"] = "updated",
            ["todo"] = SerializeTodoNode(saved, nowLocal),
        };
        var statusLabel = TodoMetadata.GetStatusDisplayName(saved.Status);
        var priorityLabel = TodoMetadata.GetPriorityDisplayName(saved.Priority);
        return new TodoToolExecutionResult(
            callId,
            UpdateTodoToolName,
            result.ToJsonString(),
            CoreStrings.TodoToolUpdatedNote(saved.Title, statusLabel, priorityLabel),
            MutatedTodos: true,
            Success: true,
            Summary: $"{CoreStrings.ToolShortName(UpdateTodoToolName)} · {saved.Title}",
            DetailText: $"{statusLabel} · {priorityLabel}",
            StatusLabel: CoreStrings.TracePillUpdated);
    }

    private static (TodoItem? Todo, string? ErrorResult, string DisplayHint) ResolveSingleTodo(
        JsonObject args,
        ITodoRepository repository,
        string defaultFilter,
        DateTimeOffset nowLocal,
        bool allowFuzzyQueryMatch)
    {
        var todoId = GetStringArg(args, "todo_id")?.Trim();
        if (!string.IsNullOrWhiteSpace(todoId))
        {
            var exact = repository.GetTodo(todoId);
            if (exact is not null)
            {
                return (exact, null, string.Empty);
            }

            return (null, BuildErrorJson(CoreStrings.TodoToolNotFoundByIdJson(todoId)), CoreStrings.TodoToolNotFoundByIdHint(todoId));
        }

        if (!allowFuzzyQueryMatch)
        {
            return (null, BuildErrorJson(CoreStrings.TodoToolStrictModeJson), CoreStrings.TodoToolStrictModeHint);
        }

        var query = GetStringArg(args, "query")?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return (null, BuildErrorJson(CoreStrings.TodoToolMissingLocatorJson), CoreStrings.TodoToolMissingLocatorHint);
        }

        var matches = repository.QueryTodos(query, defaultFilter, limit: 10);
        if (matches.Count == 0 && !string.Equals(defaultFilter, "all", StringComparison.Ordinal))
        {
            matches = repository.QueryTodos(query, "all", limit: 10);
        }

        if (matches.Count == 0)
        {
            return (null, BuildErrorJson(CoreStrings.TodoToolNotFoundByQueryJson(query)), CoreStrings.TodoToolNotFoundByQueryHint(query));
        }

        if (matches.Count == 1)
        {
            return (matches[0], null, string.Empty);
        }

        var exactTitle = matches.FirstOrDefault(m => string.Equals(m.Title, query, StringComparison.OrdinalIgnoreCase));
        if (exactTitle is not null)
        {
            return (exactTitle, null, string.Empty);
        }

        var candidatesArr = new JsonArray();
        foreach (var m in matches.Take(6))
        {
            candidatesArr.Add((JsonNode)SerializeTodoNode(m, nowLocal));
        }

        var ambiguousObj = new JsonObject
        {
            ["ok"] = false,
            ["ambiguous"] = true,
            ["message"] = CoreStrings.TodoToolAmbiguousJson(matches.Count, query),
            ["candidates"] = candidatesArr,
        };
        return (null, ambiguousObj.ToJsonString(), CoreStrings.TodoToolAmbiguousHint(query, matches.Count));
    }

    private static JsonObject SerializeTodoNode(TodoItem todo, DateTimeOffset nowLocal)
    {
        var node = new JsonObject
        {
            ["id"] = todo.Id,
            ["title"] = todo.Title,
            ["status"] = todo.Status.ToString().ToLowerInvariant(),
            ["statusLabel"] = TodoMetadata.GetStatusDisplayName(todo.Status),
            ["priority"] = todo.Priority.ToString().ToLowerInvariant(),
            ["priorityLabel"] = TodoMetadata.GetPriorityDisplayName(todo.Priority),
        };
        if (!string.IsNullOrWhiteSpace(todo.Category))
        {
            node["category"] = todo.Category;
        }

        if (!string.IsNullOrWhiteSpace(todo.Notes))
        {
            node["notes"] = todo.Notes;
        }

        if (todo.DueAtUtc.HasValue)
        {
            node["due"] = TodoQuickInputParser.FormatEditableDateTime(todo.DueAtUtc);
            node["dueBadge"] = TodoQuickInputParser.FormatDueBadge(todo.DueAtUtc, nowLocal);
        }

        if (todo.RemindAtUtc.HasValue)
        {
            node["remindAt"] = TodoQuickInputParser.FormatEditableDateTime(todo.RemindAtUtc);
            node["isReminded"] = todo.IsReminded;
        }

        return node;
    }

    private static string BuildErrorJson(string message) =>
        new JsonObject { ["ok"] = false, ["error"] = message }.ToJsonString();

    private static string? GetStringArg(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        return node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToString();
    }

    private static bool? GetBoolArg(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<bool>(out var b))
        {
            return b;
        }

        return bool.TryParse(node.ToString(), out var parsed) ? parsed : null;
    }

    private static int? GetIntArg(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<int>(out var i))
        {
            return i;
        }

        return int.TryParse(node.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}
