using System.Globalization;
using System.Text.Json.Serialization;
using ExtensionQuickAsk.Core.Catalog;

namespace ExtensionQuickAsk.Core.Models;

/// <summary>
/// Persisted per-model user overrides and optional remote API metadata.
/// Nullable override properties mean "null = follow smart default (Remote API > Catalog > Inference > Fallback)".
/// </summary>
public sealed class AiModelInfo
{
    public const int CurrentOverrideSchemaVersion = 2;

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    // --- User Overrides (null = follow smart default) ---
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }

    [JsonPropertyName("contextWindowTokens")]
    public int? ContextWindowTokens { get; set; }

    [JsonPropertyName("maxOutputTokens")]
    public int? MaxOutputTokens { get; set; }

    [JsonPropertyName("supportsVision")]
    public bool? SupportsVision { get; set; }

    [JsonPropertyName("supportsReasoning")]
    public bool? SupportsReasoning { get; set; }

    [JsonPropertyName("supportsToolCalling")]
    public bool? SupportsToolCalling { get; set; }

    [JsonPropertyName("reasoningEffort")]
    public string? ReasoningEffort { get; set; }

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("enabled")]
    public bool? Enabled { get; set; }

    [JsonPropertyName("inputPricePerMillionUsd")]
    public double? InputPricePerMillionUsd { get; set; }

    [JsonPropertyName("outputPricePerMillionUsd")]
    public double? OutputPricePerMillionUsd { get; set; }

    [JsonPropertyName("cachedInputPricePerMillionUsd")]
    public double? CachedInputPricePerMillionUsd { get; set; }

    // --- Origin & Provenance ---
    [JsonPropertyName("isUserAdded")]
    public bool IsUserAdded { get; set; }

    [JsonPropertyName("isFromRemoteApi")]
    public bool IsFromRemoteApi { get; set; }

    // --- Remote API Metadata (Priority #2: below User Override, above Catalog) ---
    [JsonPropertyName("apiDisplayName")]
    public string? ApiDisplayName { get; set; }

    [JsonPropertyName("apiContextWindowTokens")]
    public int? ApiContextWindowTokens { get; set; }

    [JsonPropertyName("apiMaxOutputTokens")]
    public int? ApiMaxOutputTokens { get; set; }

    [JsonPropertyName("apiSupportsVision")]
    public bool? ApiSupportsVision { get; set; }

    [JsonPropertyName("apiSupportsReasoning")]
    public bool? ApiSupportsReasoning { get; set; }

    [JsonPropertyName("apiSupportsToolCalling")]
    public bool? ApiSupportsToolCalling { get; set; }

    [JsonPropertyName("overrideSchemaVersion")]
    public int OverrideSchemaVersion { get; set; }

    public bool HasAnyUserOverride() =>
        !string.IsNullOrWhiteSpace(DisplayName) ||
        ContextWindowTokens.HasValue ||
        MaxOutputTokens.HasValue ||
        SupportsVision.HasValue ||
        SupportsReasoning.HasValue ||
        SupportsToolCalling.HasValue ||
        !string.IsNullOrWhiteSpace(ReasoningEffort) ||
        Temperature.HasValue ||
        InputPricePerMillionUsd.HasValue ||
        OutputPricePerMillionUsd.HasValue ||
        CachedInputPricePerMillionUsd.HasValue;

    public void ClearUserOverrides()
    {
        DisplayName = null;
        ContextWindowTokens = null;
        MaxOutputTokens = null;
        SupportsVision = null;
        SupportsReasoning = null;
        SupportsToolCalling = null;
        ReasoningEffort = null;
        Temperature = null;
        InputPricePerMillionUsd = null;
        OutputPricePerMillionUsd = null;
        CachedInputPricePerMillionUsd = null;
        OverrideSchemaVersion = CurrentOverrideSchemaVersion;
    }

    public string FormatContextBadge()
    {
        var tokens = ContextWindowTokens
            ?? ApiContextWindowTokens
            ?? ModelCatalogService.Default.ResolveModel(null, Id).ContextWindowTokens.Value;
        return FormatTokensBadge(tokens);
    }

    public static string FormatTokensBadge(int tokens)
    {
        if (tokens <= 0)
        {
            return string.Empty;
        }

        if (tokens >= 1_000_000)
        {
            var millions = tokens / 1_000_000.0;
            if (Math.Abs(millions - Math.Round(millions)) < 0.055)
            {
                return $"{(int)Math.Round(millions)}M";
            }

            return $"{millions.ToString("0.#", CultureInfo.InvariantCulture)}M";
        }

        if (tokens >= 4096 && tokens % 1024 == 0)
        {
            return $"{tokens / 1024}K";
        }

        var k = (int)Math.Round(tokens / 1000.0);
        return $"{Math.Max(1, k)}K";
    }

    /// <summary>
    /// Creates an override-only <see cref="AiModelInfo"/> record carrying optional remote API metadata.
    /// Actual effective defaults are resolved dynamically through <see cref="IModelCatalogService"/>.
    /// </summary>
    public static AiModelInfo InferMetadata(
        string modelId,
        int? apiContextTokens = null,
        bool? apiVision = null,
        bool? apiReasoning = null,
        int? apiMaxOutputTokens = null,
        string? apiDisplayName = null,
        bool? apiToolCalling = null,
        bool isFromRemoteApi = false,
        bool isUserAdded = false)
    {
        var id = modelId.Trim();
        return new AiModelInfo
        {
            Id = id,
            Enabled = true,
            IsFromRemoteApi = isFromRemoteApi || apiContextTokens.HasValue || apiVision.HasValue || apiReasoning.HasValue || apiMaxOutputTokens.HasValue,
            IsUserAdded = isUserAdded,
            ApiDisplayName = string.IsNullOrWhiteSpace(apiDisplayName) ? null : apiDisplayName.Trim(),
            ApiContextWindowTokens = apiContextTokens is > 0 ? apiContextTokens : null,
            ApiMaxOutputTokens = apiMaxOutputTokens is > 0 ? apiMaxOutputTokens : null,
            ApiSupportsVision = apiVision,
            ApiSupportsReasoning = apiReasoning,
            ApiSupportsToolCalling = apiToolCalling,
            OverrideSchemaVersion = CurrentOverrideSchemaVersion,
        };
    }

    public static int ParseContextWindowText(string? text, int fallback = 128_000) =>
        ParseNullableTokenCount(text, treatSmallIntAsK: true) ?? fallback;

    public static int? ParseNullableTokenCount(string? text, bool treatSmallIntAsK = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim().ToUpperInvariant().Replace(",", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal);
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
            return treatSmallIntAsK && raw < 4096 ? raw * 1000 : raw;
        }

        return null;
    }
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
