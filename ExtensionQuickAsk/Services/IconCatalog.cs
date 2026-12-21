using System.Collections.Generic;
using System.Globalization;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Services;

internal static class IconCatalog
{
    // Extension brand icon (dual-theme Fluent 2 gradient, path preserved for README.md & build-msix.ps1)
    public static IconInfo AppBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\ai-chat-light.svg", @"Assets\Icons\ai-chat-dark.svg");

    // Official AI provider & model family brand logos (Direct2D-normalized SVGs)
    public static IconInfo OpenAiBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\openai-light.svg", @"Assets\Icons\Brands\openai-dark.svg");

    public static IconInfo AnthropicBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\anthropic-light.svg", @"Assets\Icons\Brands\anthropic-dark.svg");

    public static IconInfo ClaudeBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\claude.svg");

    public static IconInfo DeepSeekBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\deepseek.svg");

    public static IconInfo GeminiBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\gemini.svg");

    public static IconInfo GemmaBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\gemma.svg");

    public static IconInfo GoogleBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\google.svg");

    public static IconInfo ZhipuBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\zhipu.svg");

    public static IconInfo ChatGlmBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\chatglm.svg");

    public static IconInfo OllamaBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\ollama-light.svg", @"Assets\Icons\Brands\ollama-dark.svg");

    public static IconInfo OpenRouterBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\openrouter-light.svg", @"Assets\Icons\Brands\openrouter-dark.svg");

    public static IconInfo SiliconFlowBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\siliconflow.svg");

    public static IconInfo VolcengineBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\volcengine.svg");

    public static IconInfo DoubaoBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\doubao.svg");

    public static IconInfo QwenBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\qwen-light.svg", @"Assets\Icons\Brands\qwen-dark.svg");

    public static IconInfo MetaBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\meta.svg");

    public static IconInfo MistralBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\mistral.svg");

    public static IconInfo GrokBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\grok-light.svg", @"Assets\Icons\Brands\grok-dark.svg");

    public static IconInfo XaiBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\xai-light.svg", @"Assets\Icons\Brands\xai-dark.svg");

    public static IconInfo KimiBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\kimi-light.svg", @"Assets\Icons\Brands\kimi-dark.svg");

    public static IconInfo MiniMaxBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\minimax.svg");

    public static IconInfo HunyuanBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\hunyuan.svg");

    public static IconInfo CohereBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\cohere.svg");

    public static IconInfo PerplexityBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\perplexity.svg");

    public static IconInfo YiBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\yi-light.svg", @"Assets\Icons\Brands\yi-dark.svg");

    public static IconInfo StepFunBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\stepfun.svg");

    public static IconInfo BaichuanBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\baichuan.svg");

    public static IconInfo WenxinBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\wenxin.svg");

    public static IconInfo SparkBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\spark.svg");

    public static IconInfo MicrosoftBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\microsoft.svg");

    public static IconInfo NvidiaBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\nvidia.svg");

    public static IconInfo GroqBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\groq-light.svg", @"Assets\Icons\Brands\groq-dark.svg");

    public static IconInfo TogetherBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\together.svg");

    public static IconInfo FireworksBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\fireworks-light.svg", @"Assets\Icons\Brands\fireworks-dark.svg");

    public static IconInfo AzureAiBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\azureai.svg");

    public static IconInfo BedrockBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\bedrock.svg");

    public static IconInfo VertexAiBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\vertexai.svg");

    public static IconInfo HuggingFaceBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\huggingface.svg");

    public static IconInfo GitHubBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\github-light.svg", @"Assets\Icons\Brands\github-dark.svg");

    // Official Web Search Engine logos
    public static IconInfo SearchAutoBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Commands\search-auto.svg");

    public static IconInfo SearchBingBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\search-bing.svg");

    public static IconInfo SearchDuckDuckGoBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\search-duckduckgo.svg");

    public static IconInfo SearchTavilyBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\search-tavily.svg");

    public static IconInfo SearchBraveBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\search-brave.svg");

    public static IconInfo SearchBochaBrand { get; } =
        IconHelpers.FromRelativePath(@"Assets\Icons\Brands\search-bocha.svg");

