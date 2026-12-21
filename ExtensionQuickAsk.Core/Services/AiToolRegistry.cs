using System.Globalization;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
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
    public static IReadOnlyList<AiToolDescriptor> AllTools =>
    [
        new(
            ToolId: WebSearchAiToolExecutor.WebSearchToolName,
            DisplayName: CoreStrings.ToolDisplayName(WebSearchAiToolExecutor.WebSearchToolName),
            ShortName: CoreStrings.ToolShortName(WebSearchAiToolExecutor.WebSearchToolName),
            GroupId: AiToolGroupIds.Web,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Web),
            Subtitle: CoreStrings.ToolSubtitle(WebSearchAiToolExecutor.WebSearchToolName),
            Description: CoreStrings.ToolDescription(WebSearchAiToolExecutor.WebSearchToolName),
            DefaultEnabled: true,
            IsReadOnly: true,
            Definition: FindDefinition(WebSearchAiToolExecutor.ToolDefinitions, WebSearchAiToolExecutor.WebSearchToolName)),
        new(
            ToolId: WebSearchAiToolExecutor.FetchWebPageToolName,
            DisplayName: CoreStrings.ToolDisplayName(WebSearchAiToolExecutor.FetchWebPageToolName),
            ShortName: CoreStrings.ToolShortName(WebSearchAiToolExecutor.FetchWebPageToolName),
            GroupId: AiToolGroupIds.Web,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Web),
            Subtitle: CoreStrings.ToolSubtitle(WebSearchAiToolExecutor.FetchWebPageToolName),
            Description: CoreStrings.ToolDescription(WebSearchAiToolExecutor.FetchWebPageToolName),
            DefaultEnabled: true,
            IsReadOnly: true,
            Definition: FindDefinition(WebSearchAiToolExecutor.ToolDefinitions, WebSearchAiToolExecutor.FetchWebPageToolName)),
        new(
            ToolId: TodoAiToolExecutor.CreateTodoToolName,
            DisplayName: CoreStrings.ToolDisplayName(TodoAiToolExecutor.CreateTodoToolName),
            ShortName: CoreStrings.ToolShortName(TodoAiToolExecutor.CreateTodoToolName),
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: CoreStrings.ToolSubtitle(TodoAiToolExecutor.CreateTodoToolName),
            Description: CoreStrings.ToolDescription(TodoAiToolExecutor.CreateTodoToolName),
            DefaultEnabled: true,
            IsReadOnly: false,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.CreateTodoToolName)),
        new(
            ToolId: TodoAiToolExecutor.SearchTodosToolName,
            DisplayName: CoreStrings.ToolDisplayName(TodoAiToolExecutor.SearchTodosToolName),
            ShortName: CoreStrings.ToolShortName(TodoAiToolExecutor.SearchTodosToolName),
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: CoreStrings.ToolSubtitle(TodoAiToolExecutor.SearchTodosToolName),
            Description: CoreStrings.ToolDescription(TodoAiToolExecutor.SearchTodosToolName),
            DefaultEnabled: true,
            IsReadOnly: true,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.SearchTodosToolName)),
        new(
            ToolId: TodoAiToolExecutor.CompleteTodoToolName,
            DisplayName: CoreStrings.ToolDisplayName(TodoAiToolExecutor.CompleteTodoToolName),
            ShortName: CoreStrings.ToolShortName(TodoAiToolExecutor.CompleteTodoToolName),
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: CoreStrings.ToolSubtitle(TodoAiToolExecutor.CompleteTodoToolName),
            Description: CoreStrings.ToolDescription(TodoAiToolExecutor.CompleteTodoToolName),
            DefaultEnabled: true,
            IsReadOnly: false,
            Definition: FindDefinition(TodoAiToolExecutor.ToolDefinitions, TodoAiToolExecutor.CompleteTodoToolName)),
        new(
            ToolId: TodoAiToolExecutor.UpdateTodoToolName,
            DisplayName: CoreStrings.ToolDisplayName(TodoAiToolExecutor.UpdateTodoToolName),
            ShortName: CoreStrings.ToolShortName(TodoAiToolExecutor.UpdateTodoToolName),
            GroupId: AiToolGroupIds.Todo,
            GroupDisplayName: AiToolGroupIds.GetDisplayName(AiToolGroupIds.Todo),
            Subtitle: CoreStrings.ToolSubtitle(TodoAiToolExecutor.UpdateTodoToolName),
            Description: CoreStrings.ToolDescription(TodoAiToolExecutor.UpdateTodoToolName),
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
                return CoreStrings.ToolSummaryWebSearch(engine, settings.WebSearchMaxResults, WebSearchToolOptions.FormatTimeRangeLabel(opt.DefaultTimeRange));
            }

            case WebSearchAiToolExecutor.FetchWebPageToolName:
            {
                var opt = FetchWebPageToolOptions.Parse(config.ConfigJson);
                return CoreStrings.ToolSummaryFetchWebPage(opt.DefaultMaxChars, opt.TimeoutSeconds, opt.BlockPrivateNetwork);
            }

            case TodoAiToolExecutor.CreateTodoToolName:
            {
                var opt = CreateTodoToolOptions.Parse(config.ConfigJson);
                var prio = TodoMetadata.GetPriorityDisplayName(TodoMetadata.ParsePriority(opt.DefaultPriority));
                return CoreStrings.ToolSummaryCreateTodo(prio, opt.DefaultCategory, opt.AutoRemindOnExplicitTime);
            }

            case TodoAiToolExecutor.SearchTodosToolName:
            {
                var opt = SearchTodosToolOptions.Parse(config.ConfigJson);
                return CoreStrings.ToolSummarySearchTodos(SearchTodosToolOptions.FormatFilterLabel(opt.DefaultFilter), opt.DefaultLimit);
            }

            case TodoAiToolExecutor.CompleteTodoToolName:
            case TodoAiToolExecutor.UpdateTodoToolName:
            {
                var opt = TodoMatchToolOptions.Parse(config.ConfigJson);
                return CoreStrings.ToolSummaryTodoMatch(opt.AllowFuzzyQueryMatch);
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
