using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    public const string OpenAiDisplayNameZh = "OpenAI / 兼容接口";
    public const string OpenAiDisplayNameEn = "OpenAI / Compatible";
    public const string ZhipuDisplayNameZh = "智谱 GLM (ZhipuAI)";
    public const string ZhipuDisplayNameEn = "Zhipu GLM (ZhipuAI)";

    public static string ProviderDefaultDisplayName(AiProviderType provider) => provider switch
    {
        AiProviderType.OpenAI => AppLocalization.T(OpenAiDisplayNameZh, OpenAiDisplayNameEn),
        AiProviderType.Anthropic => "Anthropic (Claude)",
        AiProviderType.DeepSeek => "DeepSeek",
        AiProviderType.Gemini => "Google Gemini",
        AiProviderType.Zhipu => AppLocalization.T(ZhipuDisplayNameZh, ZhipuDisplayNameEn),
        _ => AppLocalization.T(OpenAiDisplayNameZh, OpenAiDisplayNameEn),
    };

    public static string ResolveLocalizedProviderDisplayName(string? providerId, string? storedDisplayName)
    {
        var pid = providerId?.Trim().ToLowerInvariant();
        var trimmed = storedDisplayName?.Trim();

        if (pid == AiProviderMetadata.OpenAiId)
        {
            if (string.IsNullOrWhiteSpace(trimmed) ||
                string.Equals(trimmed, OpenAiDisplayNameZh, StringComparison.Ordinal) ||
                string.Equals(trimmed, OpenAiDisplayNameEn, StringComparison.Ordinal))
            {
                return AppLocalization.T(OpenAiDisplayNameZh, OpenAiDisplayNameEn);
            }
        }
        else if (pid == AiProviderMetadata.ZhipuId)
        {
            if (string.IsNullOrWhiteSpace(trimmed) ||
                string.Equals(trimmed, ZhipuDisplayNameZh, StringComparison.Ordinal) ||
                string.Equals(trimmed, ZhipuDisplayNameEn, StringComparison.Ordinal))
            {
                return AppLocalization.T(ZhipuDisplayNameZh, ZhipuDisplayNameEn);
            }
        }
        else if (AiProviderMetadata.IsBuiltInProviderId(pid) && string.IsNullOrWhiteSpace(trimmed))
        {
            return ProviderDefaultDisplayName(AiProviderMetadata.ParseProviderId(pid));
        }

        return trimmed ?? string.Empty;
    }

    public static string ProviderShortZhipuGlm => AppLocalization.T("智谱 GLM", "Zhipu GLM");

    public static string LocalizeCustomPresetDisplayName(string presetId, string fallback) =>
        presetId.Trim().ToLowerInvariant() switch
        {
            "ollama" => AppLocalization.T("Ollama（本地模型）", "Ollama (Local Models)"),
            "openrouter" => "OpenRouter",
            "siliconflow" => AppLocalization.T("SiliconFlow（硅基流动）", "SiliconFlow"),
            "volcengine" => AppLocalization.T("火山方舟（Volcengine Ark）", "Volcengine Ark"),
            "custom-openai" => AppLocalization.T("自定义 OpenAI 兼容网关", "Custom OpenAI-Compatible Gateway"),
            "custom-anthropic" => AppLocalization.T("自定义 Anthropic 兼容网关", "Custom Anthropic-Compatible Gateway"),
            _ => fallback,
        };

    public static string LocalizeCustomPresetSubtitle(string presetId, string fallback) =>
        presetId.Trim().ToLowerInvariant() switch
        {
            "ollama" => AppLocalization.T(
                "本地私有部署，免 API Key，默认 http://localhost:11434/v1",
                "Local private runtime, no API key required, default http://localhost:11434/v1"),
            "openrouter" => AppLocalization.T(
                "聚合全球主流模型，兼容 OpenAI 协议",
                "Unified gateway for leading global models, OpenAI-compatible"),
            "siliconflow" => AppLocalization.T(
                "高速托管 DeepSeek / Qwen / GLM 等开源模型",
                "High-speed hosted open-source models including DeepSeek, Qwen, and GLM"),
            "volcengine" => AppLocalization.T(
                "字节跳动豆包与 DeepSeek 推理接入点",
                "ByteDance Doubao and DeepSeek inference endpoints"),
            "custom-openai" => AppLocalization.T(
                "任意自建中转、OneAPI / NewAPI / LiteLLM / vLLM",
                "Any self-hosted proxy, OneAPI, NewAPI, LiteLLM, or vLLM endpoint"),
            "custom-anthropic" => AppLocalization.T(
                "任意兼容 /v1/messages 协议的 Claude 中转服务",
                "Any Claude-compatible gateway supporting /v1/messages"),
            _ => fallback,
        };

    public static string? LocalizeDeprecatedNote(string? rawNote)
    {
        if (string.IsNullOrWhiteSpace(rawNote) || AppLocalization.IsZh)
        {
            return rawNote;
        }

        var trimmed = rawNote.Trim();
        const string p1 = "旧代推理模型，建议升级至 ";
        if (trimmed.StartsWith(p1, StringComparison.Ordinal))
        {
            return $"Legacy reasoning model; consider upgrading to {trimmed[p1.Length..]}";
        }

        const string p2 = "旧代模型，建议迁移至 ";
        if (trimmed.StartsWith(p2, StringComparison.Ordinal))
        {
            return $"Legacy model; consider migrating to {trimmed[p2.Length..]}";
        }

        const string p3 = "旧代模型，建议升级至 ";
        if (trimmed.StartsWith(p3, StringComparison.Ordinal))
        {
            return $"Legacy model; consider upgrading to {trimmed[p3.Length..]}";
        }

        const string p4 = "请迁移至 ";
        if (trimmed.StartsWith(p4, StringComparison.Ordinal))
        {
            return $"Please migrate to {trimmed[p4.Length..]}";
        }

        const string p5 = "官方已升级至 ";
        if (trimmed.StartsWith(p5, StringComparison.Ordinal))
        {
            var rest = trimmed[p5.Length..].Replace('（', '(').Replace('）', ')');
            return $"Officially upgraded to {rest}";
        }

        return trimmed;
    }

    public static string ModelValueSourceLabel(ModelValueSource source) => source switch
    {
        ModelValueSource.UserOverride => AppLocalization.T("用户自定义", "Custom"),
        ModelValueSource.RemoteApi => AppLocalization.T("远程接口", "Remote API"),
        ModelValueSource.Catalog => AppLocalization.T("目录默认", "Catalog"),
        ModelValueSource.InferenceRule => AppLocalization.T("推断", "Inferred"),
        ModelValueSource.GlobalFallback => AppLocalization.T("全局兜底", "Fallback"),
        _ => AppLocalization.T("默认", "Default"),
    };

    public static string CatalogLoadSourceLabel(CatalogLoadSource source) => source switch
    {
        CatalogLoadSource.LocalCache => AppLocalization.T("本地缓存", "Local cache"),
        CatalogLoadSource.RemotePrimary => AppLocalization.T("GitHub 远程目录", "GitHub remote catalog"),
        CatalogLoadSource.RemoteMirror => AppLocalization.T("jsDelivr 镜像目录", "jsDelivr mirror catalog"),
        CatalogLoadSource.EmbeddedSnapshot => AppLocalization.T("内嵌快照", "Embedded snapshot"),
        _ => AppLocalization.T("内嵌快照", "Embedded snapshot"),
    };

    public static string ReasoningLevelLabel(string? level) => level?.Trim().ToLowerInvariant() switch
    {
        null or "" or "auto" => AppLocalization.T("自动", "Auto"),
        "off" or "none" => AppLocalization.T("关闭", "Off"),
        "minimal" => AppLocalization.T("极低", "Minimal"),
        "low" => AppLocalization.T("低", "Low"),
        "medium" => AppLocalization.T("中", "Medium"),
        "high" => AppLocalization.T("高", "High"),
        "xhigh" => AppLocalization.T("极高", "XHigh"),
        "max" => AppLocalization.T("最大", "Max"),
        _ => level!,
    };

    public static string ReasoningStrategyLabel(ReasoningMappingStrategy strategy) => strategy switch
    {
        ReasoningMappingStrategy.OpenAiEffort => "OpenAI Effort",
        ReasoningMappingStrategy.AnthropicAdaptive => "Anthropic Adaptive Effort",
        ReasoningMappingStrategy.AnthropicBudget => "Anthropic Thinking Budget",
        ReasoningMappingStrategy.GeminiThinkingLevel => "Gemini Thinking Level",
        ReasoningMappingStrategy.GeminiThinkingBudget => "Gemini Thinking Budget",
        ReasoningMappingStrategy.DeepSeekThinking => "DeepSeek Thinking",
        ReasoningMappingStrategy.ZhipuThinking => "GLM Thinking",
        ReasoningMappingStrategy.AlwaysOn => AppLocalization.T("模型原生推理", "Native Reasoning"),
        _ => AppLocalization.T("无", "None"),
    };

    public static string CatalogServiceDisposed => AppLocalization.T("目录服务已释放", "Model catalog service has been disposed.");
    public static string CatalogCacheHit(string version) => AppLocalization.IsZh
        ? $"模型目录已命中缓存（v{version}）"
        : $"Model catalog served from cache (v{version})";
    public static string CatalogUpToDate(string version) => AppLocalization.IsZh
        ? $"模型目录已是最新（v{version}）"
        : $"Model catalog is already up to date (v{version})";
    public static string CatalogUpdatedTo(string version) => AppLocalization.IsZh
        ? $"模型目录已更新至 v{version}"
        : $"Model catalog updated to v{version}";
    public static string CatalogRefreshFailedFallback(CatalogLoadSource source, string version) => AppLocalization.IsZh
        ? $"刷新失败，继续使用{CatalogLoadSourceLabel(source)}（v{version}）"
        : $"Refresh failed; continuing with {CatalogLoadSourceLabel(source)} (v{version})";
}
