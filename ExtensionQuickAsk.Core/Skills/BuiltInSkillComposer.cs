using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Skills;

/// <summary>
/// Dynamically composes internal built-in skills into two prompt-cache-friendly sections:
/// <list type="bullet">
///   <item><description><c>StableCoreBlock</c> (Layer 1): compact, byte-stable core guidance conditioned only on active feature flags.</description></item>
///   <item><description><c>DynamicReferenceBlock</c> (Layer 2): deep syntax reference modules attached only when the current turn's prompt or active web tools match their triggers and token budget allows.</description></item>
/// </list>
/// </summary>
public static class BuiltInSkillComposer
{
    public static ComposedSkillPrompt Compose(
        SkillResolutionContext context,
        BuiltInSkillRegistry? registry = null,
        SkillBudgetOptions? budget = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var effectiveRegistry = registry ?? BuiltInSkillRegistry.Default;
        var effectiveBudget = budget ?? SkillBudgetOptions.Default;

        if (effectiveRegistry.AllSkills.Count == 0)
        {
            return ComposedSkillPrompt.Empty;
        }

        bool EvalFlag(string flag) => EvaluateFlag(flag, context);

        var coreSections = new List<string>();
        var dynamicCandidates = new List<(int SkillPriority, int TopicPriority, string SkillId, BuiltInSkillTopic Topic, string EvaluatedBody)>();
        var activeSkillIds = new List<string>();

        foreach (var skill in effectiveRegistry.AllSkills)
        {
            if (!AreAllRequiredFlagsSatisfied(skill.RequiredFlags, EvalFlag))
            {
                continue;
            }

            var matchedTopicsForSkill = new List<(BuiltInSkillTopic Topic, string Body)>();
            foreach (var topic in skill.Topics)
            {
                if (!AreAllRequiredFlagsSatisfied(topic.RequiredFlags, EvalFlag))
                {
                    continue;
                }

                if (!MatchesTopicTriggers(topic, context))
                {
                    continue;
                }

                var evaluatedTopicBody = SkillFrontmatterParser.EvaluateConditionalBlocks(topic.BodyMarkdown, EvalFlag);
                if (!string.IsNullOrWhiteSpace(evaluatedTopicBody))
                {
                    matchedTopicsForSkill.Add((topic, evaluatedTopicBody));
                }
            }

            if (skill.Activation == SkillActivationMode.Conditional && matchedTopicsForSkill.Count == 0)
            {
                continue;
            }

            var evaluatedCore = SkillFrontmatterParser.EvaluateConditionalBlocks(skill.CoreBodyMarkdown, EvalFlag);
            if (!string.IsNullOrWhiteSpace(evaluatedCore))
            {
                coreSections.Add(evaluatedCore);
            }

            if (!string.IsNullOrWhiteSpace(evaluatedCore) || matchedTopicsForSkill.Count > 0)
            {
                activeSkillIds.Add(skill.Id);
            }

            foreach (var (topic, body) in matchedTopicsForSkill)
            {
                dynamicCandidates.Add((skill.Priority, topic.Priority, skill.Id, topic, body));
            }
        }

        var stableCore = JoinWithinCharBudget(coreSections, effectiveBudget.MaxCoreChars);

        string? dynamicBlock = null;
        var activeTopicIds = new List<string>();
        var allowDynamic = context.ModelContextWindowTokens <= 0 ||
                           context.ModelContextWindowTokens > effectiveBudget.MinContextWindowForDynamicTokens;

        if (allowDynamic && dynamicCandidates.Count > 0 && effectiveBudget.MaxDynamicChars > 0)
        {
            dynamicCandidates.Sort(static (a, b) =>
            {
                var cmp = a.SkillPriority.CompareTo(b.SkillPriority);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.TopicPriority.CompareTo(b.TopicPriority);
                if (cmp != 0)
                {
                    return cmp;
                }

                return StringComparer.OrdinalIgnoreCase.Compare(a.Topic.Id, b.Topic.Id);
            });

            var dynamicSb = new StringBuilder();
            foreach (var item in dynamicCandidates)
            {
                var separatorLen = dynamicSb.Length > 0 ? 2 : 0;
                if (dynamicSb.Length + separatorLen + item.EvaluatedBody.Length > effectiveBudget.MaxDynamicChars)
                {
                    continue;
                }

                if (dynamicSb.Length > 0)
                {
                    dynamicSb.Append("\n\n");
                }

                dynamicSb.Append(item.EvaluatedBody);
                activeTopicIds.Add($"{item.SkillId}/{item.Topic.Id}");
            }

            if (dynamicSb.Length > 0)
            {
                dynamicBlock = dynamicSb.ToString();
            }
        }

        var totalChars = (stableCore?.Length ?? 0) + (dynamicBlock?.Length ?? 0);
        if (totalChars == 0)
        {
            return ComposedSkillPrompt.Empty;
        }

        return new ComposedSkillPrompt(
            StableCoreBlock: stableCore,
            DynamicReferenceBlock: dynamicBlock,
            ActiveSkillIds: activeSkillIds,
            ActiveTopicIds: activeTopicIds,
            EstimatedChars: totalChars,
            EstimatedTokens: ContextWindowBuilder.EstimateTokens(totalChars));
    }

