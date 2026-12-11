using System.Globalization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Services;

internal static class IconCatalog
{
    public static IconInfo AppBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\ai-chat-light.svg", @"Assets\Icons\ai-chat-dark.svg");

    public static IconInfo OpenAiBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\openai-light.svg", @"Assets\Icons\openai-dark.svg");

    public static IconInfo AnthropicBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\anthropic-light.svg", @"Assets\Icons\anthropic-dark.svg");

    public static IconInfo DeepSeekBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\deepseek-light.svg", @"Assets\Icons\deepseek-dark.svg");

    public static IconInfo GeminiBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\gemini-light.svg", @"Assets\Icons\gemini-dark.svg");

    public static IconInfo ZhipuBrand { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\zhipu-light.svg", @"Assets\Icons\zhipu-dark.svg");

    // Custom dual-theme Fluent SVG icons (zero emojis)
    public static IconInfo QuickAsk { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\quickask-light.svg", @"Assets\Icons\quickask-dark.svg");

    public static IconInfo TestConnection { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\plug-light.svg", @"Assets\Icons\plug-dark.svg");

    public static IconInfo VisionCapability { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\vision-light.svg", @"Assets\Icons\vision-dark.svg");

    public static IconInfo AttachFile { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\attach-light.svg", @"Assets\Icons\attach-dark.svg");

    public static IconInfo AttachImage { get; } =
        IconHelpers.FromRelativePaths(@"Assets\Icons\image-light.svg", @"Assets\Icons\image-dark.svg");

    // Functional action icons (Segoe Fluent Icons)
    public static IconInfo NewSession { get; } = new("\uE710");      // Add
    public static IconInfo Sessions { get; } = new("\uE8F2");        // ChatBubbles
    public static IconInfo ActiveTasks { get; } = new("\uE9D9");     // Diagnostic / Activity
    public static IconInfo ClearMessages { get; } = new("\uEA99");   // Erase
    public static IconInfo Delete { get; } = new("\uE74D");          // Delete
    public static IconInfo Settings { get; } = new("\uE713");        // Settings
    public static IconInfo ProviderConfig { get; } = new("\uE99A");  // AI Chip / Robot
    public static IconInfo SwitchModel { get; } = new("\uE8AB");     // Switch
    public static IconInfo ModelList { get; } = new("\uE8FD");       // BulletedList
    public static IconInfo SyncModels { get; } = new("\uE895");      // Sync
    public static IconInfo Edit { get; } = new("\uE70F");            // Edit pencil
    public static IconInfo ToggleEnabled { get; } = new("\uF19E");   // Toggle switch
    public static IconInfo Clipboard { get; } = new("\uE77F");       // Paste / Clipboard
    public static IconInfo Stop { get; } = new("\uE71A");            // Stop
    public static IconInfo ContinuePlay { get; } = new("\uE768");    // Play
    public static IconInfo Regenerate { get; } = new("\uE72C");      // Refresh
    public static IconInfo Copy { get; } = new("\uE8C8");            // Copy
    public static IconInfo CodeBlock { get; } = new("\uE943");       // Code
    public static IconInfo Export { get; } = new("\uEDE1");          // Export
    public static IconInfo History { get; } = new("\uE81C");         // History
    public static IconInfo Pin { get; } = new("\uE718");             // Pin
    public static IconInfo Unpin { get; } = new("\uE77A");           // Unpin
    public static IconInfo Rename { get; } = new("\uE8AC");          // Rename
    public static IconInfo SplitContext { get; } = new("\uE8B4");    // Split / New Context
    public static IconInfo FollowUp { get; } = new("\uE724");        // Send
    public static IconInfo CheckMark { get; } = new("\uE73E");       // CheckMark
    public static IconInfo ReasoningCapability { get; } = new("\uEA80"); // Lightbulb / Reasoning

    // Unified status icons (Segoe Fluent Icons — consistent across SessionsList, ChatSessionPage, ActiveTasksPage, Dock)
    public static IconInfo StatusStreaming { get; } = new("\uE895"); // Sync / Generating
    public static IconInfo StatusUnread { get; } = new("\uE734");    // Star / Unread highlight
    public static IconInfo StatusPaused { get; } = new("\uE769");    // Pause
    public static IconInfo StatusError { get; } = new("\uE7BA");     // Warning

    // Unified status colors
    public static OptionalColor StreamingColor { get; } = ColorHelpers.FromRgb(14, 165, 233);
    public static OptionalColor UnreadColor { get; } = ColorHelpers.FromRgb(34, 197, 94);
    public static OptionalColor PausedColor { get; } = ColorHelpers.FromRgb(245, 158, 11);
    public static OptionalColor ErrorColor { get; } = ColorHelpers.FromRgb(239, 68, 68);
    public static OptionalColor PinnedColor { get; } = ColorHelpers.FromRgb(168, 85, 247);
    public static OptionalColor MutedColor { get; } = ColorHelpers.FromRgb(148, 163, 184);

    public static IconInfo GetProviderIcon(string? providerId) => AiProviderMetadata.ParseProviderId(providerId) switch
    {
        AiProviderType.OpenAI => OpenAiBrand,
        AiProviderType.Anthropic => AnthropicBrand,
        AiProviderType.DeepSeek => DeepSeekBrand,
        AiProviderType.Gemini => GeminiBrand,
        AiProviderType.Zhipu => ZhipuBrand,
        _ => AppBrand,
    };

    public static IconInfo GetStatusOrProviderIcon(SessionRunStatus status, string? providerId) => status switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => StatusStreaming,
        SessionRunStatus.CompletedUnread => StatusUnread,
        SessionRunStatus.Paused => StatusPaused,
        SessionRunStatus.Error => StatusError,
        _ => GetProviderIcon(providerId),
    };

    public static Tag? CreateStatusTag(SessionRunStatus status, ChatRuntimeSnapshot? live = null) => status switch
    {
        SessionRunStatus.Pending => new Tag("排队中")
        {
            Icon = StatusStreaming,
            Foreground = StreamingColor,
        },
        SessionRunStatus.Streaming => new Tag(live is not null
            ? $"生成中 · {live.TotalGeneratedChars}字"
            : "生成中")
        {
            Icon = StatusStreaming,
            Foreground = StreamingColor,
        },
        SessionRunStatus.CompletedUnread => new Tag("新回复")
        {
            Icon = StatusUnread,
            Foreground = UnreadColor,
        },
        SessionRunStatus.Paused => new Tag("已暂停")
        {
            Icon = StatusPaused,
            Foreground = PausedColor,
        },
        SessionRunStatus.Error => new Tag("异常")
        {
            Icon = StatusError,
            Foreground = ErrorColor,
        },
        _ => null,
    };

    public static Tag CreateModelTag(string? providerId, string? model)
    {
        var label = string.IsNullOrWhiteSpace(model)
            ? AiProviderMetadata.GetShortTagName(providerId)
            : ShortenModelName(model);
        return new Tag(label)
        {
            ToolTip = $"{AiProviderMetadata.GetDefaultDisplayName(AiProviderMetadata.ParseProviderId(providerId))} / {model}",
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
            return "AI 对话";
        }

        var trimmed = title.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..(maxLen - 1)] + "…";
    }

    public static string FormatElapsedSeconds(long elapsedMs) =>
        (elapsedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + "s";
}
