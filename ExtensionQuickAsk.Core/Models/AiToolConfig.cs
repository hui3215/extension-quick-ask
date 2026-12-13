using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExtensionQuickAsk.Core.Models;

public static class AiToolGroupIds
{
    public const string Web = "web";
    public const string Todo = "todo";

    public static string GetDisplayName(string? groupId) => groupId?.Trim().ToLowerInvariant() switch
    {
        Web => "联网与网页工具",
        Todo => "Todo 待办工具",
        _ => "其他工具",
    };
}

public sealed record AiToolDescriptor(
    string ToolId,
    string DisplayName,
    string ShortName,
    string GroupId,
    string GroupDisplayName,
    string Subtitle,
    string Description,
    bool DefaultEnabled,
    bool IsReadOnly,
    AiToolDefinition Definition);

public sealed class AiToolConfig
{
    public string ToolId { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public string? ConfigJson { get; set; }

    public long UpdatedAtUtc { get; set; }
}

public sealed record WebSearchToolOptions(string DefaultTimeRange = "any")
{
    public static WebSearchToolOptions Default { get; } = new();

    public static WebSearchToolOptions Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var timeRange = AiToolOptionJson.ReadString(root, "defaultTimeRange")?.Trim().ToLowerInvariant() switch
            {
                "day" => "day",
                "week" => "week",
                "month" => "month",
                "year" => "year",
                _ => "any",
            };
            return new WebSearchToolOptions(timeRange);
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string ToJson() => new JsonObject
    {
        ["defaultTimeRange"] = DefaultTimeRange,
    }.ToJsonString();

    public static string FormatTimeRangeLabel(string? range) => range?.Trim().ToLowerInvariant() switch
    {
        "day" => "最近一天",
        "week" => "最近一周",
        "month" => "最近一月",
        "year" => "最近一年",
        _ => "不限时间",
    };
}

public sealed record FetchWebPageToolOptions(
    int DefaultMaxChars = 8000,
    int TimeoutSeconds = 12,
    bool BlockPrivateNetwork = true)
{
    public static FetchWebPageToolOptions Default { get; } = new();

    public static FetchWebPageToolOptions Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var maxChars = Math.Clamp(AiToolOptionJson.ReadInt(root, "defaultMaxChars") ?? Default.DefaultMaxChars, 1000, 15_000);
            var timeout = Math.Clamp(AiToolOptionJson.ReadInt(root, "timeoutSeconds") ?? Default.TimeoutSeconds, 5, 30);
            var blockPrivate = AiToolOptionJson.ReadBool(root, "blockPrivateNetwork") ?? Default.BlockPrivateNetwork;
            return new FetchWebPageToolOptions(maxChars, timeout, blockPrivate);
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string ToJson() => new JsonObject
    {
        ["defaultMaxChars"] = Math.Clamp(DefaultMaxChars, 1000, 15_000),
        ["timeoutSeconds"] = Math.Clamp(TimeoutSeconds, 5, 30),
        ["blockPrivateNetwork"] = BlockPrivateNetwork,
    }.ToJsonString();
}

public sealed record CreateTodoToolOptions(
    string DefaultPriority = "medium",
    string DefaultCategory = "",
    bool AutoRemindOnExplicitTime = true)
{
    public static CreateTodoToolOptions Default { get; } = new();

    public static CreateTodoToolOptions Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var priority = AiToolOptionJson.ReadString(root, "defaultPriority")?.Trim().ToLowerInvariant() switch
            {
                "low" => "low",
                "high" => "high",
                "urgent" => "urgent",
                _ => "medium",
            };
            var category = (AiToolOptionJson.ReadString(root, "defaultCategory") ?? string.Empty).Trim().TrimStart('#');
            var autoRemind = AiToolOptionJson.ReadBool(root, "autoRemindOnExplicitTime") ?? Default.AutoRemindOnExplicitTime;
            return new CreateTodoToolOptions(priority, category, autoRemind);
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string ToJson() => new JsonObject
    {
        ["defaultPriority"] = DefaultPriority,
        ["defaultCategory"] = DefaultCategory.Trim().TrimStart('#'),
        ["autoRemindOnExplicitTime"] = AutoRemindOnExplicitTime,
    }.ToJsonString();
}

public sealed record SearchTodosToolOptions(
    string DefaultFilter = "open",
    int DefaultLimit = 20)
{
    public static SearchTodosToolOptions Default { get; } = new();

    public static SearchTodosToolOptions Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var filter = AiToolOptionJson.ReadString(root, "defaultFilter")?.Trim().ToLowerInvariant() switch
            {
                "today_overdue" => "today_overdue",
                "high" => "high",
                "in_progress" => "in_progress",
                "completed" => "completed",
                "all" => "all",
                _ => "open",
            };
            var limit = Math.Clamp(AiToolOptionJson.ReadInt(root, "defaultLimit") ?? Default.DefaultLimit, 1, 50);
            return new SearchTodosToolOptions(filter, limit);
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string ToJson() => new JsonObject
    {
        ["defaultFilter"] = DefaultFilter,
        ["defaultLimit"] = Math.Clamp(DefaultLimit, 1, 50),
    }.ToJsonString();

    public static string FormatFilterLabel(string? filter) => filter?.Trim().ToLowerInvariant() switch
    {
        "today_overdue" => "今日与逾期",
        "high" => "高优先级",
        "in_progress" => "进行中",
        "completed" => "已完成",
        "all" => "全部待办",
        _ => "未完成",
    };
}

public sealed record TodoMatchToolOptions(bool AllowFuzzyQueryMatch = true)
{
    public static TodoMatchToolOptions Default { get; } = new();

    public static TodoMatchToolOptions Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Default;
            }

            var allowFuzzy = AiToolOptionJson.ReadBool(root, "allowFuzzyQueryMatch") ?? Default.AllowFuzzyQueryMatch;
            return new TodoMatchToolOptions(allowFuzzy);
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public string ToJson() => new JsonObject
    {
        ["allowFuzzyQueryMatch"] = AllowFuzzyQueryMatch,
    }.ToJsonString();
}

internal static class AiToolOptionJson
{
    public static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    public static int? ReadInt(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
        {
            return val;
        }

        if (prop.ValueKind == JsonValueKind.String &&
            int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    public static bool? ReadBool(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (prop.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