    public static IconInfo SearchSearXngBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\Brands\search-searxng-light.svg", @"Assets\Icons\Brands\search-searxng-dark.svg");

    // Rich-color Fluent 2 Color command, feature, item, and action icons (aligned to PowerToys Command Palette)
    public static IconInfo QuickAsk { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\quick-ask.svg");
    public static IconInfo TestConnection { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\test-connection.svg");
    public static IconInfo VisionCapability { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\vision.svg");
    public static IconInfo AttachFile { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\attach-file.svg");
    public static IconInfo AttachImage { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\attach-image.svg");
    public static IconInfo NewSession { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\new-session.svg");
    public static IconInfo Sessions { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\sessions.svg");
    public static IconInfo ActiveTasks { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\active-tasks.svg");
    public static IconInfo ClearMessages { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\clear-messages.svg");
    public static IconInfo Delete { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\delete.svg");
    public static IconInfo Settings { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\settings.svg");
    public static IconInfo ProviderConfig { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\provider-config.svg");
    public static IconInfo SwitchModel { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\switch-model.svg");
    public static IconInfo ModelList { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\model-list.svg");
    public static IconInfo SyncModels { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\sync-models.svg");
    public static IconInfo Edit { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\edit.svg");
    public static IconInfo ToggleEnabled { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\toggle-enabled.svg");
    public static IconInfo Clipboard { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\clipboard.svg");
    public static IconInfo Stop { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\stop.svg");
    public static IconInfo ContinuePlay { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\continue-play.svg");
    public static IconInfo Regenerate { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\regenerate.svg");
    public static IconInfo Copy { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\copy.svg");
    public static IconInfo CodeBlock { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\code-block.svg");
    public static IconInfo Export { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\export.svg");
    public static IconInfo History { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\history.svg");
    public static IconInfo Pin { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\pin.svg");
    public static IconInfo Unpin { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\unpin.svg");
    public static IconInfo Rename { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\rename.svg");
    public static IconInfo SplitContext { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\split-context.svg");
    public static IconInfo FollowUp { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\follow-up.svg");
    public static IconInfo CheckMark { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\check-mark.svg");
    public static IconInfo ReasoningCapability { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\reasoning.svg");
    public static IconInfo TemplateSlash { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\template-slash.svg");
    public static IconInfo TokenStats { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\token-stats.svg");
    public static IconInfo Memory { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\memory.svg");
    public static IconInfo TodoList { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\todo-list.svg");
    public static IconInfo TodoUnchecked { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\todo-unchecked.svg");
    public static IconInfo TodoChecked { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\todo-checked.svg");
    public static IconInfo Calendar { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\calendar.svg");
    public static IconInfo PriorityFlag { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\priority-flag.svg");
    public static IconInfo CategoryTag { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\category-tag.svg");
    public static IconInfo ReminderBell { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\reminder-bell.svg");
    public static IconInfo Import { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\import.svg");
    public static IconInfo AiSparkle { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\ai-sparkle.svg");
    public static IconInfo Clock { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\clock.svg");
    public static IconInfo WebSearch { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\web-search.svg");
    public static IconInfo Tools { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\tools.svg");

    // Rich-color Fluent 2 Color status icons
    public static IconInfo StatusStreaming { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\status-streaming.svg");
    public static IconInfo StatusUnread { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\status-unread.svg");
    public static IconInfo StatusPaused { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\status-paused.svg");
    public static IconInfo StatusError { get; } = IconHelpers.FromRelativePath(@"Assets\Icons\Commands\status-error.svg");

    // Fluent 2 calibrated semantic foreground colors (balanced readability on both Light & Dark Mica)
    public static OptionalColor StreamingColor { get; } = ColorHelpers.FromRgb(0, 120, 212);
    public static OptionalColor UnreadColor { get; } = ColorHelpers.FromRgb(16, 137, 62);
    public static OptionalColor PausedColor { get; } = ColorHelpers.FromRgb(193, 122, 0);
    public static OptionalColor ErrorColor { get; } = ColorHelpers.FromRgb(209, 52, 56);
    public static OptionalColor PinnedColor { get; } = ColorHelpers.FromRgb(135, 100, 184);
    public static OptionalColor MutedColor { get; } = ColorHelpers.FromRgb(120, 132, 146);

    // Fluent 2 soft translucent pill backgrounds (adapt naturally across Light & Dark themes)
    public static OptionalColor StreamingBackground { get; } = ColorHelpers.FromArgb(34, 0, 120, 212);
    public static OptionalColor UnreadBackground { get; } = ColorHelpers.FromArgb(34, 16, 137, 62);
    public static OptionalColor PausedBackground { get; } = ColorHelpers.FromArgb(36, 193, 122, 0);
    public static OptionalColor ErrorBackground { get; } = ColorHelpers.FromArgb(36, 209, 52, 56);
    public static OptionalColor PinnedBackground { get; } = ColorHelpers.FromArgb(34, 135, 100, 184);
    public static OptionalColor MutedBackground { get; } = ColorHelpers.FromArgb(26, 120, 132, 146);

    // Subtle brand page accents
    public static OptionalColor OpenAiAccent { get; } = ColorHelpers.FromRgb(16, 137, 105);
    public static OptionalColor AnthropicAccent { get; } = ColorHelpers.FromRgb(217, 119, 87);
    public static OptionalColor DeepSeekAccent { get; } = ColorHelpers.FromRgb(77, 107, 254);
    public static OptionalColor GeminiAccent { get; } = ColorHelpers.FromRgb(66, 133, 244);
    public static OptionalColor ZhipuAccent { get; } = ColorHelpers.FromRgb(56, 89, 255);
    public static OptionalColor SiliconFlowAccent { get; } = ColorHelpers.FromRgb(110, 41, 246);
    public static OptionalColor VolcengineAccent { get; } = ColorHelpers.FromRgb(0, 110, 255);
    public static OptionalColor OpenRouterAccent { get; } = ColorHelpers.FromRgb(99, 102, 241);
    public static OptionalColor QwenAccent { get; } = ColorHelpers.FromRgb(97, 92, 237);
    public static OptionalColor MistralAccent { get; } = ColorHelpers.FromRgb(250, 80, 15);
    public static OptionalColor MiniMaxAccent { get; } = ColorHelpers.FromRgb(226, 22, 126);

    // Feature page accents (Fluent 2 harmonized)
    public static OptionalColor TokenUsageAccent { get; } = ColorHelpers.FromRgb(0, 130, 114);
    public static OptionalColor MemoryAccent { get; } = ColorHelpers.FromRgb(135, 100, 184);
    public static OptionalColor TodoAccent { get; } = ColorHelpers.FromRgb(0, 120, 212);
    public static OptionalColor WebSearchAccent { get; } = ColorHelpers.FromRgb(14, 138, 168);

    public static IconInfo GetBrandIcon(BrandIconKey key) => key switch
    {
        BrandIconKey.OpenAI => OpenAiBrand,
        BrandIconKey.Anthropic => AnthropicBrand,
        BrandIconKey.Claude => ClaudeBrand,
        BrandIconKey.DeepSeek => DeepSeekBrand,
        BrandIconKey.Gemini => GeminiBrand,
        BrandIconKey.Gemma => GemmaBrand,
        BrandIconKey.Google => GoogleBrand,
        BrandIconKey.Zhipu => ZhipuBrand,
        BrandIconKey.ChatGlm => ChatGlmBrand,
        BrandIconKey.Ollama => OllamaBrand,
        BrandIconKey.OpenRouter => OpenRouterBrand,
        BrandIconKey.SiliconFlow => SiliconFlowBrand,
        BrandIconKey.Volcengine => VolcengineBrand,
        BrandIconKey.Doubao => DoubaoBrand,
        BrandIconKey.Qwen => QwenBrand,
        BrandIconKey.Meta => MetaBrand,
        BrandIconKey.Mistral => MistralBrand,
        BrandIconKey.Grok => GrokBrand,
        BrandIconKey.Xai => XaiBrand,
        BrandIconKey.Kimi => KimiBrand,
        BrandIconKey.MiniMax => MiniMaxBrand,
        BrandIconKey.Hunyuan => HunyuanBrand,
        BrandIconKey.Cohere => CohereBrand,
        BrandIconKey.Perplexity => PerplexityBrand,
        BrandIconKey.Yi => YiBrand,
        BrandIconKey.StepFun => StepFunBrand,
        BrandIconKey.Baichuan => BaichuanBrand,
        BrandIconKey.Wenxin => WenxinBrand,
        BrandIconKey.Spark => SparkBrand,
        BrandIconKey.Microsoft => MicrosoftBrand,
        BrandIconKey.Nvidia => NvidiaBrand,
        BrandIconKey.Groq => GroqBrand,
        BrandIconKey.Together => TogetherBrand,
        BrandIconKey.Fireworks => FireworksBrand,
        BrandIconKey.AzureAi => AzureAiBrand,
        BrandIconKey.Bedrock => BedrockBrand,
        BrandIconKey.VertexAi => VertexAiBrand,
        BrandIconKey.HuggingFace => HuggingFaceBrand,
        BrandIconKey.GitHub => GitHubBrand,
        BrandIconKey.GenericGateway => ProviderConfig,
        _ => AppBrand,
    };

    public static IconInfo GetProviderIcon(ProviderConfig? cfg) =>
        GetBrandIcon(ModelBrandResolver.ResolveProviderBrandKey(cfg));

    public static IconInfo GetProviderIcon(string? providerId) =>
        GetBrandIcon(ModelBrandResolver.ResolveProviderBrandKey(providerId));

    public static IconInfo GetPresetIcon(CustomProviderPreset? preset) =>
        GetBrandIcon(ModelBrandResolver.ResolvePresetBrandKey(preset));

    public static IconInfo GetModelIcon(ProviderConfig? cfg, string? modelId) =>
        GetBrandIcon(ModelBrandResolver.ResolveModelBrandKey(modelId, cfg));

    public static IconInfo GetModelIcon(string? providerId, string? modelId, ProviderConfig? cfg = null) =>
        cfg is not null
            ? GetBrandIcon(ModelBrandResolver.ResolveModelBrandKey(modelId, cfg))
            : GetBrandIcon(ModelBrandResolver.ResolveModelBrandKey(modelId, providerId));

    public static IconInfo GetWebSearchEngineIcon(string? engineId) =>
        ModelBrandResolver.ResolveWebSearchEngineIconKey(engineId) switch
        {
            SearchEngineIconKey.Bing => SearchBingBrand,
            SearchEngineIconKey.DuckDuckGo => SearchDuckDuckGoBrand,
            SearchEngineIconKey.Tavily => SearchTavilyBrand,
            SearchEngineIconKey.Brave => SearchBraveBrand,
            SearchEngineIconKey.Google => GoogleBrand,
            SearchEngineIconKey.Bocha => SearchBochaBrand,
            SearchEngineIconKey.SearXng => SearchSearXngBrand,
            _ => SearchAutoBrand,
        };

    public static OptionalColor GetBrandAccentColor(BrandIconKey key) => key switch
    {
        BrandIconKey.OpenAI => OpenAiAccent,
        BrandIconKey.Anthropic or BrandIconKey.Claude => AnthropicAccent,
        BrandIconKey.DeepSeek => DeepSeekAccent,
        BrandIconKey.Gemini or BrandIconKey.Gemma or BrandIconKey.Google or BrandIconKey.VertexAi => GeminiAccent,
        BrandIconKey.Zhipu or BrandIconKey.ChatGlm => ZhipuAccent,
        BrandIconKey.SiliconFlow or BrandIconKey.Fireworks => SiliconFlowAccent,
        BrandIconKey.Volcengine or BrandIconKey.Doubao or BrandIconKey.Hunyuan or BrandIconKey.StepFun => VolcengineAccent,
        BrandIconKey.OpenRouter or BrandIconKey.Bedrock => OpenRouterAccent,
        BrandIconKey.Qwen => QwenAccent,
        BrandIconKey.Mistral or BrandIconKey.Groq or BrandIconKey.Baichuan => MistralAccent,
        BrandIconKey.MiniMax or BrandIconKey.Together => MiniMaxAccent,
        BrandIconKey.Perplexity => WebSearchAccent,
        BrandIconKey.Nvidia => UnreadColor,
        _ => StreamingColor,
    };

    public static OptionalColor GetProviderAccentColor(ProviderConfig? cfg) =>
        GetBrandAccentColor(ModelBrandResolver.ResolveProviderBrandKey(cfg));

    public static OptionalColor GetProviderAccentColor(string? providerId) =>
        GetBrandAccentColor(ModelBrandResolver.ResolveProviderBrandKey(providerId));

    public static OptionalColor GetPageAccentColor(SessionRunStatus status, string? providerId, string? modelId = null) => status switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => StreamingColor,
        SessionRunStatus.Error => ErrorColor,
        SessionRunStatus.Paused => PausedColor,
        SessionRunStatus.CompletedUnread => UnreadColor,
        _ => GetBrandAccentColor(ModelBrandResolver.ResolveModelBrandKey(modelId, providerId)),
    };

    public static IconInfo GetStatusOrProviderIcon(SessionRunStatus status, string? providerId) =>
        GetStatusOrModelIcon(status, providerId, modelId: null);

    public static IconInfo GetStatusOrModelIcon(
        SessionRunStatus status,
        string? providerId,
        string? modelId,
        ProviderConfig? cfg = null) => status switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => StatusStreaming,
        SessionRunStatus.CompletedUnread => StatusUnread,
        SessionRunStatus.Paused => StatusPaused,
        SessionRunStatus.Error => StatusError,
        _ => GetModelIcon(providerId, modelId, cfg),
    };

    public static Tag? CreateStatusTag(SessionRunStatus status, ChatRuntimeSnapshot? live = null) => status switch
    {
        SessionRunStatus.Pending => new Tag(UiStrings.TagPending)
        {
            Icon = StatusStreaming,
            Foreground = StreamingColor,
            Background = StreamingBackground,
        },
        SessionRunStatus.Streaming => new Tag(live is not null
            ? UiStrings.TagStreamingChars(live.TotalGeneratedChars)
            : UiStrings.TagStreaming)
        {
            Icon = StatusStreaming,
            Foreground = StreamingColor,
            Background = StreamingBackground,
        },
        SessionRunStatus.CompletedUnread => new Tag(UiStrings.TagUnread)
        {
            Icon = StatusUnread,
            Foreground = UnreadColor,
            Background = UnreadBackground,
        },
        SessionRunStatus.Paused => new Tag(UiStrings.TagPaused)
        {
            Icon = StatusPaused,
            Foreground = PausedColor,
            Background = PausedBackground,
        },
        SessionRunStatus.Error => new Tag(UiStrings.TagError)
        {
            Icon = StatusError,
            Foreground = ErrorColor,
            Background = ErrorBackground,
        },
        _ => null,
    };

    public static Tag CreatePinnedTag() => new(UiStrings.TagPinned)
    {
        Icon = Pin,
        Foreground = PinnedColor,
        Background = PinnedBackground,
    };

    public static Tag CreateDefaultTag() => new(UiStrings.TagDefault)
    {
        Foreground = UnreadColor,
        Background = UnreadBackground,
    };

    public static Tag CreateDisabledTag() => new(UiStrings.TagDisabled)
    {
        Foreground = MutedColor,
        Background = MutedBackground,
    };

    public static Tag CreateDeprecatedTag(string? toolTip = null) => new(UiStrings.TagDeprecated)
    {
        Icon = StatusError,
        Foreground = PausedColor,
        Background = PausedBackground,
        ToolTip = string.IsNullOrWhiteSpace(toolTip) ? UiStrings.TagDeprecatedDefaultTooltip : toolTip,
    };

    public static Tag CreateRecommendedTag() => new(UiStrings.TagRecommended)
    {
        Foreground = WebSearchAccent,
        Background = StreamingBackground,
        ToolTip = UiStrings.TagRecommendedTooltip,
    };

    public static Tag CreateContextTag(int contextWindowTokens, ModelValueSource? source = null)
    {
        var badge = AiModelInfo.FormatTokensBadge(contextWindowTokens);
        var tip = UiStrings.TagContextTooltip(
            contextWindowTokens,
            source.HasValue ? ModelCatalogDisplayHelpers.GetSourceLabel(source.Value) : null);
        return new Tag(string.IsNullOrWhiteSpace(badge) ? "128K" : badge)
        {
            Background = MutedBackground,
            ToolTip = tip,
        };
    }

    public static Tag CreateVisionTag(ModelValueSource? source = null) => new(UiStrings.TagVision)
    {
        Icon = VisionCapability,
        Foreground = StreamingColor,
        Background = StreamingBackground,
        ToolTip = UiStrings.TagVisionTooltip(
            source.HasValue ? ModelCatalogDisplayHelpers.GetSourceLabel(source.Value) : null),
    };

    public static Tag CreateReasoningTag(ModelValueSource? source = null) => new(UiStrings.TagReasoning)
    {
        Icon = ReasoningCapability,
        Foreground = PinnedColor,
        Background = PinnedBackground,
        ToolTip = UiStrings.TagReasoningTooltip(
            source.HasValue ? ModelCatalogDisplayHelpers.GetSourceLabel(source.Value) : null),
    };

    /// <summary>
    /// Builds model row pills in fixed semantic order (max 4 pills):
    /// 1. Context window (e.g. 200K / 1M)
    /// 2. Vision (guaranteed whenever supported)
    /// 3. Reasoning (optional)
    /// 4. Status (Default / Disabled / Deprecated / Recommended)
    /// </summary>
    public static ITag[] CreateModelRowTags(ResolvedModelConfig resolved, bool showStatusTag = true)
    {
        var tags = new List<ITag>(4)
        {
            CreateContextTag(resolved.ContextWindowTokens.Value, resolved.ContextWindowTokens.Source),
        };

        if (resolved.SupportsVision.Value)
        {
            tags.Add(CreateVisionTag(resolved.SupportsVision.Source));
        }

        if (resolved.SupportsReasoning.Value)
        {
            tags.Add(CreateReasoningTag(resolved.SupportsReasoning.Source));
        }

        if (showStatusTag && tags.Count < 4)
        {
            if (resolved.IsDefault && resolved.IsDeprecated)
            {
                tags.Add(CreateDeprecatedTag(UiStrings.TagDefaultDeprecatedTooltip(resolved.DeprecatedNote)));
            }
            else if (resolved.IsDefault)
            {
                tags.Add(CreateDefaultTag());
            }
            else if (resolved.IsDeprecated)
            {
                tags.Add(CreateDeprecatedTag(resolved.DeprecatedNote));
            }
            else if (!resolved.IsEnabled && resolved.IsRecommended)
            {
                tags.Add(CreateRecommendedTag());
            }
            else if (!resolved.IsEnabled)
            {
                tags.Add(CreateDisabledTag());
            }
        }

        return [.. tags];
    }

    public static Tag CreateSemanticTag(
        string text,
        OptionalColor foreground,
        OptionalColor background,
        IconInfo? icon = null,
        string? toolTip = null)
    {
        var tag = new Tag(text)
        {
            Foreground = foreground,
            Background = background,
        };
        if (icon is not null)
        {
            tag.Icon = icon;
        }

        if (!string.IsNullOrWhiteSpace(toolTip))
        {
            tag.ToolTip = toolTip;
        }

        return tag;
    }

    public static Tag CreateModelTag(string? providerId, string? model, ProviderConfig? cfg = null)
    {
        var label = string.IsNullOrWhiteSpace(model)
            ? (cfg?.GetShortDisplayTag() ?? AiProviderMetadata.GetShortTagName(providerId))
            : ShortenModelName(model);
        var providerDisplay = cfg?.DisplayName
            ?? AiProviderMetadata.GetDefaultDisplayName(AiProviderMetadata.ParseProviderId(providerId));
        return new Tag(label)
        {
            Icon = GetModelIcon(providerId, model, cfg),
            ToolTip = $"{providerDisplay} / {model}",
        };
    }

    public static string ShortenModelName(string model)
    {
        var trimmed = model.Trim();
        if (trimmed.Length <= 22)
        {
            return trimmed;
        }

        return trimmed[..21] + "…";
    }

    public static string FormatShortTitle(string? title, int maxLen = 12)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return CoreStrings.DefaultAiChatTitle;
        }

        var trimmed = title.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..(maxLen - 1)] + "…";
    }

    public static string FormatElapsedSeconds(long elapsedMs) =>
        (elapsedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "s";
}
