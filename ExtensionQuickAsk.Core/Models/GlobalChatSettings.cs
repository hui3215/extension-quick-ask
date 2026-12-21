using ExtensionQuickAsk.Core.Localization;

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

    public bool AutoScrollDuringStreaming { get; init; } = true;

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

    public bool AllowRemoteImageLoading { get; init; } = true;

    public static GlobalChatSettings Default => new();

    public static string GetDefaultSystemPrompt() => CoreStrings.DefaultSystemPrompt;

    public static bool IsBuiltInDefaultSystemPrompt(string? value) =>
        CoreStrings.IsBuiltInDefaultSystemPrompt(value);
}
