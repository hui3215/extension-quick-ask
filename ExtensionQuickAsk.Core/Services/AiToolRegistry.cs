using System.Globalization;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ActiveToolResolution(
    IReadOnlyList<AiToolDefinition> Definitions,
    IReadOnlySet<string> ActiveToolNames,
    IReadOnlyList<string> ActiveTodoToolNames,
    IReadOnlyList<string> ActiveWebToolNames,
    IReadOnlyDictionary<string, AiToolConfig> ConfigMap);

public static class AiToolRegistry
{
    public static readonly IReadOnlyList<AiToolDescriptor> AllTools =
    [
        new(
            ToolId: WebSearchAiToolExecutor.WebSearchToolName,
            DisplayName: "联网搜索 · web_search",
            ShortName: "联网搜索",
            GroupId: AiToolGroupIds.Web,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Web),
            Subtitle: "检索互联网实时资讯、最新技术文档与公开事实",
            Description: "当问题涉及实时动态、最新框架版本、新闻事件或需要外部事实核查时，由 AI 自动发起互联网搜索，并返回标题、URL 与摘要列表。支持免 Key（Auto / Bing RSS / DuckDuckGo）及 Tavily / Brave / Serper / 博查 / 自建 SearXNG。",
            DefaultEnabled: true,
            IsReadOnly: true,
            Definition: FindDefinition(WebSearchAiToolExecutor.ToolDefinitions, WebSearchAiToolExecutor.WebSearchToolName)),
        new(
            ToolId: WebSearchAiToolExecutor.FetchWebPageToolName,
            DisplayName: "网页正文读取 · fetch_webpage",
            ShortName: "网页读取",
            GroupId: AiToolGroupIds.Web,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Web),
            Subtitle: "抓取并提取指定 http/https 网页的纯文本正文",
            Description: "适合在 web_search 返回候选链接后精读关键文档或文章正文，或读取用户贴出的具体链接。默认开启内网/本机 SSRF 安全拦截并限制单次提取字符上限。",
            DefaultEnabled: true,
            IsReadOnly: true,
            Definition: FindDefinition(WebSearchAiToolExecutor.ToolDefinitions, WebSearchAiToolExecutor.FetchWebPageToolName)),
        new(
            ToolId: TodoAiToolExecutor.CreateTodoToolName,
            DisplayName: "创建待办 · create_todo",
            ShortName: "创建待办",
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: "在对话中直接创建本地待办事项与到期提醒",
            Description: "允许 AI 在自然对话中识别用户的任务安排，直接向本地 SQLite 待办清单写入新任务（支持标题、备注、优先级、分类、截止时间与桌面提醒）。",
            DefaultEnabled: true,
            IsReadOnly: false,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.CreateTodoToolName)),
        new(
            ToolId: TodoAiToolExecutor.SearchTodosToolName,
            DisplayName: "检索待办 · search_todos",
            ShortName: "检索待办",
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: "查询、筛选与统计本地待办清单（只读）",
            Description: "允许 AI 按关键词、状态、优先级或今日/逾期视图查询你的本地待办事项及汇总计数，不会修改任何待办数据。",
            DefaultEnabled: true,
            IsReadOnly: true,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.SearchTodosToolName)),
        new(
            ToolId: TodoAiToolExecutor.CompleteTodoToolName,
            DisplayName: "完成待办 · complete_todo",
            ShortName: "完成待办",
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: "将指定待办标记为已完成或重新打开",
            Description: "允许 AI 根据 todo_id 或标题关键词将本地待办勾选完成（或恢复未完成）。可在配置中关闭关键词模糊匹配以要求必须通过精确 todo_id 操作。",
            DefaultEnabled: true,
            IsReadOnly: false,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.CompleteTodoToolName)),
        new(
            ToolId: TodoAiToolExecutor.UpdateTodoToolName,
            DisplayName: "修改待办 · update_todo",
            ShortName: "修改待办",
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: "修改已有待办的标题、备注、优先级、状态与时间",
            Description: "允许 AI 更新本地已有待办的任意字段（标题、备注、优先级、状态、分类、截止/提醒时间）。可在配置中关闭模糊匹配以提高防误改安全性。",
            DefaultEnabled: true,
            IsReadOnly: false,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.UpdateTodoToolName)),
    ];

    public static AiToolDescriptor? GetDescriptor(string? toolId)
    {
        if (string.IsNullOrWhiteSpace(toolId))
        {
            return null;
        }

        var normalized = toolId.Trim();
        foreach (var item in AllTools)
        {
            if (string.Equals(item.ToolId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    public static IReadOnlyList<AiToolDescriptor> GetToolsByGroup(string groupId) =>
        AllTools.Where(t => string.Equals(t.GroupId, groupId, StringComparison.OrdinalIgnoreCase)).ToList();

    public static AiToolConfig CreateDefaultConfig(string toolId)
    {
        var desc = GetDescriptor(toolId);
        var normalizedId = desc?.ToolId ?? toolId.Trim().ToLowerInvariant();
        return new AiToolConfig
        {
            ToolId = normalizedId,
            Enabled = desc?.DefaultEnabled ?? true,
            ConfigJson = GetDefaultConfigJson(normalizedId),
            UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }

    public static string? GetDefaultConfigJson(string toolId) => toolId.Trim().ToLowerInvariant() switch
    {
        WebSearchAiToolExecutor.WebSearchToolName => WebSearchToolOptions.Default.ToJson(),
        WebSearchAiToolExecutor.FetchWebPageToolName => FetchWebPageToolOptions.Default.ToJson(),
        TodoAiToolExecutor.CreateTodoToolName => CreateTodoToolOptions.Default.ToJson(),
        TodoAiToolExecutor.SearchTodosToolName => SearchTodosToolOptions.Default.ToJson(),
        TodoAiToolExecutor.CompleteTodoToolName => TodoMatchToolOptions.Default.ToJson(),
        TodoAiToolExecutor.UpdateTodoToolName => TodoMatchToolOptions.Default.ToJson(),
        _ => null,
    };

    public static bool IsGroupGloballyEnabled(string groupId, GlobalChatSettings settings) =>
        groupId.Trim().ToLowerInvariant() switch
        {
            AiToolGroupIds.Web => settings.EnableWebSearchToolsInChat,
            AiToolGroupIds.Todo => settings.EnableTodoToolsInChat,
            _ => true,
        };

    public static bool IsEffectivelyEnabled(
        AiToolDescriptor descriptor,
        AiToolConfig config,
        GlobalChatSettings settings) =>
        IsGroupGloballyEnabled(descriptor.GroupId, settings) && config.Enabled;

    public static (int EffectiveEnabled, int Total) CountEffectiveEnabled(
        IReadOnlyList<AiToolConfig> configs,
        GlobalChatSettings settings)
    {
        var map = BuildConfigMap(configs);
        var enabled = 0;
        foreach (var desc in AllTools)
        {
            var cfg = map.TryGetValue(desc.ToolId, out var existing) ? existing : CreateDefaultConfig(desc.ToolId);
            if (IsEffectivelyEnabled(desc, cfg, settings))
            {
                enabled++;
            }
        }

        return (enabled, AllTools.Count);
    }

    public static ActiveToolResolution ResolveActiveTools(
        GlobalChatSettings settings,
        ChatSession session,
        IReadOnlyList<AiToolConfig>? storedConfigs,
        bool forceWebSearch = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(session);

        var configMap = BuildConfigMap(storedConfigs);
        var definitions = new List<AiToolDefinition>(AllTools.Count);
        var activeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var activeTodoNames = new List<string>(4);
        var activeWebNames = new List<string>(2);

        var allowTodoGroup = settings.EnableTodoToolsInChat;
        var allowWebGroup = (settings.EnableWebSearchToolsInChat && session.UseWebSearch) || forceWebSearch;

        foreach (var desc in AllTools)
        {
            var cfg = configMap.TryGetValue(desc.ToolId, out var existing)
                ? existing
                : CreateDefaultConfig(desc.ToolId);
            configMap[desc.ToolId] = cfg;

            if (string.Equals(desc.GroupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
            {
                if (allowTodoGroup && cfg.Enabled)
                {
                    definitions.Add(desc.Definition);
                    activeNames.Add(desc.ToolId);
                    activeTodoNames.Add(desc.ToolId);
                }

                continue;
            }

            if (string.Equals(desc.GroupId, AiToolGroupIds.Web, StringComparison.Ordinal))
            {
                // Explicit /web always enables web_search for this turn; fetch_webpage still respects its per-tool toggle
                var isForcedPrimarySearch = forceWebSearch &&
                                            string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal);
                if (allowWebGroup && (cfg.Enabled || isForcedPrimarySearch))
                {
                    definitions.Add(desc.Definition);
                    activeNames.Add(desc.ToolId);
                    activeWebNames.Add(desc.ToolId);
                }
            }
        }

        return new ActiveToolResolution(
            Definitions: definitions,
            ActiveToolNames: activeNames,
            ActiveTodoToolNames: activeTodoNames,
            ActiveWebToolNames: activeWebNames,
            ConfigMap: configMap);
    }

    public static string FormatConfigSummary(AiToolDescriptor descriptor, AiToolConfig config, GlobalChatSettings settings)
    {
        switch (descriptor.ToolId)
        {
            case WebSearchAiToolExecutor.WebSearchToolName:
            {
                var opt = WebSearchToolOptions.Parse(config.ConfigJson);
                var engine = WebSearchEngineMetadata.GetShortName(settings.WebSearchEngine);
                return $"引擎：{engine} · 返回 {settings.WebSearchMaxResults} 条 · 时效：{WebSearchToolOptions.FormatTimeRangeLabel(opt.DefaultTimeRange)}";
            }

            case WebSearchAiToolExecutor.FetchWebPageToolName:
            {
                var opt = FetchWebPageToolOptions.Parse(config.ConfigJson);
                var guard = opt.BlockPrivateNetwork ? "内网拦截已开启" : "内网拦截已关闭";
                return string.Create(CultureInfo.InvariantCulture, $"上限 {opt.DefaultMaxChars:N0} 字 · 超时 {opt.TimeoutSeconds}s · {guard}");
            }

            case TodoAiToolExecutor.CreateTodoToolName:
            {
                var opt = CreateTodoToolOptions.Parse(config.ConfigJson);
                var prio = TodoMetadata.GetPriorityDisplayName(TodoMetadata.ParsePriority(opt.DefaultPriority));
                var catPart = string.IsNullOrWhiteSpace(opt.DefaultCategory) ? string.Empty : $" · 默认 #{opt.DefaultCategory}";
                var remPart = opt.AutoRemindOnExplicitTime ? " · 自动设提醒" : " · 不自动设提醒";
                return $"默认优先级：{prio}{catPart}{remPart}";
            }

            case TodoAiToolExecutor.SearchTodosToolName:
            {
                var opt = SearchTodosToolOptions.Parse(config.ConfigJson);
                return $"默认视图：{SearchTodosToolOptions.FormatFilterLabel(opt.DefaultFilter)} · 上限 {opt.DefaultLimit} 条";
            }

            case TodoAiToolExecutor.CompleteTodoToolName:
            case TodoAiToolExecutor.UpdateTodoToolName:
            {
                var opt = TodoMatchToolOptions.Parse(config.ConfigJson);
                return opt.AllowFuzzyQueryMatch
                    ? "支持 todo_id 与标题关键词模糊匹配"
                    : "严格模式：仅允许通过精确 todo_id 操作";
            }

            default:
                return descriptor.Subtitle;
        }
    }

    public static IReadOnlyList<(string Name, bool Required, string Description)> ExtractParameterSummaries(AiToolDefinition definition)
    {
        var list = new List<(string Name, bool Required, string Description)>();
        if (string.IsNullOrWhiteSpace(definition.ParametersJsonSchema))
        {
            return list;
        }

        try
        {
            using var doc = JsonDocument.Parse(definition.ParametersJsonSchema);
            var root = doc.RootElement;
            var requiredSet = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("required", out var reqArr) && reqArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in reqArr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } name)
                    {
                        requiredSet.Add(name);
                    }
                }
            }

            if (root.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in props.EnumerateObject())
                {
                    var desc = prop.Value.ValueKind == JsonValueKind.Object &&
                               prop.Value.TryGetProperty("description", out var descProp) &&
                               descProp.ValueKind == JsonValueKind.String
                        ? (descProp.GetString() ?? string.Empty)
                        : string.Empty;
                    list.Add((prop.Name, requiredSet.Contains(prop.Name), desc));
                }
            }
        }
        catch (JsonException)
        {
        }

        return list;
    }

    private static Dictionary<string, AiToolConfig> BuildConfigMap(IReadOnlyList<AiToolConfig>? configs)
    {
        var map = new Dictionary<string, AiToolConfig>(StringComparer.OrdinalIgnoreCase);
        if (configs is not null)
        {
            foreach (var cfg in configs)
            {
                if (!string.IsNullOrWhiteSpace(cfg.ToolId))
                {
                    map[cfg.ToolId] = cfg;
                }
            }
        }

        return map;
    }

    private static AiToolDefinition FindDefinition(IReadOnlyList<AiToolDefinition> defs, string toolName)
    {
        foreach (var def in defs)
        {
            if (string.Equals(def.Name, toolName, StringComparison.Ordinal))
            {
                return def;
            }
        }

        throw new InvalidOperationException($"Missing AiToolDefinition for '{toolName}'.");
    }
}
