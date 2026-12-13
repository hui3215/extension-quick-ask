using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Storage;

namespace ExtensionQuickAsk.Core.Services;

public sealed record TodoToolExecutionResult(
    string CallId,
    string ToolName,
    string ResultJson,
    string DisplayNote,
    bool MutatedTodos);

public static class TodoAiToolExecutor
{
    public const string CreateTodoToolName = "create_todo";
    public const string CompleteTodoToolName = "complete_todo";
    public const string SearchTodosToolName = "search_todos";
    public const string UpdateTodoToolName = "update_todo";

    public static readonly IReadOnlyList<AiToolDefinition> ToolDefinitions =
    [
        new(
            Name: CreateTodoToolName,
            Description: "创建一条新的本地待办事项（Todo）。当用户希望记录任务、添加待办、设置日程提醒时调用。",
            ParametersJsonSchema: """
                {
                  "type": "object",
                  "properties": {
                    "title": { "type": "string", "description": "待办标题，简洁清晰（必填）" },
                    "notes": { "type": "string", "description": "可选补充备注或 Markdown 步骤" },
                    "priority": { "type": "string", "enum": ["low", "medium", "high", "urgent"], "description": "优先级，默认 medium" },
                    "category": { "type": "string", "description": "可选分类标签（不含 #，例如 工作、学习、生活）" },
                    "due": { "type": "string", "description": "可选截止日期时间，支持 yyyy-MM-dd、yyyy-MM-dd HH:mm、今天、明天 14:00 等" },
                    "remind_at": { "type": "string", "description": "可选本地桌面提醒时间（yyyy-MM-dd HH:mm）；若 due 已带具体时刻且此处留空，会自动开启提醒" }
                  },
                  "required": ["title"]
                }
                """),
        new(
            Name: CompleteTodoToolName,
            Description: "将指定待办标记为已完成（或恢复为未完成）。可通过 todo_id 精确指定，或通过 query 按标题关键词匹配。",
            ParametersJsonSchema: """
                {
                  "type": "object",
                  "properties": {
                    "todo_id": { "type": "string", "description": "待办事项 ID（优先使用，可先调用 search_todos 获取）" },
                    "query": { "type": "string", "description": "当未知 todo_id 时，用于匹配待办标题的关键词" },
                    "completed": { "type": "boolean", "description": "true 标记已完成（默认），false 恢复为未完成" }
                  }
                }
                """),
        new(
            Name: SearchTodosToolName,
            Description: "检索和列出本地待办事项（Todo）及统计汇总。支持按关键词与状态/优先级/今日逾期筛选。",
            ParametersJsonSchema: """
                {
                  "type": "object",
                  "properties": {
                    "query": { "type": "string", "description": "可选搜索关键词（匹配标题、备注与分类）" },
                    "filter": { "type": "string", "enum": ["open", "today_overdue", "high", "in_progress", "completed", "all"], "description": "筛选视图，默认 open（所有未完成）" },
                    "limit": { "type": "integer", "description": "最多返回条数（1~50，默认 20）" }
                  }
                }
                """),
        new(
            Name: UpdateTodoToolName,
            Description: "修改已有待办事项的标题、备注、优先级、状态、分类、截止时间或提醒时间。",
            ParametersJsonSchema: """
                {
                  "type": "object",
                  "properties": {
                    "todo_id": { "type": "string", "description": "待办事项 ID（优先使用）" },
                    "query": { "type": "string", "description": "未知 ID 时用于匹配待办标题的关键词" },
                    "title": { "type": "string", "description": "新标题" },
                    "notes": { "type": "string", "description": "新备注" },
                    "priority": { "type": "string", "enum": ["low", "medium", "high", "urgent"], "description": "新优先级" },
                    "status": { "type": "string", "enum": ["pending", "in_progress", "completed"], "description": "新状态" },
                    "category": { "type": "string", "description": "新分类标签（不含 #）" },
                    "due": { "type": "string", "description": "新截止时间（yyyy-MM-dd 或 yyyy-MM-dd HH:mm，传空字符串清除）" },
                    "remind_at": { "type": "string", "description": "新提醒时间（yyyy-MM-dd HH:mm，传空字符串清除）" }
                  }
                }
                """),
    ];

