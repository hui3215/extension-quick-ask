using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Skills;

public enum SkillActivationMode
{
    Always = 0,
    Conditional = 1,
}

public sealed record BuiltInSkillTopic(
    string Id,
    string Title,
    string Description,
    int Priority,
    IReadOnlyList<string> RequiredFlags,
    IReadOnlyList<string> TriggerSubstrings,
    IReadOnlyList<string> TriggerEnglishWords,
    bool TriggerWhenWebToolsActive,
    string BodyMarkdown);

public sealed record BuiltInSkillDefinition(
    string Id,
    string Name,
    string Version,
    string Description,
    int Priority,
    SkillActivationMode Activation,
    IReadOnlyList<string> RequiredFlags,
    string CoreBodyMarkdown,
    IReadOnlyList<BuiltInSkillTopic> Topics);

public sealed record SkillResolutionContext(
    RenderFeatureFlags RenderFlags,
    MermaidRenderMode MermaidMode,
    bool HasActiveWebTools,
    string? LatestUserPrompt,
    int ModelContextWindowTokens = 128_000,
    bool AllowRemoteImageLoading = true)
{
    public static SkillResolutionContext FromSettings(
        GlobalChatSettings settings,
        bool hasActiveWebTools,
        string? latestUserPrompt,
        int modelContextWindowTokens = 128_000)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new SkillResolutionContext(
            RenderFlags: settings.GetRenderFeatureFlags(),
            MermaidMode: settings.MermaidRenderMode,
            HasActiveWebTools: hasActiveWebTools,
            LatestUserPrompt: latestUserPrompt,
            ModelContextWindowTokens: modelContextWindowTokens,
            AllowRemoteImageLoading: settings.AllowRemoteImageLoading);
    }
}

public sealed record SkillBudgetOptions(
    int MaxCoreChars = 2_400,
    int MaxDynamicChars = 3_600,
    int MinContextWindowForDynamicTokens = 8_192)
{
    public static SkillBudgetOptions Default { get; } = new();
}

public sealed record ComposedSkillPrompt(
    string? StableCoreBlock,
    string? DynamicReferenceBlock,
    IReadOnlyList<string> ActiveSkillIds,
    IReadOnlyList<string> ActiveTopicIds,
    int EstimatedChars,
    int EstimatedTokens)
{
    public static ComposedSkillPrompt Empty { get; } = new(
        StableCoreBlock: null,
        DynamicReferenceBlock: null,
        ActiveSkillIds: [],
        ActiveTopicIds: [],
        EstimatedChars: 0,
        EstimatedTokens: 0);

    public bool HasAnyContent =>
        !string.IsNullOrWhiteSpace(StableCoreBlock) ||
        !string.IsNullOrWhiteSpace(DynamicReferenceBlock);
}