    public static bool EvaluateFlag(string flagName, SkillResolutionContext context)
    {
        if (string.IsNullOrWhiteSpace(flagName))
        {
            return true;
        }

        var trimmed = flagName.Trim();
        var negate = trimmed[0] == '!';
        var key = negate ? trimmed[1..].Trim() : trimmed;

        var rawValue = key.ToLowerInvariant() switch
        {
            "adaptiveprose" => context.RenderFlags.EnableAdaptiveProseRendering,
            "vitepressmac" => context.RenderFlags.CodeBlockStyle == CodeBlockStyle.VitePressMac,
            "fluentcodecard" => context.RenderFlags.EnableFluentCodeCard,
            "codelinenumbers" => context.RenderFlags.ShowCodeLineNumbers,
            "mermaid" => context.MermaidMode != MermaidRenderMode.Off && context.RenderFlags.EnableNativeMermaidEngine,
            "mermaidlenient" => context.RenderFlags.EnableMermaidLenientMode,
            "nativemath" => context.RenderFlags.EnableNativeMathRendering,
            "citationpills" => context.RenderFlags.EnableCitationPills,
            "webtools" => context.HasActiveWebTools,
            "remoteimages" => context.AllowRemoteImageLoading,
            _ => false,
        };

        return negate ? !rawValue : rawValue;
    }

    private static bool AreAllRequiredFlagsSatisfied(IReadOnlyList<string> requiredFlags, Func<string, bool> flagEvaluator)
    {
        for (var i = 0; i < requiredFlags.Count; i++)
        {
            if (!SkillFrontmatterParser.EvaluateFlagExpression(requiredFlags[i], flagEvaluator))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchesTopicTriggers(BuiltInSkillTopic topic, SkillResolutionContext context)
    {
        if (topic.TriggerWhenWebToolsActive && context.HasActiveWebTools)
        {
            return true;
        }

        var prompt = context.LatestUserPrompt;
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return false;
        }

        for (var i = 0; i < topic.TriggerSubstrings.Count; i++)
        {
            var token = topic.TriggerSubstrings[i];
            if (!string.IsNullOrEmpty(token) && prompt.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (topic.TriggerEnglishWords.Count == 0)
        {
            return false;
        }

        // Fast ASCII word-boundary matching so short keywords never false-trigger inside unrelated words
        var wordSet = new HashSet<string>(topic.TriggerEnglishWords, StringComparer.OrdinalIgnoreCase);
        var span = prompt.AsSpan();
        var wordStart = -1;
        for (var i = 0; i <= span.Length; i++)
        {
            var isWordChar = i < span.Length && (char.IsAsciiLetterOrDigit(span[i]) || span[i] is '-' or '_');
            if (isWordChar)
            {
                if (wordStart < 0)
                {
                    wordStart = i;
                }
            }
            else if (wordStart >= 0)
            {
                var word = prompt.Substring(wordStart, i - wordStart);
                if (wordSet.Contains(word))
                {
                    return true;
                }

                wordStart = -1;
            }
        }

        return false;
    }

    private static string? JoinWithinCharBudget(List<string> sections, int maxChars)
    {
        if (sections.Count == 0 || maxChars <= 0)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var section in sections)
        {
            if (string.IsNullOrWhiteSpace(section))
            {
                continue;
            }

            if (sb.Length == 0)
            {
                if (section.Length <= maxChars)
                {
                    sb.Append(section);
                }
                else
                {
                    sb.Append(TruncateCleanly(section, maxChars));
                }

                continue;
            }

            if (sb.Length + 2 + section.Length > maxChars)
            {
                break;
            }

            sb.Append("\n\n").Append(section);
        }

        return sb.Length == 0 ? null : sb.ToString();
    }

    private static string TruncateCleanly(string text, int maxChars)
    {
        if (text.Length <= maxChars)
        {
            return text;
        }

        var cut = text.LastIndexOf('\n', maxChars);
        if (cut < maxChars / 2)
        {
            cut = maxChars;
        }

        return text[..cut].TrimEnd();
    }
}
