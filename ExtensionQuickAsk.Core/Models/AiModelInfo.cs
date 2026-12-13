using System.Globalization;
using System.Text.Json.Serialization;

namespace ExtensionQuickAsk.Core.Models;

public sealed class AiModelInfo
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("contextWindowTokens")]
    public int ContextWindowTokens { get; set; } = 128_000;

    [JsonPropertyName("supportsVision")]
    public bool SupportsVision { get; set; }

    [JsonPropertyName("supportsReasoning")]
    public bool SupportsReasoning { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("inputPricePerMillionUsd")]
    public double? InputPricePerMillionUsd { get; set; }

    [JsonPropertyName("outputPricePerMillionUsd")]
    public double? OutputPricePerMillionUsd { get; set; }

    [JsonPropertyName("cachedInputPricePerMillionUsd")]
    public double? CachedInputPricePerMillionUsd { get; set; }

    public string FormatContextBadge()
    {
        if (ContextWindowTokens <= 0)
        {
            return string.Empty;
        }

        if (ContextWindowTokens >= 1_000_000)
        {
            var millions = ContextWindowTokens / 1_000_000.0;
            return millions % 1 == 0
                ? $"{(int)millions}M"
                : $"{millions.ToString("0.#", CultureInfo.InvariantCulture)}M";
        }

        var k = (int)Math.Round(ContextWindowTokens / 1000.0);
        return $"{Math.Max(1, k)}K";
    }

    public static AiModelInfo InferMetadata(string modelId, int? apiContextTokens = null, bool? apiVision = null, bool? apiReasoning = null)
    {
        var id = modelId.Trim();
        var lower = id.ToLowerInvariant();

        var context = apiContextTokens is > 0
            ? apiContextTokens.Value
            : InferContextWindow(lower);

        var vision = apiVision ?? InferSupportsVision(lower);
        var reasoning = apiReasoning ?? InferSupportsReasoning(lower);

        return new AiModelInfo
        {
            Id = id,
            ContextWindowTokens = context,
            SupportsVision = vision,
            SupportsReasoning = reasoning,
            Enabled = true,
        };
    }

    public static int ParseContextWindowText(string? text, int fallback = 128_000)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        var trimmed = text.Trim().ToUpperInvariant().Replace(",", string.Empty, StringComparison.Ordinal);
        if (trimmed.EndsWith('M') &&
            double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m > 0)
        {
            return (int)Math.Round(m * 1_000_000);
        }

        if (trimmed.EndsWith('K') &&
            double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var k) && k > 0)
        {
            return (int)Math.Round(k * 1000);
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw) && raw > 0)
        {
            return raw < 4096 ? raw * 1000 : raw;
        }

        return fallback;
    }

    private static int InferContextWindow(string lower)
    {
        if (lower.Contains("gemini-2.5", StringComparison.Ordinal) ||
            lower.Contains("gemini-2.0", StringComparison.Ordinal) ||
            lower.Contains("gemini-1.5", StringComparison.Ordinal) ||
            lower.Contains("gpt-4.1", StringComparison.Ordinal))
        {
            return 1_000_000;
        }

        if (lower.Contains("glm-5", StringComparison.Ordinal))
        {
            return 200_000;
        }

        if (lower.Contains("claude", StringComparison.Ordinal) ||
            lower.Contains("o3", StringComparison.Ordinal) ||
            lower.Contains("o4", StringComparison.Ordinal))
        {
            return 200_000;
        }

        if (lower.Contains("deepseek", StringComparison.Ordinal))
        {
            return 64_000;
        }

        return 128_000;
    }

    private static bool InferSupportsVision(string lower) =>
        lower.Contains("gpt-4o", StringComparison.Ordinal) ||
        lower.Contains("gpt-4.1", StringComparison.Ordinal) ||
        lower.Contains("gpt-5", StringComparison.Ordinal) ||
        lower.Contains("o4", StringComparison.Ordinal) ||
        lower.Contains("claude-3", StringComparison.Ordinal) ||
        lower.Contains("claude-4", StringComparison.Ordinal) ||
        lower.Contains("claude-sonnet-4", StringComparison.Ordinal) ||
        lower.Contains("claude-opus-4", StringComparison.Ordinal) ||
        lower.Contains("gemini", StringComparison.Ordinal) ||
        lower.Contains("glm-4v", StringComparison.Ordinal) ||
        lower.Contains("glm-4.5v", StringComparison.Ordinal) ||
        lower.Contains("glm-5", StringComparison.Ordinal) ||
        lower.Contains("vision", StringComparison.Ordinal) ||
        lower.Contains("-vl", StringComparison.Ordinal);

    private static bool InferSupportsReasoning(string lower) =>
        lower.Contains("reasoner", StringComparison.Ordinal) ||
        lower.Contains("-r1", StringComparison.Ordinal) ||
        lower.StartsWith("o1", StringComparison.Ordinal) ||
        lower.StartsWith("o3", StringComparison.Ordinal) ||
        lower.StartsWith("o4", StringComparison.Ordinal) ||
        lower.Contains("glm-z1", StringComparison.Ordinal) ||
        lower.Contains("glm-4.5", StringComparison.Ordinal) ||
        lower.Contains("glm-5", StringComparison.Ordinal) ||
        lower.Contains("gemini-2.5", StringComparison.Ordinal) ||
        lower.Contains("claude-3-7", StringComparison.Ordinal) ||
        lower.Contains("claude-sonnet-4", StringComparison.Ordinal) ||
        lower.Contains("claude-opus-4", StringComparison.Ordinal);
}

public sealed record ChatAttachment(
    string FileName,
    string MimeType,
    bool IsImage,
    string? Base64Data = null,
    string? TextContent = null,
    long SizeBytes = 0);

public sealed record ModelFetchResult(
    bool Success,
    IReadOnlyList<AiModelInfo> Models,
    string Message);
