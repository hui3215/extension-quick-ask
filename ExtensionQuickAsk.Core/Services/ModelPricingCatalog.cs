using System.Globalization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ModelPricing(
    double InputPricePerMillionUsd,
    double OutputPricePerMillionUsd,
    double? CachedInputPricePerMillionUsd,
    bool IsCustom);

public static class ModelPricingCatalog
{
    private static readonly (string Pattern, double Input, double Output, double CachedInput)[] BuiltInReferencePrices =
    [
        // OpenAI
        ("gpt-4.1-nano", 0.10, 0.40, 0.025),
        ("gpt-4.1-mini", 0.40, 1.60, 0.10),
        ("gpt-4.1", 2.00, 8.00, 0.50),
        ("gpt-4o-mini", 0.15, 0.60, 0.075),
        ("gpt-4o", 2.50, 10.00, 1.25),
        ("o4-mini", 1.10, 4.40, 0.275),
        ("o3-mini", 1.10, 4.40, 0.55),
        ("o3", 2.00, 8.00, 0.50),

        // Anthropic
        ("claude-opus-4", 15.00, 75.00, 1.50),
        ("claude-sonnet-4", 3.00, 15.00, 0.30),
        ("claude-3-7-sonnet", 3.00, 15.00, 0.30),
        ("claude-3-5-sonnet", 3.00, 15.00, 0.30),
        ("claude-3-5-haiku", 0.80, 4.00, 0.08),

        // DeepSeek
        ("deepseek-reasoner", 0.55, 2.19, 0.14),
        ("deepseek-chat", 0.27, 1.10, 0.07),
        ("deepseek-v3", 0.27, 1.10, 0.07),
        ("deepseek-r1", 0.55, 2.19, 0.14),

        // Google Gemini
        ("gemini-2.5-pro", 1.25, 10.00, 0.31),
        ("gemini-2.5-flash", 0.15, 0.60, 0.0375),
        ("gemini-2.0-flash", 0.10, 0.40, 0.025),

        // Zhipu GLM (reference USD equivalent)
        ("glm-4.5-flash", 0.00, 0.00, 0.00),
        ("glm-4-flash", 0.00, 0.00, 0.00),
        ("glm-z1-flash", 0.00, 0.00, 0.00),
        ("glm-4.5", 0.60, 2.20, 0.15),
        ("glm-4-plus", 0.70, 0.70, 0.18),
    ];

    public static ModelPricing? TryResolvePricing(ProviderConfig? provider, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return null;
        }

        var trimmed = modelId.Trim();
        if (provider is not null)
        {
            var customModel = provider.GetEffectiveModels()
                .FirstOrDefault(m => string.Equals(m.Id, trimmed, StringComparison.OrdinalIgnoreCase));
            if (customModel is not null &&
                (customModel.InputPricePerMillionUsd.HasValue || customModel.OutputPricePerMillionUsd.HasValue))
            {
                var input = Math.Max(0.0, customModel.InputPricePerMillionUsd ?? 0.0);
                var output = Math.Max(0.0, customModel.OutputPricePerMillionUsd ?? 0.0);
                var cached = customModel.CachedInputPricePerMillionUsd.HasValue
                    ? Math.Max(0.0, customModel.CachedInputPricePerMillionUsd.Value)
                    : (double?)null;
                return new ModelPricing(input, output, cached, IsCustom: true);
            }

            if (IsLocalProvider(provider))
            {
                return null;
            }
        }

        var normalized = trimmed.ToLowerInvariant();
        var slashIdx = normalized.LastIndexOf('/');
        if (slashIdx >= 0 && slashIdx + 1 < normalized.Length)
        {
            normalized = normalized[(slashIdx + 1)..];
        }

        foreach (var (pattern, input, output, cached) in BuiltInReferencePrices)
        {
            if (normalized.Contains(pattern, StringComparison.Ordinal))
            {
                return new ModelPricing(input, output, cached, IsCustom: false);
            }
        }

        return null;
    }

    public static double? EstimateCostUsd(
        ProviderConfig? provider,
        string? modelId,
        int inputTokens,
        int outputTokens,
        int cachedTokens)
    {
        var pricing = TryResolvePricing(provider, modelId);
        if (pricing is null)
        {
            return null;
        }

        var safeInput = Math.Max(0, inputTokens);
        var safeOutput = Math.Max(0, outputTokens);
        var safeCached = Math.Max(0, cachedTokens);
        var cachedRate = pricing.CachedInputPricePerMillionUsd ?? pricing.InputPricePerMillionUsd;

        var isAnthropic = provider is not null &&
                          string.Equals(ProviderProtocols.Normalize(provider.Protocol, provider.ProviderId), ProviderProtocols.Anthropic, StringComparison.Ordinal);

        double cost;
        if (isAnthropic)
        {
            // Anthropic reports non-cached input_tokens separately from cache_read_input_tokens
            cost = ((safeInput * pricing.InputPricePerMillionUsd)
                    + (safeCached * cachedRate)
                    + (safeOutput * pricing.OutputPricePerMillionUsd)) / 1_000_000.0;
        }
        else
        {
            // OpenAI / DeepSeek / Gemini prompt_tokens include cached_tokens
            var effectiveCached = Math.Min(safeCached, safeInput);
            var uncachedInput = safeInput - effectiveCached;
            cost = ((uncachedInput * pricing.InputPricePerMillionUsd)
                    + (effectiveCached * cachedRate)
                    + (safeOutput * pricing.OutputPricePerMillionUsd)) / 1_000_000.0;
        }

        return Math.Round(cost, 6);
    }

    public static double? ParseNullablePrice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw.Trim().TrimStart('$');
        if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            !double.IsNaN(parsed) &&
            !double.IsInfinity(parsed) &&
            parsed >= 0.0)
        {
            return parsed;
        }

        return null;
    }

    private static bool IsLocalProvider(ProviderConfig provider)
    {
        if (string.IsNullOrWhiteSpace(provider.BaseUrl) ||
            !Uri.TryCreate(provider.BaseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }
}