    public static string BuildToolSystemHint(
        DateTimeOffset? nowLocal = null,
        IReadOnlyCollection<string>? enabledToolNames = null)
    {
        var now = nowLocal ?? DateTimeOffset.Now;
        var weekday = now.DayOfWeek switch
        {
            DayOfWeek.Monday => "周一",
            DayOfWeek.Tuesday => "周二",
            DayOfWeek.Wednesday => "周三",
            DayOfWeek.Thursday => "周四",
            DayOfWeek.Friday => "周五",
            DayOfWeek.Saturday => "周六",
            _ => "周日",
        };
        var names = enabledToolNames is { Count: > 0 }
            ? string.Join(" / ", enabledToolNames)
            : $"{CreateTodoToolName} / {SearchTodosToolName} / {CompleteTodoToolName} / {UpdateTodoToolName}";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"【内置 Todo 待办工具（当前本地时间：{now:yyyy-MM-dd HH:mm} {weekday}）】\n当用户请求对应的待办操作时，请直接调用当前可用的 Todo 工具（{names}）执行真实操作，并基于工具返回的准确结果简洁回复用户；普通问答无需调用工具。");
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
                BuildErrorJson($"未知工具：{call.Name}"),
                $"> **Todo 工具** · 忽略未知工具 `{call.Name}`",
                MutatedTodos: false),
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
                BuildErrorJson("缺少必填参数 title（待办标题不能为空）。"),
                "> **Todo 工具** · 创建失败：缺少待办标题",
                MutatedTodos: false);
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
            metaParts.Add(todo.RemindAtUtc.HasValue ? $"{badge} · 已设提醒" : badge);
        }

        var display = $"> **Todo 工具** · 已创建待办：**{todo.Title}**（{string.Join(" · ", metaParts)}）";
        return new TodoToolExecutionResult(callId, CreateTodoToolName, result.ToJsonString(), display, MutatedTodos: true);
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
            return new TodoToolExecutionResult(
                callId,
                CompleteTodoToolName,
                resolution.ErrorResult,
                $"> **Todo 工具** · {resolution.DisplayHint}",
                MutatedTodos: false);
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

        var verb = completed ? "已完成待办" : "已恢复待办为未完成";
        return new TodoToolExecutionResult(
            callId,
            CompleteTodoToolName,
            result.ToJsonString(),
            $"> **Todo 工具** · {verb}：**{updated.Title}**",
            MutatedTodos: true);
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

        var scopeDesc = !string.IsNullOrWhiteSpace(query)
            ? $"关键词「{query}」"
            : filter switch
            {
                "today_overdue" => "今日与逾期",
                "high" => "高优先级",
                "in_progress" => "进行中",
                "completed" => "已完成",
                "all" => "全部",
                _ => "未完成",
            };
        var display = $"> **Todo 工具** · 已检索待办（{scopeDesc}）：命中 {items.Count} 条（全局未完成 {summary.OpenCount} · 今日到期 {summary.DueTodayCount} · 逾期 {summary.OverdueCount}）";
        return new TodoToolExecutionResult(callId, SearchTodosToolName, result.ToJsonString(), display, MutatedTodos: false);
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
            return new TodoToolExecutionResult(
                callId,
                UpdateTodoToolName,
                resolution.ErrorResult,
                $"> **Todo 工具** · {resolution.DisplayHint}",
                MutatedTodos: false);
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
        return new TodoToolExecutionResult(
            callId,
            UpdateTodoToolName,
            result.ToJsonString(),
            $"> **Todo 工具** · 已更新待办：**{saved.Title}**（{TodoMetadata.GetStatusDisplayName(saved.Status)} · {TodoMetadata.GetPriorityDisplayName(saved.Priority)}）",
            MutatedTodos: true);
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

            return (null, BuildErrorJson($"未找到 ID 为 {todoId} 的待办事项。"), $"未找到待办 `{todoId}`");
        }

        if (!allowFuzzyQueryMatch)
        {
            return (null, BuildErrorJson("当前工具已开启严格匹配模式：请先调用 search_todos 获取准确 todo_id 后再执行此操作。"), "严格模式要求提供精确 todo_id");
        }

        var query = GetStringArg(args, "query")?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return (null, BuildErrorJson("请提供 todo_id 或用于匹配待办标题的 query 参数。"), "缺少待办标识参数");
        }

        var matches = repository.QueryTodos(query, defaultFilter, limit: 10);
        if (matches.Count == 0 && !string.Equals(defaultFilter, "all", StringComparison.Ordinal))
        {
            matches = repository.QueryTodos(query, "all", limit: 10);
        }

        if (matches.Count == 0)
        {
            return (null, BuildErrorJson($"未找到包含「{query}」的待办事项。"), $"未找到匹配「{query}」的待办");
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
            ["message"] = $"匹配到 {matches.Count} 条包含「{query}」的待办，请向用户确认或使用具体 todo_id 重新调用。",
            ["candidates"] = candidatesArr,
        };
        return (null, ambiguousObj.ToJsonString(), $"「{query}」命中 {matches.Count} 条候选待办，等待进一步确认");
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
