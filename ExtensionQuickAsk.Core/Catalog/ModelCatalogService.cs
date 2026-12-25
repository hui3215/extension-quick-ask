using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Catalog;

public sealed class ModelCatalogService : IModelCatalogService, IDisposable
{
    public const string DefaultPrimaryUrl =
        "https://raw.githubusercontent.com/hui3215/extension-quick-ask/main/catalog/models.yaml";

    public const string DefaultMirrorUrl =
        "https://cdn.jsdelivr.net/gh/hui3215/extension-quick-ask@main/catalog/models.yaml";

    public const int MaxResponseBytes = CatalogYamlParser.MaxInputBytes;
    public const int GlobalFallbackContextWindow = 128_000;
    public const int GlobalFallbackMaxOutputCap = 16_384;
    public const double DefaultMaxOutputContextRatio = 0.25;

    private static readonly TimeSpan DefaultTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(5);

    private static IModelCatalogService _defaultInstance = new ModelCatalogService();

    private readonly string? _cacheDirectory;
    private readonly Func<HttpClient>? _httpClientFactory;
    private readonly Version _currentAppVersion;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _requestTimeout;
    private readonly string _primaryUrl;
    private readonly string _mirrorUrl;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly ModelCatalogDocument _embeddedSnapshot;

    private volatile CatalogSnapshotState _state;
    private string? _lastRefreshError;
    private int _backgroundRefreshInFlight;
    private bool _disposed;

    private sealed record CatalogSnapshotState(
        ModelCatalogDocument Document,
        CatalogLoadSource Source,
        ModelCatalogCacheMeta? CacheMeta);

    public ModelCatalogService(
        string? cacheDirectory = null,
        Func<HttpClient>? httpClientFactory = null,
        Version? currentAppVersion = null,
        TimeSpan? ttl = null,
        TimeSpan? requestTimeout = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        string? primaryUrl = null,
        string? mirrorUrl = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory) ? null : cacheDirectory;
        _httpClientFactory = httpClientFactory;
        _currentAppVersion = ModelCatalogYamlLoader.NormalizeVersion(
            currentAppVersion ?? typeof(ModelCatalogService).Assembly.GetName().Version ?? new Version(0, 2, 0, 0));
        _ttl = ttl ?? DefaultTtl;
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _primaryUrl = string.IsNullOrWhiteSpace(primaryUrl) ? DefaultPrimaryUrl : primaryUrl.Trim();
        _mirrorUrl = string.IsNullOrWhiteSpace(mirrorUrl) ? DefaultMirrorUrl : mirrorUrl.Trim();

