using System.Collections.Generic;
using System.Globalization;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Services;

internal static class IconCatalog
{
    // Dual-theme brand SVG icons (app brand + 5 AI providers)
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

    // Functional icons aligned to native Windows 11 Segoe Fluent Icons
    public static IconInfo QuickAsk { get; } = new("\uE945");        // LightningBolt
    public static IconInfo TestConnection { get; } = new("\uE839");  // NetworkTower
    public static IconInfo VisionCapability { get; } = new("\uE7B3"); // View / Eye
    public static IconInfo AttachFile { get; } = new("\uE723");      // Attach
    public static IconInfo AttachImage { get; } = new("\uE91B");     // Photo2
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
    public static IconInfo TemplateSlash { get; } = new("\uE756");   // CommandPrompt / Slash
    public static IconInfo TokenStats { get; } = new("\uE9D2");      // BarChart4 / Token usage stats
    public static IconInfo Memory { get; } = new("\uE8F1");          // Library / Long-term memory
    public static IconInfo TodoList { get; } = new("\uE9D5");        // Checklist / Todo list
    public static IconInfo TodoUnchecked { get; } = new("\uE739");   // Checkbox
    public static IconInfo TodoChecked { get; } = new("\uE73A");     // CheckboxComposite
    public static IconInfo Calendar { get; } = new("\uE787");        // Calendar / Due date
    public static IconInfo PriorityFlag { get; } = new("\uE7C1");    // Flag / Priority
    public static IconInfo CategoryTag { get; } = new("\uE8EC");     // Tag / Category
    public static IconInfo ReminderBell { get; } = new("\uEA8F");    // Ringer / Reminder
    public static IconInfo Import { get; } = new("\uE8B5");          // Import
    public static IconInfo AiSparkle { get; } = new("\uEA80");       // Lightbulb / AI Extract
    public static IconInfo Clock { get; } = new("\uE823");           // Recent / Clock
    public static IconInfo WebSearch { get; } = new("\uE774");       // Globe / Web Search
    public static IconInfo Tools { get; } = new("\uEC7A");           // DeveloperTools / AI Tools

    // Unified status icons (Segoe Fluent Icons)
    public static IconInfo StatusStreaming { get; } = new("\uE895"); // Sync / Generating
    public static IconInfo StatusUnread { get; } = new("\uE734");    // Star / Unread highlight
    public static IconInfo StatusPaused { get; } = new("\uE769");    // Pause
    public static IconInfo StatusError { get; } = new("\uE7BA");     // Warning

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

    // Subtle provider page accents
    public static OptionalColor OpenAiAccent { get; } = ColorHelpers.FromRgb(16, 137, 105);
    public static OptionalColor AnthropicAccent { get; } = ColorHelpers.FromRgb(196, 114, 72);
    public static OptionalColor DeepSeekAccent { get; } = ColorHelpers.FromRgb(58, 114, 224);
    public static OptionalColor GeminiAccent { get; } = ColorHelpers.FromRgb(66, 133, 244);
    public static OptionalColor ZhipuAccent { get; } = ColorHelpers.FromRgb(94, 106, 210);

    // Feature page accents (Fluent 2 harmonized)
    public static OptionalColor TokenUsageAccent { get; } = ColorHelpers.FromRgb(0, 130, 114);
    public static OptionalColor MemoryAccent { get; } = ColorHelpers.FromRgb(135, 100, 184);
    public static OptionalColor TodoAccent { get; } = ColorHelpers.FromRgb(0, 120, 212);
    public static OptionalColor WebSearchAccent { get; } = ColorHelpers.FromRgb(14, 138, 168);

    public static IconInfo GetProviderIcon(string? providerId)
    {
        if (!AiProviderMetadata.IsBuiltInProviderId(providerId) && !string.IsNullOrWhiteSpace(providerId))
        {
            return ProviderConfig;
        }

        return AiProviderMetadata.ParseProviderId(providerId) switch
        {
            AiProviderType.OpenAI => OpenAiBrand,
            AiProviderType.Anthropic => AnthropicBrand,
            AiProviderType.DeepSeek => DeepSeekBrand,
            AiProviderType.Gemini => GeminiBrand,
            AiProviderType.Zhipu => ZhipuBrand,
            _ => AppBrand,
        };
    }

