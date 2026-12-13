namespace ExtensionQuickAsk.Core.Models;

public static class ProviderProtocols
{
    public const string OpenAi = "openai";
    public const string Anthropic = "anthropic";
    public const string Gemini = "gemini";

    public static string Normalize(string? protocol, string? providerId = null)
    {
        var p = protocol?.Trim().ToLowerInvariant();
        if (p is OpenAi or Anthropic or Gemini)
        {
            return p;
        }

        return providerId?.Trim().ToLowerInvariant() switch
        {
            AiProviderMetadata.AnthropicId => Anthropic,
            AiProviderMetadata.GeminiId => Gemini,
            _ => OpenAi,
        };
    }
}

public sealed record CustomProviderPreset(
    string PresetId,
    string DisplayName,
    string Subtitle,
    string Protocol,
    string BaseUrl,
    string DefaultModel,
    string Alias,
    bool RequiresApiKey,
    IReadOnlyDictionary<string, string>? DefaultHeaders = null);

public sealed class ProviderConfig
{
    public static readonly IReadOnlyList<CustomProviderPreset> CustomPresets =
    [
        new(
            PresetId: "ollama",
            DisplayName: "Ollama（本地模型）",
            Subtitle: "本地私有部署，免 API Key，默认 http://localhost:11434/v1",
            Protocol: ProviderProtocols.OpenAi,
            BaseUrl: "http://localhost:11434/v1",
            DefaultModel: "qwen2.5-coder:7b",
            Alias: "ollama",
            RequiresApiKey: false),
        new(
            PresetId: "openrouter",
            DisplayName: "OpenRouter",
            Subtitle: "聚合全球主流模型，兼容 OpenAI 协议",
            Protocol: ProviderProtocols.OpenAi,
            BaseUrl: "https://openrouter.ai/api/v1",
            DefaultModel: "anthropic/claude-sonnet-4",
            Alias: "or",
            RequiresApiKey: true,
            DefaultHeaders: new Dictionary<string, string>
            {
                ["HTTP-Referer"] = "https://github.com/ExtensionQuickAsk",
                ["X-Title"] = "ExtensionQuickAsk",
            }),
        new(
            PresetId: "siliconflow",
            DisplayName: "SiliconFlow（硅基流动）",
            Subtitle: "高速托管 DeepSeek / Qwen / GLM 等开源模型",
            Protocol: ProviderProtocols.OpenAi,
            BaseUrl: "https://api.siliconflow.cn/v1",
            DefaultModel: "deepseek-ai/DeepSeek-V3",
            Alias: "sf",
            RequiresApiKey: true),
        new(
            PresetId: "volcengine",
            DisplayName: "火山方舟（Volcengine Ark）",
            Subtitle: "字节跳动豆包与 DeepSeek 推理接入点",
            Protocol: ProviderProtocols.OpenAi,
            BaseUrl: "https://ark.cn-beijing.volces.com/api/v3",
            DefaultModel: "doubao-1-5-pro-32k-250115",
            Alias: "ark",
            RequiresApiKey: true),
        new(
            PresetId: "custom-openai",
            DisplayName: "自定义 OpenAI 兼容网关",
            Subtitle: "任意自建中转、OneAPI / NewAPI / LiteLLM / vLLM",
            Protocol: ProviderProtocols.OpenAi,
            BaseUrl: "https://api.example.com/v1",
            DefaultModel: "gpt-4.1-mini",
            Alias: "custom",
            RequiresApiKey: true),
        new(
            PresetId: "custom-anthropic",
            DisplayName: "自定义 Anthropic 兼容网关",
            Subtitle: "任意兼容 /v1/messages 协议的 Claude 中转服务",
            Protocol: ProviderProtocols.Anthropic,
            BaseUrl: "https://api.example.com",
            DefaultModel: "claude-sonnet-4-6",
            Alias: "myclaude",
            RequiresApiKey: true),
    ];

    public string ProviderId { get; set; } = AiProviderMetadata.OpenAiId;

