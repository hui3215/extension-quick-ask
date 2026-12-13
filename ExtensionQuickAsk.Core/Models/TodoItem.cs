using System.Text.Json.Serialization;

namespace ExtensionQuickAsk.Core.Models;

public enum TodoStatus
{
    Pending = 0,
    InProgress = 1,
    Completed = 2,
    Archived = 3,
}

public enum TodoPriority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Urgent = 3,
}

public static class TodoMetadata
{
    public static string GetPriorityDisplayName(TodoPriority priority) => priority switch
    {
        TodoPriority.Urgent => "紧急",
        TodoPriority.High => "高优",
        TodoPriority.Medium => "中优",
        TodoPriority.Low => "低优",
        _ => "中优",
    };

    public static string GetStatusDisplayName(TodoStatus status) => status switch
    {
        TodoStatus.Pending => "待办",
        TodoStatus.InProgress => "进行中",
        TodoStatus.Completed => "已完成",
        TodoStatus.Archived => "已归档",
        _ => "待办",
    };

    public static TodoPriority NextPriority(TodoPriority current) => current switch
    {
        TodoPriority.Low => TodoPriority.Medium,
        TodoPriority.Medium => TodoPriority.High,
        TodoPriority.High => TodoPriority.Urgent,
        TodoPriority.Urgent => TodoPriority.Low,
        _ => TodoPriority.Medium,
    };

    public static TodoPriority ParsePriority(string? raw, TodoPriority fallback = TodoPriority.Medium) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "urgent" or "p0" or "紧急" or "3" => TodoPriority.Urgent,
            "high" or "p1" or "高" or "高优" or "2" => TodoPriority.High,
            "medium" or "normal" or "p2" or "中" or "中优" or "1" => TodoPriority.Medium,
            "low" or "p3" or "低" or "低优" or "0" => TodoPriority.Low,
            _ => fallback,
        };
}

public sealed class TodoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public TodoStatus Status { get; set; } = TodoStatus.Pending;

    public TodoPriority Priority { get; set; } = TodoPriority.Medium;

    public string? Category { get; set; }

    public long? DueAtUtc { get; set; }

    public long? RemindAtUtc { get; set; }

    public bool IsReminded { get; set; }

    public string? SourceSessionId { get; set; }

    public long? SourceMessageId { get; set; }

    public long CreatedAtUtc { get; set; }

    public long UpdatedAtUtc { get; set; }

    public long? CompletedAtUtc { get; set; }

    public bool IsOpen => Status is TodoStatus.Pending or TodoStatus.InProgress;
}

public sealed record TodoSummaryCounts(
    int OpenCount,
    int DueTodayCount,
    int OverdueCount,
    int CompletedCount);

public sealed class ExtractedTodoDto
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("priority")]
    public string? Priority { get; set; }

    [JsonPropertyName("category")]
    public string? Category { get; set; }

    [JsonPropertyName("due")]
    public string? Due { get; set; }
}
