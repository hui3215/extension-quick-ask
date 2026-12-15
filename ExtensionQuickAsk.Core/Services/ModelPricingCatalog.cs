using System.Globalization;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ModelPricing(
    double InputPricePerMillionUsd,
    double OutputPricePerMillionUsd,
    double? CachedInputPricePerMillionUsd,
    bool IsCustom);

public static class ModelPricingCatalog
{
    public static ModelPricing? TryResolvePricing(
        ProviderConfig? provider,
        string? modelId,
        IModelCatalogService? catalogService = null)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return null;
        }

        var svc = catalogService ?? ModelCatalogService.Default;
        var resolved = svc.ResolveModel(provider, modelId.Trim());
        return resolved.Pricing.Value;
    }

    public static double? EstimateCostUsd(
        ProviderConfig? provider,
        string? modelId,
        int inputTokens,
        int outputTokens,
        int cachedTokens,
        IModelCatalogService? catalogService = null)
    {
        var pricing = TryResolvePricing(provider, modelId, catalogService);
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
}