    public string DisplayName { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public string Protocol { get; set; } = ProviderProtocols.OpenAi;

    public string? Alias { get; set; }

    public Dictionary<string, string> CustomHeaders { get; set; } = [];

    public bool IsCustom { get; set; }

    public string BaseUrl { get; set; } = string.Empty;

    public string DefaultModel { get; set; } = string.Empty;

    public List<string> PresetModels { get; set; } = [];

    public List<AiModelInfo> Models { get; set; } = [];

    public string? EncryptedApiKey { get; set; }

    public string? ApiKeyHint { get; set; }

    public long UpdatedAtUtc { get; set; }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(EncryptedApiKey);

    public AiProviderType ProviderType => AiProviderMetadata.ParseProviderId(ProviderId);

    public string GetShortDisplayTag()
    {
        if (!IsCustom)
        {
            return AiProviderMetadata.GetShortTagName(ProviderId);
        }

        if (!string.IsNullOrWhiteSpace(Alias))
        {
            return Alias.Trim();
        }

        var name = DisplayName.Trim();
        return name.Length <= 10 ? name : name[..10];
    }

    public static ProviderConfig CreateFromCustomPreset(CustomProviderPreset preset, string? customSlug = null)
    {
        var slug = string.IsNullOrWhiteSpace(customSlug)
            ? preset.PresetId
            : customSlug.Trim().ToLowerInvariant();
        return new ProviderConfig
        {
            ProviderId = $"custom.{slug}",
            DisplayName = preset.DisplayName,
            Enabled = true,
            Protocol = preset.Protocol,
            Alias = preset.Alias,
            CustomHeaders = preset.DefaultHeaders is not null
                ? new Dictionary<string, string>(preset.DefaultHeaders, StringComparer.OrdinalIgnoreCase)
                : [],
            IsCustom = true,
            BaseUrl = preset.BaseUrl,
            DefaultModel = preset.DefaultModel,
            PresetModels = [preset.DefaultModel],
            Models = [AiModelInfo.InferMetadata(preset.DefaultModel)],
            UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }

    public IReadOnlyList<AiModelInfo> GetEffectiveModels()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<AiModelInfo>();

        foreach (var model in Models)
        {
            if (string.IsNullOrWhiteSpace(model.Id))
            {
                continue;
            }

            var trimmed = model.Id.Trim();
            if (seen.Add(trimmed))
            {
                model.Id = trimmed;
                list.Add(model);
            }
        }

        if (!string.IsNullOrWhiteSpace(DefaultModel) && seen.Add(DefaultModel.Trim()))
        {
            list.Insert(0, AiModelInfo.InferMetadata(DefaultModel.Trim()));
        }

        foreach (var preset in PresetModels)
        {
            var trimmed = preset?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
            {
                list.Add(AiModelInfo.InferMetadata(trimmed));
            }
        }

        return list;
    }

    public IReadOnlyList<AiModelInfo> GetEnabledModels()
    {
        var enabled = GetEffectiveModels().Where(m => m.Enabled).ToList();
        if (enabled.Count == 0 && !string.IsNullOrWhiteSpace(DefaultModel))
        {
            enabled.Add(AiModelInfo.InferMetadata(DefaultModel.Trim()));
        }

        return enabled;
    }

    public IReadOnlyList<string> GetAllSelectableModels() =>
        GetEnabledModels().Select(m => m.Id).ToList();

    public void SyncPresetsFromModels()
    {
        PresetModels = GetEffectiveModels().Select(m => m.Id).ToList();
    }

    public void MergeFetchedModels(IReadOnlyList<AiModelInfo> fetched)
    {
        var existingById = GetEffectiveModels()
            .ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        var merged = new List<AiModelInfo>();
        var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var incoming in fetched)
        {
            if (string.IsNullOrWhiteSpace(incoming.Id))
            {
                continue;
            }

            var id = incoming.Id.Trim();
            if (!addedIds.Add(id))
            {
                continue;
            }

            if (existingById.TryGetValue(id, out var old))
            {
                // Keep user's enabled toggle, update context/capabilities only if incoming provided richer API data
                merged.Add(new AiModelInfo
                {
                    Id = id,
                    DisplayName = old.DisplayName ?? incoming.DisplayName,
                    ContextWindowTokens = old.ContextWindowTokens > 0 ? old.ContextWindowTokens : incoming.ContextWindowTokens,
                    SupportsVision = old.SupportsVision || incoming.SupportsVision,
                    SupportsReasoning = old.SupportsReasoning || incoming.SupportsReasoning,
                    Enabled = old.Enabled,
                    InputPricePerMillionUsd = old.InputPricePerMillionUsd ?? incoming.InputPricePerMillionUsd,
                    OutputPricePerMillionUsd = old.OutputPricePerMillionUsd ?? incoming.OutputPricePerMillionUsd,
                    CachedInputPricePerMillionUsd = old.CachedInputPricePerMillionUsd ?? incoming.CachedInputPricePerMillionUsd,
                });
            }
            else
            {
                incoming.Id = id;
                merged.Add(incoming);
            }
        }

        // Preserve user's custom/existing models that weren't in remote list
        foreach (var old in existingById.Values)
        {
            if (addedIds.Add(old.Id))
            {
                merged.Add(old);
            }
        }

        Models = merged;
        SyncPresetsFromModels();
    }
}
