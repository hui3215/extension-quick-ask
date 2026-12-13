using System.Text.Json.Serialization;

namespace ExtensionQuickAsk.Core.Models;

public static class MemoryCategories
{
    public const string Preference = "preference";
    public const string Profile = "profile";
    public const string Project = "project";
    public const string Rule = "rule";
    public const string Fact = "fact";

    public static readonly IReadOnlyList<string> All =
    [
        Preference,
        Profile,
        Project,
        Rule,
        Fact,
    ];

    public static string Normalize(string? category) => category?.Trim().ToLowerInvariant() switch
    {
        Preference or "偏好" => Preference,
        Profile or "个人背景" or "背景" => Profile,
        Project or "项目" or "项目与技术栈" => Project,
        Rule or "规则" or "长期约束" or "约束" => Rule,
        Fact or "事实" or "事实笔记" or "笔记" => Fact,
        _ => Fact,
    };

    public static string GetDisplayName(string? category) => Normalize(category) switch
    {
        Preference => "偏好",
        Profile => "个人背景",
        Project => "项目与技术栈",
        Rule => "长期约束",
        _ => "事实笔记",
    };

    public static string GetShortLabel(string? category) => Normalize(category) switch
    {
        Preference => "偏好",
        Profile => "背景",
        Project => "项目",
        Rule => "约束",
        _ => "笔记",
    };
}

public sealed class UserMemory
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = MemoryCategories.Fact;

    [JsonPropertyName("keywords")]
    public string Keywords { get; set; } = string.Empty;

    [JsonPropertyName("isPinned")]
    public bool IsPinned { get; set; }

    [JsonPropertyName("isEnabled")]
    public bool IsEnabled { get; set; } = true;

    [JsonPropertyName("sourceSessionId")]
    public string? SourceSessionId { get; set; }

    [JsonPropertyName("useCount")]
    public int UseCount { get; set; }

    [JsonPropertyName("lastUsedAtUtc")]
    public long? LastUsedAtUtc { get; set; }

    [JsonPropertyName("createdAtUtc")]
    public long CreatedAtUtc { get; set; }

    [JsonPropertyName("updatedAtUtc")]
    public long UpdatedAtUtc { get; set; }

    public IReadOnlyList<string> GetKeywordList()
    {
        if (string.IsNullOrWhiteSpace(Keywords))
        {
            return [];
        }

        return Keywords
            .Split([',', '，', ';', '；', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string DeriveShortTitle(string rawText, int maxLen = 24)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return "未命名记忆";
        }

        var singleLine = rawText.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        var separators = new[] { '。', '；', ';', '！', '!', '：', ':' };
        var cutIdx = singleLine.IndexOfAny(separators);
        if (cutIdx is >= 3 and <= 24)
        {
            return singleLine[..cutIdx].Trim();
        }

        return singleLine.Length <= maxLen ? singleLine : singleLine[..(maxLen - 1)] + "…";
    }
}

public sealed record MemorySummaryCounts(
    int Total,
    int Enabled,
    int Pinned);

public sealed class MemoryBackupPayload
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("exportedAtUtc")]
    public long ExportedAtUtc { get; set; }

    [JsonPropertyName("memories")]
    public List<UserMemory> Memories { get; set; } = [];
}

public sealed class ExtractedMemoryDto
{
    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("content")]
    public string? Content { get; set; }

    [JsonPropertyName("category")]
    public string? Category { get; set; }

    [JsonPropertyName("keywords")]
    public string? Keywords { get; set; }
}
