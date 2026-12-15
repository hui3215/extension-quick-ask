using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Catalog;

public interface IModelCatalogService
{
    event Action<ModelCatalogDocument>? CatalogUpdated;

    ModelCatalogDocument CurrentCatalog { get; }

    CatalogLoadSource CurrentSource { get; }

    ModelCatalogCacheMeta? CurrentCacheMeta { get; }

    string? LastRefreshError { get; }

    bool IsCacheExpired();

    void EnsureFreshInBackground();

    Task<CatalogRefreshResult> RefreshAsync(bool force = false, CancellationToken cancellationToken = default);

    CatalogProviderEntry? GetBuiltInProvider(string? providerId);

    IReadOnlyList<CustomProviderPreset> GetCustomPresets();

    CatalogModelEntry? FindModelEntry(string? providerId, string? modelId);

    ResolvedModelConfig ResolveModel(
        ProviderConfig? provider,
        string modelId,
        GlobalChatSettings? globalSettings = null);

    IReadOnlyList<ResolvedModelConfig> ResolveProviderModels(
        ProviderConfig provider,
        GlobalChatSettings? globalSettings = null,
        bool includeUnenabledCatalogModels = true);

    int EstimateDefaultMaxOutputTokens(int contextWindowTokens, string? providerId);

    int ClampMaxOutputTokens(int desiredMaxOutputTokens, int estimatedInputTokens, int contextWindowTokens);
}