        _embeddedSnapshot = ModelCatalogYamlLoader.LoadEmbeddedSnapshot();
        _state = LoadInitialSnapshot();
    }

    public static IModelCatalogService Default => Volatile.Read(ref _defaultInstance);

    public static void SetDefault(IModelCatalogService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        Volatile.Write(ref _defaultInstance, service);
    }

    public event Action<ModelCatalogDocument>? CatalogUpdated;

    public ModelCatalogDocument CurrentCatalog => _state.Document;

    public CatalogLoadSource CurrentSource => _state.Source;

    public ModelCatalogCacheMeta? CurrentCacheMeta => _state.CacheMeta;

    public string? LastRefreshError => Volatile.Read(ref _lastRefreshError);

    public bool IsCacheExpired()
    {
        var meta = _state.CacheMeta;
        if (meta is null || meta.FetchedAtUtc == default)
        {
            return true;
        }

        return _utcNowProvider() - meta.FetchedAtUtc >= _ttl;
    }

    public void EnsureFreshInBackground()
    {
        if (_disposed || !IsCacheExpired())
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _backgroundRefreshInFlight, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshAsync(force: false, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogWarning($"Background catalog refresh failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _backgroundRefreshInFlight, 0);
            }
        });
    }

    public async Task<CatalogRefreshResult> RefreshAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            var snap = _state;
            return new CatalogRefreshResult(false, false, false, snap.Document.CatalogVersion, snap.Source, CoreStrings.CatalogServiceDisposed);
        }

        if (!force && !IsCacheExpired())
        {
            var snap = _state;
            return new CatalogRefreshResult(
                Success: true,
                Updated: false,
                NotModified: true,
                CatalogVersion: snap.Document.CatalogVersion,
                Source: snap.Source,
                Message: CoreStrings.CatalogCacheHit(snap.Document.CatalogVersion));
        }

        await _refreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && !IsCacheExpired())
            {
                var snap = _state;
                return new CatalogRefreshResult(
                    Success: true,
                    Updated: false,
                    NotModified: true,
                    CatalogVersion: snap.Document.CatalogVersion,
                    Source: snap.Source,
                    Message: CoreStrings.CatalogCacheHit(snap.Document.CatalogVersion));
            }

            var currentMeta = _state.CacheMeta;
            var endpoints = new (string Url, CatalogLoadSource Source)[]
            {
                (_primaryUrl, CatalogLoadSource.RemotePrimary),
                (_mirrorUrl, CatalogLoadSource.RemoteMirror),
            };

            string? lastError = null;
            foreach (var (url, source) in endpoints)
            {
                if (string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                var attempt = await TryFetchEndpointAsync(url, source, currentMeta, cancellationToken).ConfigureAwait(false);
                if (attempt.Outcome == FetchOutcome.NotModified)
                {
                    var now = _utcNowProvider();
                    var updatedMeta = new ModelCatalogCacheMeta
                    {
                        ETag = attempt.ETag ?? currentMeta?.ETag,
                        LastModified = attempt.LastModified ?? currentMeta?.LastModified,
                        FetchedAtUtc = now,
                        CatalogVersion = _state.Document.CatalogVersion,
                        SourceUrl = url,
                    };
                    TrySaveCacheMeta(updatedMeta);
                    _state = _state with { CacheMeta = updatedMeta };
                    Volatile.Write(ref _lastRefreshError, null);
                    return new CatalogRefreshResult(
                        Success: true,
                        Updated: false,
                        NotModified: true,
                        CatalogVersion: _state.Document.CatalogVersion,
                        Source: _state.Source,
                        Message: CoreStrings.CatalogUpToDate(_state.Document.CatalogVersion));
                }

                if (attempt.Outcome == FetchOutcome.Updated && attempt.Document is not null && attempt.RawYaml is not null)
                {
                    var now = _utcNowProvider();
                    var newMeta = new ModelCatalogCacheMeta
                    {
                        ETag = attempt.ETag,
                        LastModified = attempt.LastModified,
                        FetchedAtUtc = now,
                        CatalogVersion = attempt.Document.CatalogVersion,
                        SourceUrl = url,
                    };
                    TrySaveCacheFiles(attempt.RawYaml, newMeta);
                    _state = new CatalogSnapshotState(attempt.Document, source, newMeta);
                    Volatile.Write(ref _lastRefreshError, null);
                    try
                    {
                        CatalogUpdated?.Invoke(attempt.Document);
                    }
                    catch (Exception ex)
                    {
                        LogWarning($"CatalogUpdated handler threw: {ex.Message}");
                    }

                    return new CatalogRefreshResult(
                        Success: true,
                        Updated: true,
                        NotModified: false,
                        CatalogVersion: attempt.Document.CatalogVersion,
                        Source: source,
                        Message: CoreStrings.CatalogUpdatedTo(attempt.Document.CatalogVersion));
                }

                lastError = attempt.Error;
                LogWarning($"Catalog fetch from '{url}' failed: {lastError}");
            }

            Volatile.Write(ref _lastRefreshError, lastError);
            var fallback = _state;
            return new CatalogRefreshResult(
                Success: false,
                Updated: false,
                NotModified: false,
                CatalogVersion: fallback.Document.CatalogVersion,
                Source: fallback.Source,
                Message: CoreStrings.CatalogRefreshFailedFallback(fallback.Source, fallback.Document.CatalogVersion));
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public CatalogProviderEntry? GetBuiltInProvider(string? providerId) =>
        CurrentCatalog.FindProvider(providerId);

    public IReadOnlyList<CustomProviderPreset> GetCustomPresets()
    {
        var entries = CurrentCatalog.CustomPresets;
        var list = new List<CustomProviderPreset>(entries.Count);
        foreach (var e in entries)
        {
            list.Add(new CustomProviderPreset(
                PresetId: e.PresetId,
                DisplayName: CoreStrings.LocalizeCustomPresetDisplayName(e.PresetId, e.DisplayName),
                Subtitle: CoreStrings.LocalizeCustomPresetSubtitle(e.PresetId, e.Subtitle),
                Protocol: e.Protocol,
                BaseUrl: e.DefaultBaseUrl,
                DefaultModel: e.DefaultModel,
                Alias: e.Alias,
                RequiresApiKey: e.RequiresApiKey,
                DefaultHeaders: e.DefaultHeaders,
                RecommendedModels: e.RecommendedModels));
        }

        return list;
    }

    public CatalogModelEntry? FindModelEntry(string? providerId, string? modelId) =>
        CurrentCatalog.FindModel(providerId, modelId);

    public ResolvedModelConfig ResolveModel(
        ProviderConfig? provider,
        string modelId,
        GlobalChatSettings? globalSettings = null)
    {
        var snapshot = _state;
        var catalog = snapshot.Document;
        var trimmedId = modelId?.Trim() ?? string.Empty;
        var providerId = provider?.ProviderId?.Trim() ?? string.Empty;
        var providerEntry = catalog.FindProvider(providerId);
        var catalogEntry = catalog.FindModel(providerId, trimmedId);
        var isBuiltInForProvider = catalog.IsCatalogModelForProvider(providerId, trimmedId);

        var userOverride = provider?.Models.FirstOrDefault(m =>
            string.Equals(m.Id?.Trim(), trimmedId, StringComparison.OrdinalIgnoreCase));

        var inferred = EvaluateInferenceRules(catalog, providerId, trimmedId);

        // 1. DisplayName
        var smartDisplayName = ResolveSmartDisplayName(trimmedId, userOverride, catalogEntry);
        var effectiveDisplayName = !string.IsNullOrWhiteSpace(userOverride?.DisplayName)
            ? new ResolvedValue<string>(userOverride.DisplayName.Trim(), ModelValueSource.UserOverride)
            : smartDisplayName;

        // 2. ContextWindowTokens
        var smartContext = ResolveSmartContext(userOverride, catalogEntry, inferred);
        var effectiveContext = userOverride?.ContextWindowTokens is > 0
            ? new ResolvedValue<int>(userOverride.ContextWindowTokens.Value, ModelValueSource.UserOverride)
            : smartContext;

        // 3. MaxOutputTokens (depends on effective context if estimated)
        var smartMaxOutput = ResolveSmartMaxOutput(userOverride, catalogEntry, inferred, effectiveContext.Value, providerEntry?.DefaultMaxOutputTokensCap);
        var effectiveMaxOutput = userOverride?.MaxOutputTokens is > 0
            ? new ResolvedValue<int>(userOverride.MaxOutputTokens.Value, ModelValueSource.UserOverride)
            : smartMaxOutput;

        // 4. Capabilities: Vision, Reasoning, ToolCalling
        var smartVision = ResolveSmartBool(userOverride?.ApiSupportsVision, catalogEntry?.Capabilities.Vision, inferred.Vision, fallback: false);
        var effectiveVision = userOverride?.SupportsVision.HasValue == true
            ? new ResolvedValue<bool>(userOverride.SupportsVision.Value, ModelValueSource.UserOverride)
            : smartVision;

        var smartReasoning = ResolveSmartBool(userOverride?.ApiSupportsReasoning, catalogEntry?.Capabilities.Reasoning, inferred.Reasoning, fallback: false);
        var effectiveReasoning = userOverride?.SupportsReasoning.HasValue == true
            ? new ResolvedValue<bool>(userOverride.SupportsReasoning.Value, ModelValueSource.UserOverride)
            : smartReasoning;

        var smartToolCalling = ResolveSmartBool(userOverride?.ApiSupportsToolCalling, catalogEntry?.Capabilities.ToolCalling, inferred.ToolCalling, fallback: true);
        var effectiveToolCalling = userOverride?.SupportsToolCalling.HasValue == true
            ? new ResolvedValue<bool>(userOverride.SupportsToolCalling.Value, ModelValueSource.UserOverride)
            : smartToolCalling;

        // 5. Reasoning levels, strategy, and effort
        var reasoningConfig = catalogEntry?.Reasoning ?? inferred.ReasoningConfig;
        IReadOnlyList<string> supportedLevels;
        ReasoningMappingStrategy strategy;
        IReadOnlyDictionary<string, int>? budgetTokens = reasoningConfig?.BudgetTokens;

        if (effectiveReasoning.Value)
        {
            if (reasoningConfig is not null && reasoningConfig.Levels.Count > 0)
            {
                supportedLevels = reasoningConfig.Levels;
                strategy = reasoningConfig.Strategy;
            }
            else
            {
                (supportedLevels, strategy) = GetProtocolFallbackReasoning(provider?.Protocol, providerId);
            }
        }
        else
        {
            supportedLevels = [];
            strategy = ReasoningMappingStrategy.None;
        }

        ResolvedValue<string?> smartReasoningEffort;
        if (!effectiveReasoning.Value)
        {
            smartReasoningEffort = new ResolvedValue<string?>(null, ModelValueSource.GlobalFallback);
        }
        else if (catalogEntry?.Reasoning is not null)
        {
            smartReasoningEffort = new ResolvedValue<string?>(catalogEntry.Reasoning.DefaultLevel, ModelValueSource.Catalog);
        }
        else if (inferred.ReasoningConfig is not null)
        {
            smartReasoningEffort = new ResolvedValue<string?>(inferred.ReasoningConfig.DefaultLevel, ModelValueSource.InferenceRule);
        }
        else
        {
            smartReasoningEffort = new ResolvedValue<string?>("medium", ModelValueSource.GlobalFallback);
        }

        var normalizedUserEffort = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(userOverride?.ReasoningEffort);
        ResolvedValue<string?> effectiveReasoningEffort;
        if (!effectiveReasoning.Value)
        {
            effectiveReasoningEffort = new ResolvedValue<string?>(null, ModelValueSource.GlobalFallback);
        }
        else if (normalizedUserEffort is not null)
        {
            effectiveReasoningEffort = new ResolvedValue<string?>(normalizedUserEffort, ModelValueSource.UserOverride);
        }
        else
        {
            effectiveReasoningEffort = smartReasoningEffort;
        }

        // 6. SupportsTemperature & Temperature
        var supportsTemp = ResolveSupportsTemperature(catalogEntry, inferred, effectiveReasoning.Value, strategy);
        var globalTemp = (globalSettings ?? GlobalChatSettings.Default).Temperature;
        var smartTemp = supportsTemp.Value
            ? new ResolvedValue<double?>(globalTemp, ModelValueSource.GlobalFallback)
            : new ResolvedValue<double?>(null, supportsTemp.Source);

        ResolvedValue<double?> effectiveTemp;
        if (!supportsTemp.Value)
        {
            effectiveTemp = new ResolvedValue<double?>(null, supportsTemp.Source);
        }
        else if (userOverride?.Temperature.HasValue == true)
        {
            effectiveTemp = new ResolvedValue<double?>(userOverride.Temperature.Value, ModelValueSource.UserOverride);
        }
        else
        {
            effectiveTemp = smartTemp;
        }

        // 7. Pricing
        var isLocal = provider is not null && IsLocalProvider(provider);
        ResolvedValue<ModelPricing?> smartPricing;
        if (isLocal)
        {
            smartPricing = new ResolvedValue<ModelPricing?>(null, ModelValueSource.GlobalFallback);
        }
        else if (catalogEntry?.Pricing is { } catPrice &&
                 (catPrice.Input.HasValue || catPrice.Output.HasValue))
        {
            smartPricing = new ResolvedValue<ModelPricing?>(
                new ModelPricing(
                    Math.Max(0.0, catPrice.Input ?? 0.0),
                    Math.Max(0.0, catPrice.Output ?? 0.0),
                    catPrice.CachedInput.HasValue ? Math.Max(0.0, catPrice.CachedInput.Value) : null,
                    IsCustom: false),
                ModelValueSource.Catalog);
        }
        else
        {
            smartPricing = new ResolvedValue<ModelPricing?>(null, ModelValueSource.GlobalFallback);
        }

        ResolvedValue<ModelPricing?> effectivePricing;
        if (userOverride is not null &&
            (userOverride.InputPricePerMillionUsd.HasValue || userOverride.OutputPricePerMillionUsd.HasValue))
        {
            effectivePricing = new ResolvedValue<ModelPricing?>(
                new ModelPricing(
                    Math.Max(0.0, userOverride.InputPricePerMillionUsd ?? 0.0),
                    Math.Max(0.0, userOverride.OutputPricePerMillionUsd ?? 0.0),
                    userOverride.CachedInputPricePerMillionUsd.HasValue
                        ? Math.Max(0.0, userOverride.CachedInputPricePerMillionUsd.Value)
                        : null,
                    IsCustom: true),
                ModelValueSource.UserOverride);
        }
        else
        {
            effectivePricing = smartPricing;
        }

        var isDefault = provider is not null &&
                        string.Equals(provider.DefaultModel?.Trim(), trimmedId, StringComparison.OrdinalIgnoreCase);

        var isRecommended = providerEntry is not null &&
                            providerEntry.RecommendedModels.Any(r => string.Equals(r, trimmedId, StringComparison.OrdinalIgnoreCase));

        bool isEnabled;
        if (userOverride?.Enabled.HasValue == true)
        {
            isEnabled = userOverride.Enabled.Value;
        }
        else if (isDefault)
        {
            isEnabled = true;
        }
        else if (userOverride is not null)
        {
            isEnabled = true;
        }
        else
        {
            // Newly introduced catalog models not yet present in user config appear as unenabled/recommended
            isEnabled = false;
        }

        var isUserAdded = userOverride?.IsUserAdded == true || (!isBuiltInForProvider && catalogEntry is null);
        var isFromRemoteApi = userOverride?.IsFromRemoteApi == true;
        var hasAnyOverride = userOverride is not null && userOverride.HasAnyUserOverride();

        return new ResolvedModelConfig(
            Id: trimmedId,
            ProviderId: providerId,
            DisplayName: effectiveDisplayName,
            SmartDefaultDisplayName: smartDisplayName,
            ContextWindowTokens: effectiveContext,
            SmartDefaultContextWindowTokens: smartContext,
            MaxOutputTokens: effectiveMaxOutput,
            SmartDefaultMaxOutputTokens: smartMaxOutput,
            SupportsVision: effectiveVision,
            SmartDefaultSupportsVision: smartVision,
            SupportsReasoning: effectiveReasoning,
            SmartDefaultSupportsReasoning: smartReasoning,
            SupportsToolCalling: effectiveToolCalling,
            SmartDefaultSupportsToolCalling: smartToolCalling,
            SupportsTemperature: supportsTemp,
            ReasoningEffort: effectiveReasoningEffort,
            SmartDefaultReasoningEffort: smartReasoningEffort,
            SupportedReasoningLevels: supportedLevels,
            ReasoningStrategy: strategy,
            ReasoningBudgetTokens: budgetTokens,
            Temperature: effectiveTemp,
            SmartDefaultTemperature: smartTemp,
            Pricing: effectivePricing,
            SmartDefaultPricing: smartPricing,
            IsEnabled: isEnabled,
            IsDefault: isDefault,
            IsBuiltInCatalogModel: isBuiltInForProvider,
            IsUserAdded: isUserAdded,
            IsFromRemoteApi: isFromRemoteApi,
            IsRecommended: isRecommended,
            IsDeprecated: catalogEntry?.Deprecated == true,
            DeprecatedNote: CoreStrings.LocalizeDeprecatedNote(catalogEntry?.DeprecatedNote),
            ReleasedAt: catalogEntry?.ReleasedAt,
            HasAnyUserOverride: hasAnyOverride,
            CatalogVersion: catalog.CatalogVersion,
            CatalogSource: snapshot.Source,
            UserOverride: userOverride);
    }

    public IReadOnlyList<ResolvedModelConfig> ResolveProviderModels(
        ProviderConfig provider,
        GlobalChatSettings? globalSettings = null,
        bool includeUnenabledCatalogModels = true)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderedIds = new List<string>();

        if (!string.IsNullOrWhiteSpace(provider.DefaultModel))
        {
            var defId = provider.DefaultModel.Trim();
            if (seen.Add(defId))
            {
                orderedIds.Add(defId);
            }
        }

        foreach (var model in provider.Models)
        {
            if (string.IsNullOrWhiteSpace(model.Id))
            {
                continue;
            }

            var id = model.Id.Trim();
            if (seen.Add(id))
            {
                orderedIds.Add(id);
            }
        }

        // Legacy PresetModels fallback if not yet migrated
        foreach (var preset in provider.PresetModels)
        {
            var id = preset?.Trim();
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
            {
                orderedIds.Add(id);
            }
        }

        if (includeUnenabledCatalogModels)
        {
            var providerCatalog = CurrentCatalog.FindProvider(provider.ProviderId);
            if (providerCatalog is not null)
            {
                foreach (var rec in providerCatalog.RecommendedModels)
                {
                    if (!string.IsNullOrWhiteSpace(rec) && seen.Add(rec.Trim()))
                    {
                        orderedIds.Add(rec.Trim());
                    }
                }

                foreach (var catModel in providerCatalog.Models)
                {
                    if (!string.IsNullOrWhiteSpace(catModel.Id) && seen.Add(catModel.Id.Trim()))
                    {
                        orderedIds.Add(catModel.Id.Trim());
                    }
                }
            }
        }

        var result = new List<ResolvedModelConfig>(orderedIds.Count);
        foreach (var id in orderedIds)
        {
            result.Add(ResolveModel(provider, id, globalSettings));
        }

        return result;
    }

    public int EstimateDefaultMaxOutputTokens(int contextWindowTokens, string? providerId)
    {
        var providerCap = CurrentCatalog.FindProvider(providerId)?.DefaultMaxOutputTokensCap ?? GlobalFallbackMaxOutputCap;
        return EstimateDefaultMaxOutputTokensCore(contextWindowTokens, providerCap);
    }

    public int ClampMaxOutputTokens(int desiredMaxOutputTokens, int estimatedInputTokens, int contextWindowTokens)
    {
        if (contextWindowTokens <= 0)
        {
            return Math.Max(256, desiredMaxOutputTokens);
        }

        var safeInput = Math.Max(0, estimatedInputTokens);
        var available = contextWindowTokens - safeInput;
        if (available <= 0)
        {
            return Math.Min(256, Math.Max(1, contextWindowTokens / 8));
        }

        var desired = desiredMaxOutputTokens > 0 ? desiredMaxOutputTokens : Math.Min(4096, available);
        return Math.Clamp(desired, 1, available);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshLock.Dispose();
    }

    private CatalogSnapshotState LoadInitialSnapshot()
    {
        if (!string.IsNullOrWhiteSpace(_cacheDirectory))
        {
            var yamlPath = Path.Combine(_cacheDirectory, "models.yaml");
            var metaPath = Path.Combine(_cacheDirectory, "meta.json");

            if (File.Exists(yamlPath))
            {
                try
                {
                    var cachedYaml = File.ReadAllText(yamlPath, Encoding.UTF8);
                    if (ModelCatalogYamlLoader.TryLoad(cachedYaml, _currentAppVersion, out var cachedDoc, out var error) &&
                        cachedDoc is not null)
                    {
                        var meta = TryLoadCacheMeta(metaPath);

                        // Prefer embedded snapshot if the app was upgraded with a strictly newer bundled catalog
                        if (ModelCatalogYamlLoader.CompareCatalogVersions(_embeddedSnapshot.CatalogVersion, cachedDoc.CatalogVersion) > 0)
                        {
                            LogWarning($"Embedded catalog (v{_embeddedSnapshot.CatalogVersion}) is newer than cached catalog (v{cachedDoc.CatalogVersion}); using embedded snapshot until next refresh.");
                            return new CatalogSnapshotState(_embeddedSnapshot, CatalogLoadSource.EmbeddedSnapshot, meta);
                        }

                        return new CatalogSnapshotState(cachedDoc, CatalogLoadSource.LocalCache, meta);
                    }

                    LogWarning($"Cached catalog is invalid or incompatible ({error}); falling back to embedded snapshot.");
                }
                catch (Exception ex)
                {
                    LogWarning($"Failed to read cached catalog: {ex.Message}; falling back to embedded snapshot.");
                }
            }
        }

        return new CatalogSnapshotState(_embeddedSnapshot, CatalogLoadSource.EmbeddedSnapshot, CacheMeta: null);
    }

    private enum FetchOutcome
    {
        Failed = 0,
        NotModified = 1,
        Updated = 2,
    }

    private sealed record FetchAttemptResult(
        FetchOutcome Outcome,
        ModelCatalogDocument? Document = null,
        string? RawYaml = null,
        string? ETag = null,
        string? LastModified = null,
        string? Error = null);

    private async Task<FetchAttemptResult> TryFetchEndpointAsync(
        string url,
        CatalogLoadSource source,
        ModelCatalogCacheMeta? currentMeta,
        CancellationToken cancellationToken)
    {
        HttpClient? ownedClient = null;
        HttpClient client;
        if (_httpClientFactory is not null)
        {
            client = _httpClientFactory();
        }
        else
        {
            ownedClient = new HttpClient
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            client = ownedClient;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_requestTimeout);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("ExtensionQuickAsk", _currentAppVersion.ToString(3)));

            // Send conditional headers when we already have a cached catalog on disk
            if (currentMeta is not null && _state.Source != CatalogLoadSource.EmbeddedSnapshot)
            {
                if (!string.IsNullOrWhiteSpace(currentMeta.ETag))
                {
                    request.Headers.TryAddWithoutValidation("If-None-Match", currentMeta.ETag);
                }

                if (!string.IsNullOrWhiteSpace(currentMeta.LastModified))
                {
                    request.Headers.TryAddWithoutValidation("If-Modified-Since", currentMeta.LastModified);
                }
            }

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            var etag = response.Headers.ETag?.ToString();
            var lastModified = response.Content.Headers.LastModified?.ToString("R");

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return new FetchAttemptResult(FetchOutcome.NotModified, ETag: etag, LastModified: lastModified);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new FetchAttemptResult(FetchOutcome.Failed, Error: $"HTTP {(int)response.StatusCode} ({response.StatusCode})");
            }

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                return new FetchAttemptResult(FetchOutcome.Failed, Error: $"Response Content-Length exceeds {MaxResponseBytes} bytes.");
            }

            var rawYaml = await ReadResponseWithCapAsync(response.Content, MaxResponseBytes, timeoutCts.Token).ConfigureAwait(false);
            if (rawYaml is null)
            {
                return new FetchAttemptResult(FetchOutcome.Failed, Error: $"Response body exceeds {MaxResponseBytes} bytes.");
            }

            if (!ModelCatalogYamlLoader.TryLoad(rawYaml, _currentAppVersion, out var doc, out var parseError) || doc is null)
            {
                return new FetchAttemptResult(FetchOutcome.Failed, Error: $"Catalog validation failed: {parseError}");
            }

            return new FetchAttemptResult(FetchOutcome.Updated, doc, rawYaml, etag, lastModified);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new FetchAttemptResult(FetchOutcome.Failed, Error: ex.Message);
        }
        finally
        {
            ownedClient?.Dispose();
        }
    }

    private static async Task<string?> ReadResponseWithCapAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            ms.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static ModelCatalogCacheMeta? TryLoadCacheMeta(string metaPath)
    {
        if (!File.Exists(metaPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(metaPath, Encoding.UTF8);
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.ModelCatalogCacheMeta);
        }
        catch (Exception ex)
        {
            LogWarning($"Failed to parse cache meta.json: {ex.Message}");
            return null;
        }
    }

    private void TrySaveCacheFiles(string rawYaml, ModelCatalogCacheMeta meta)
    {
        if (string.IsNullOrWhiteSpace(_cacheDirectory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var yamlTmp = Path.Combine(_cacheDirectory, $"models.yaml.{Guid.NewGuid():N}.tmp");
            var yamlPath = Path.Combine(_cacheDirectory, "models.yaml");
            File.WriteAllText(yamlTmp, rawYaml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(yamlTmp, yamlPath, overwrite: true);

            TrySaveCacheMeta(meta);
        }
        catch (Exception ex)
        {
            LogWarning($"Failed to persist catalog cache: {ex.Message}");
        }
    }

    private void TrySaveCacheMeta(ModelCatalogCacheMeta meta)
    {
        if (string.IsNullOrWhiteSpace(_cacheDirectory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var metaTmp = Path.Combine(_cacheDirectory, $"meta.json.{Guid.NewGuid():N}.tmp");
            var metaPath = Path.Combine(_cacheDirectory, "meta.json");
            var json = JsonSerializer.Serialize(meta, CoreJsonContext.Default.ModelCatalogCacheMeta);
            File.WriteAllText(metaTmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(metaTmp, metaPath, overwrite: true);
        }
        catch (Exception ex)
        {
            LogWarning($"Failed to persist catalog meta.json: {ex.Message}");
        }
    }

    private sealed class InferenceAggregate
    {
        public int? ContextWindow { get; set; }

        public int? MaxOutputTokens { get; set; }

        public bool? SupportsTemperature { get; set; }

        public bool? Vision { get; set; }

        public bool? Reasoning { get; set; }

        public bool? ToolCalling { get; set; }

        public CatalogReasoningConfig? ReasoningConfig { get; set; }
    }

    private static InferenceAggregate EvaluateInferenceRules(ModelCatalogDocument catalog, string? providerId, string modelId)
    {
        var agg = new InferenceAggregate();
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return agg;
        }

        var normalizedFull = modelId.Trim().ToLowerInvariant();
        var slashIdx = normalizedFull.LastIndexOf('/');
        var normalizedStripped = slashIdx >= 0 && slashIdx + 1 < normalizedFull.Length
            ? normalizedFull[(slashIdx + 1)..]
            : normalizedFull;
        var normalizedProvider = string.IsNullOrWhiteSpace(providerId) ? null : providerId.Trim().ToLowerInvariant();

        foreach (var rule in catalog.InferenceRules)
        {
            var matched = rule.Matches(normalizedFull, normalizedProvider) ||
                          (!string.Equals(normalizedStripped, normalizedFull, StringComparison.Ordinal) &&
                           rule.Matches(normalizedStripped, normalizedProvider));
            if (!matched)
            {
                continue;
            }

            agg.ContextWindow ??= rule.ContextWindow;
            agg.MaxOutputTokens ??= rule.MaxOutputTokens;
            agg.SupportsTemperature ??= rule.SupportsTemperature;

            if (rule.Capabilities is not null)
            {
                agg.Vision ??= rule.Capabilities.Vision;
                agg.Reasoning ??= rule.Capabilities.Reasoning;
                agg.ToolCalling ??= rule.Capabilities.ToolCalling;
            }

            agg.ReasoningConfig ??= rule.Reasoning;
        }

        return agg;
    }

    private static ResolvedValue<string> ResolveSmartDisplayName(
        string modelId,
        AiModelInfo? userOverride,
        CatalogModelEntry? catalogEntry)
    {
        if (!string.IsNullOrWhiteSpace(userOverride?.ApiDisplayName))
        {
            return new ResolvedValue<string>(userOverride.ApiDisplayName.Trim(), ModelValueSource.RemoteApi);
        }

        if (!string.IsNullOrWhiteSpace(catalogEntry?.DisplayName))
        {
            return new ResolvedValue<string>(catalogEntry.DisplayName.Trim(), ModelValueSource.Catalog);
        }

        return new ResolvedValue<string>(modelId, ModelValueSource.GlobalFallback);
    }

    private static ResolvedValue<int> ResolveSmartContext(
        AiModelInfo? userOverride,
        CatalogModelEntry? catalogEntry,
        InferenceAggregate inferred)
    {
        if (userOverride?.ApiContextWindowTokens is > 0)
        {
            return new ResolvedValue<int>(userOverride.ApiContextWindowTokens.Value, ModelValueSource.RemoteApi);
        }

        if (catalogEntry is not null && catalogEntry.ContextWindow > 0)
        {
            return new ResolvedValue<int>(catalogEntry.ContextWindow, ModelValueSource.Catalog);
        }

        if (inferred.ContextWindow is > 0)
        {
            return new ResolvedValue<int>(inferred.ContextWindow.Value, ModelValueSource.InferenceRule);
        }

        return new ResolvedValue<int>(GlobalFallbackContextWindow, ModelValueSource.GlobalFallback);
    }

    private static ResolvedValue<int> ResolveSmartMaxOutput(
        AiModelInfo? userOverride,
        CatalogModelEntry? catalogEntry,
        InferenceAggregate inferred,
        int effectiveContextWindow,
        int? providerCap)
    {
        if (userOverride?.ApiMaxOutputTokens is > 0)
        {
            return new ResolvedValue<int>(userOverride.ApiMaxOutputTokens.Value, ModelValueSource.RemoteApi);
        }

        if (catalogEntry?.MaxOutputTokens is > 0)
        {
            return new ResolvedValue<int>(catalogEntry.MaxOutputTokens.Value, ModelValueSource.Catalog);
        }

        if (inferred.MaxOutputTokens is > 0)
        {
            return new ResolvedValue<int>(inferred.MaxOutputTokens.Value, ModelValueSource.InferenceRule);
        }

        var estimated = EstimateDefaultMaxOutputTokensCore(effectiveContextWindow, providerCap ?? GlobalFallbackMaxOutputCap);
        return new ResolvedValue<int>(estimated, ModelValueSource.GlobalFallback);
    }

    private static int EstimateDefaultMaxOutputTokensCore(int contextWindowTokens, int providerCap)
    {
        var safeContext = contextWindowTokens > 0 ? contextWindowTokens : GlobalFallbackContextWindow;
        var safeCap = providerCap > 0 ? providerCap : GlobalFallbackMaxOutputCap;
        var proportional = (int)Math.Round(safeContext * DefaultMaxOutputContextRatio);
        var clamped = Math.Min(proportional, safeCap);
        var floor = Math.Min(4096, Math.Max(256, safeContext / 2));
        return Math.Clamp(clamped, floor, safeContext);
    }

    private static ResolvedValue<bool> ResolveSmartBool(bool? apiValue, bool? catalogValue, bool? inferredValue, bool fallback)
    {
        if (apiValue.HasValue)
        {
            return new ResolvedValue<bool>(apiValue.Value, ModelValueSource.RemoteApi);
        }

        if (catalogValue.HasValue)
        {
            return new ResolvedValue<bool>(catalogValue.Value, ModelValueSource.Catalog);
        }

        if (inferredValue.HasValue)
        {
            return new ResolvedValue<bool>(inferredValue.Value, ModelValueSource.InferenceRule);
        }

        return new ResolvedValue<bool>(fallback, ModelValueSource.GlobalFallback);
    }

    private static ResolvedValue<bool> ResolveSupportsTemperature(
        CatalogModelEntry? catalogEntry,
        InferenceAggregate inferred,
        bool supportsReasoning,
        ReasoningMappingStrategy strategy)
    {
        if (catalogEntry?.SupportsTemperature.HasValue == true)
        {
            return new ResolvedValue<bool>(catalogEntry.SupportsTemperature.Value, ModelValueSource.Catalog);
        }

        if (inferred.SupportsTemperature.HasValue)
        {
            return new ResolvedValue<bool>(inferred.SupportsTemperature.Value, ModelValueSource.InferenceRule);
        }

        if (supportsReasoning && strategy is ReasoningMappingStrategy.OpenAiEffort or ReasoningMappingStrategy.AlwaysOn)
        {
            return new ResolvedValue<bool>(false, ModelValueSource.GlobalFallback);
        }

        return new ResolvedValue<bool>(true, ModelValueSource.GlobalFallback);
    }

    private static (IReadOnlyList<string> Levels, ReasoningMappingStrategy Strategy) GetProtocolFallbackReasoning(
        string? protocol,
        string? providerId)
    {
        var normalizedProvider = providerId?.Trim().ToLowerInvariant();
        if (normalizedProvider == AiProviderMetadata.DeepSeekId)
        {
            return (["off", "low", "high", "max"], ReasoningMappingStrategy.DeepSeekThinking);
        }

        if (normalizedProvider == AiProviderMetadata.ZhipuId)
        {
            return (["off", "low", "high", "max"], ReasoningMappingStrategy.ZhipuThinking);
        }

        return ProviderProtocols.Normalize(protocol, providerId) switch
        {
            ProviderProtocols.Anthropic => (["off", "low", "medium", "high"], ReasoningMappingStrategy.AnthropicBudget),
            ProviderProtocols.Gemini or ProviderProtocols.GeminiInteractions => (["low", "medium", "high"], ReasoningMappingStrategy.GeminiThinkingLevel),
            _ => (["off", "low", "medium", "high"], ReasoningMappingStrategy.OpenAiEffort),
        };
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

    private static void LogWarning(string message) =>
        DiagnosticLogger.LogWarning("ModelCatalog", message);
}
