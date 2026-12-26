using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;

namespace ExtensionQuickAsk.Core.Models;

public enum MermaidRenderMode
{
    Off = 0,
    LocalOnly = 1,
    LocalWithOnlineFallback = 2,
    OnlineOnly = 3,
}

public enum DesktopNotificationMode
{
    All = 0,
    ErrorsOnly = 1,
    Muted = 2,
}

public enum FallbackRankingMode
{
    Smart = 0,
    AlwaysPrioritize = 1,
    Classic = 2,
}

public enum NonAiFallbackBehavior
{
    DemoteToBottom = 0,
    Hide = 1,
}

public sealed record GlobalChatSettings
{
    public AppLanguagePreference Language { get; init; } = AppLanguagePreference.Auto;

    public string DefaultProviderId { get; init; } = AiProviderMetadata.OpenAiId;

    public string DefaultSystemPrompt { get; init; } = CoreStrings.DefaultSystemPrompt;

    public double Temperature { get; init; } = 0.7;

    public int TimeoutSeconds { get; init; } = 120;

    public string HttpProxy { get; init; } = string.Empty;

    public int MaxContextTurns { get; init; } = 10;

    public int MaxRenderedTurns { get; init; } = 8;

    public int StreamThrottleMs { get; init; } = 100;

    public bool EnableDesktopNotifications { get; init; } = true;

    public DesktopNotificationMode NotificationMode { get; init; } = DesktopNotificationMode.All;

    public bool SilentDesktopNotifications { get; init; }

    public bool HideAfterCopy { get; init; } = true;

    public bool CollapseReasoningWhenDone { get; init; } = true;

    public MermaidRenderMode MermaidRenderMode { get; init; } = MermaidRenderMode.LocalOnly;

    public bool EnableLongTermMemory { get; init; } = true;

    public int MemoryMaxInjectItems { get; init; } = 8;

    public int MemoryMaxInjectChars { get; init; } = 1200;

    public bool EnableTodoReminders { get; init; } = true;

    public bool EnableTodoToolsInChat { get; init; } = true;

    public bool EnableWebSearchToolsInChat { get; init; } = true;

    public string WebSearchEngine { get; init; } = WebSearchEngineIds.Auto;

    public int WebSearchMaxResults { get; init; } = 5;

    public bool ShowEstimatedCostInTokenStats { get; init; } = true;

    public FallbackRankingMode FallbackRankingMode { get; init; } = FallbackRankingMode.Smart;

    public NonAiFallbackBehavior NonAiFallbackBehavior { get; init; } = NonAiFallbackBehavior.DemoteToBottom;

    public bool AllowRemoteImageLoading { get; init; } = true;

    // Rendering feature flags (Spec 12.6 — promoted to default enabled in M8)
    public bool EnableAdaptiveProseRendering { get; init; } = true;

    public bool EnableFluentCodeCard { get; init; } = true;

    public CodeBlockStyle CodeBlockStyle { get; init; } = CodeBlockStyle.VitePressMac;

    public bool ShowCodeLineNumbers { get; init; } = true;

    public bool EnableFluentReasoningPanel { get; init; } = true;

    public bool EnableCitationPills { get; init; } = true;

    public bool EnableNativeMermaidEngine { get; init; } = true;

    public bool EnableMermaidLenientMode { get; init; } = true;

    public bool EnableNativeMathRendering { get; init; } = true;

    // Developer Options (Spec 12.7)
    public bool ShowRenderDebugger { get; init; }

    public static GlobalChatSettings Default => new();

    public RenderFeatureFlags GetRenderFeatureFlags() => new(
        EnableAdaptiveProseRendering: EnableAdaptiveProseRendering,
        EnableFluentCodeCard: EnableFluentCodeCard,
        EnableFluentReasoningPanel: EnableFluentReasoningPanel,
        EnableCitationPills: EnableCitationPills,
        EnableNativeMermaidEngine: EnableNativeMermaidEngine,
        EnableMermaidLenientMode: EnableMermaidLenientMode,
        EnableNativeMathRendering: EnableNativeMathRendering,
        ShowRenderDebugger: ShowRenderDebugger,
        CodeBlockStyle: CodeBlockStyle,
        ShowCodeLineNumbers: ShowCodeLineNumbers);

    public static string GetDefaultSystemPrompt() => CoreStrings.DefaultSystemPrompt;

    public static bool IsBuiltInDefaultSystemPrompt(string? value) =>
        CoreStrings.IsBuiltInDefaultSystemPrompt(value);
}