    public static OptionalColor GetProviderAccentColor(string? providerId)
    {
        if (!AiProviderMetadata.IsBuiltInProviderId(providerId) && !string.IsNullOrWhiteSpace(providerId))
        {
            return StreamingColor;
        }

        return AiProviderMetadata.ParseProviderId(providerId) switch
        {
            AiProviderType.OpenAI => OpenAiAccent,
            AiProviderType.Anthropic => AnthropicAccent,
            AiProviderType.DeepSeek => DeepSeekAccent,
            AiProviderType.Gemini => GeminiAccent,
            AiProviderType.Zhipu => ZhipuAccent,
            _ => StreamingColor,
        };
    }

    public static OptionalColor GetPageAccentColor(SessionRunStatus status, string? providerId) => status switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => StreamingColor,
        SessionRunStatus.Error => ErrorColor,
        SessionRunStatus.Paused => PausedColor,
        SessionRunStatus.CompletedUnread => UnreadColor,
        _ => GetProviderAccentColor(providerId),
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
            Background = StreamingBackground,
        },
        SessionRunStatus.Streaming => new Tag(live is not null
            ? $"生成中 · {live.TotalGeneratedChars}字"
            : "生成中")
        {
            Icon = StatusStreaming,
            Foreground = StreamingColor,
            Background = StreamingBackground,
        },
        SessionRunStatus.CompletedUnread => new Tag("新回复")
        {
            Icon = StatusUnread,
            Foreground = UnreadColor,
            Background = UnreadBackground,
        },
        SessionRunStatus.Paused => new Tag("已暂停")
        {
            Icon = StatusPaused,
            Foreground = PausedColor,
            Background = PausedBackground,
        },
        SessionRunStatus.Error => new Tag("异常")
        {
            Icon = StatusError,
            Foreground = ErrorColor,
            Background = ErrorBackground,
        },
        _ => null,
    };

    public static Tag CreatePinnedTag() => new("置顶")
    {
        Icon = Pin,
        Foreground = PinnedColor,
        Background = PinnedBackground,
    };

    public static Tag CreateDefaultTag() => new("默认")
    {
        Foreground = UnreadColor,
        Background = UnreadBackground,
    };

    public static Tag CreateDisabledTag() => new("已停用")
    {
        Foreground = MutedColor,
        Background = MutedBackground,
    };

    public static Tag CreateDeprecatedTag(string? toolTip = null) => new("已弃用")
    {
        Icon = StatusError,
        Foreground = PausedColor,
        Background = PausedBackground,
        ToolTip = string.IsNullOrWhiteSpace(toolTip) ? "该模型已被厂商标为弃用" : toolTip,
    };

    public static Tag CreateRecommendedTag() => new("推荐")
    {
        Foreground = WebSearchAccent,
        Background = StreamingBackground,
        ToolTip = "来自模型目录的推荐模型",
    };

    public static Tag CreateContextTag(int contextWindowTokens, ModelValueSource? source = null)
    {
        var badge = AiModelInfo.FormatTokensBadge(contextWindowTokens);
        var tip = source.HasValue
            ? $"上下文窗口 {contextWindowTokens:N0} tokens（{ModelCatalogDisplayHelpers.GetSourceLabel(source.Value)}）"
            : $"上下文窗口 {contextWindowTokens:N0} tokens";
        return new Tag(string.IsNullOrWhiteSpace(badge) ? "128K" : badge)
        {
            Background = MutedBackground,
            ToolTip = tip,
        };
    }

    public static Tag CreateVisionTag(ModelValueSource? source = null) => new("视觉")
    {
        Icon = VisionCapability,
        Foreground = StreamingColor,
        Background = StreamingBackground,
        ToolTip = source.HasValue
            ? $"支持视觉与多模态理解（{ModelCatalogDisplayHelpers.GetSourceLabel(source.Value)}）"
            : "支持视觉与多模态理解",
    };

    public static Tag CreateReasoningTag(ModelValueSource? source = null) => new("推理")
    {
        Icon = ReasoningCapability,
        Foreground = PinnedColor,
        Background = PinnedBackground,
        ToolTip = source.HasValue
            ? $"支持深度推理（{ModelCatalogDisplayHelpers.GetSourceLabel(source.Value)}）"
            : "支持深度推理",
    };

    /// <summary>
    /// Builds model row pills in fixed semantic order (max 4 pills):
    /// 1. Context window (e.g. 200K / 1M)
    /// 2. Vision ("视觉", guaranteed whenever supported)
    /// 3. Reasoning ("推理", optional)
    /// 4. Status ("默认" / "已停用" / "已弃用" / "推荐")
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
                tags.Add(CreateDeprecatedTag(
                    string.IsNullOrWhiteSpace(resolved.DeprecatedNote)
                        ? "当前默认模型已弃用，建议切换至推荐模型"
                        : $"当前默认模型已弃用：{resolved.DeprecatedNote}"));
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
