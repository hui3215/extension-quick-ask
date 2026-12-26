using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Target PowerToys Command Palette <c>MainListRanker.RankTier</c> achieved by formatting
/// the fallback item's <c>Title</c> and <c>Subtitle</c>.
/// </summary>
public enum FallbackRankTargetTier
{
    Hidden = 0,
    FallbackFloor = 1,
    AcronymWordBoundary = 3,
    Prefix = 4,
}

public sealed record FallbackPresentation(
    string Title,
    string Subtitle,
    bool ShouldHide,
    FallbackRankTargetTier TargetTier,
    QueryIntentResult Intent);

/// <summary>
/// Maps a parsed query, intent classification, and user ranking preferences into the exact
/// <c>Title</c> and <c>Subtitle</c> needed to place the QuickAsk fallback at the intended
/// PowerToys Command Palette <c>MainListRanker</c> tier.
/// </summary>
public static class FallbackPresentationFormatter
{
    public static FallbackPresentation FormatChat(
        string rawQuery,
        ParsedQuickPrompt parsed,
        string providerShort,
        string model,
        string webHint,
        FallbackRankingMode rankingMode,
        NonAiFallbackBehavior nonAiBehavior)
    {
        var singleLineRaw = NormalizeSingleLine(rawQuery);
        if (string.IsNullOrEmpty(singleLineRaw))
        {
            return new FallbackPresentation(
                Title: string.Empty,
                Subtitle: string.Empty,
                ShouldHide: true,
                TargetTier: FallbackRankTargetTier.Hidden,
                Intent: new QueryIntentResult(QueryIntentLevel.Low, QueryIntentReason.Empty));
        }

        var intent = QueryIntentClassifier.Classify(singleLineRaw, parsed);
        var targetTier = ResolveTargetTier(intent.Level, rankingMode, nonAiBehavior);

        if (targetTier == FallbackRankTargetTier.Hidden)
        {
            return new FallbackPresentation(
                Title: string.Empty,
                Subtitle: string.Empty,
                ShouldHide: true,
                TargetTier: FallbackRankTargetTier.Hidden,
                Intent: intent);
        }

        if (targetTier == FallbackRankTargetTier.FallbackFloor)
        {
            // Omit the query from both Title and Subtitle so CmdPal MainListRanker places
            // this item at RankTier.FallbackFloor (Tier 1), cleanly below Apps, WinGet, Run, and WebSearch.
            return new FallbackPresentation(
                Title: CoreStrings.FallbackAskLabel,
                Subtitle: CoreStrings.FallbackAskDemotedSubtitle(providerShort, model, webHint),
                ShouldHide: false,
                TargetTier: FallbackRankTargetTier.FallbackFloor,
                Intent: intent);
        }

        var defaultSubtitle = CoreStrings.FallbackAskDefaultSubtitle(providerShort, model, webHint);

        if (targetTier == FallbackRankTargetTier.Prefix)
        {
            // Keep the untruncated single-line raw query at index 0 so CmdPal's
            // titleSpan.StartsWith(query, OrdinalIgnoreCase) deterministically earns RankTier.Prefix (Tier 4),
            // outranking WinGet (Tier 3), Run (Tier 2), and WebSearch (Tier 2).
            var tagLabel = !string.IsNullOrWhiteSpace(parsed.PresetTitle)
                ? parsed.PresetTitle
                : parsed.ForceAttachClipboard
                    ? CoreStrings.FallbackClipboardTag
                    : null;

            return new FallbackPresentation(
                Title: CoreStrings.FallbackAskPrefixTitle(singleLineRaw, tagLabel),
                Subtitle: defaultSubtitle,
                ShouldHide: false,
                TargetTier: FallbackRankTargetTier.Prefix,
                Intent: intent);
        }

        // AcronymWordBoundary (Tier 3): place the untruncated query immediately after a non-alphanumeric
        // separator ("：" in zh-CN, ": " in en-US) so MatchesWordBoundaryOrAcronym earns Tier 3 —
        // staying below Exact (Tier 5) / Prefix (Tier 4) apps while competing alongside WinGet.
        var classicPrefix = !string.IsNullOrWhiteSpace(parsed.PresetTitle)
            ? $"[{parsed.PresetTitle}] "
            : parsed.ForceAttachClipboard
                ? CoreStrings.FallbackClipboardPrefix
                : string.Empty;

        var wordBoundaryQuery = string.IsNullOrEmpty(classicPrefix)
            ? singleLineRaw
            : (string.IsNullOrWhiteSpace(parsed.CleanPrompt) ? CoreStrings.FallbackAnalyzeClipboard : NormalizeSingleLine(parsed.CleanPrompt));

        return new FallbackPresentation(
            Title: CoreStrings.FallbackAskWordBoundaryTitle(classicPrefix, wordBoundaryQuery),
            Subtitle: defaultSubtitle,
            ShouldHide: false,
            TargetTier: FallbackRankTargetTier.AcronymWordBoundary,
            Intent: intent);
    }

    public static string FormatActionTitle(
        string rawQuery,
        QuickActionKind actionKind,
        string classicShortSummary,
        FallbackRankingMode rankingMode)
    {
        var singleLineRaw = NormalizeSingleLine(rawQuery);
        if (rankingMode == FallbackRankingMode.Classic || string.IsNullOrEmpty(singleLineRaw))
        {
            return actionKind switch
            {
                QuickActionKind.OpenMemories => CoreStrings.FallbackActionOpenMemoriesTitle,
                QuickActionKind.Remember => CoreStrings.FallbackActionSaveMemoryClassicTitle(classicShortSummary),
                QuickActionKind.OpenTodos => CoreStrings.FallbackActionOpenTodosTitle,
                QuickActionKind.AddTodo => CoreStrings.FallbackActionNewTodoClassicTitle(classicShortSummary),
                _ => singleLineRaw,
            };
        }

        // Smart & AlwaysPrioritize: start Title with raw query (e.g. "/todo 买牛奶 — 新建待办")
        // so explicit slash commands reliably earn RankTier.Prefix (Tier 4) above WinGet/Run/WebSearch.
        var actionLabel = actionKind switch
        {
            QuickActionKind.OpenMemories => CoreStrings.FallbackActionOpenMemoriesTitle,
            QuickActionKind.Remember => CoreStrings.FallbackActionSaveMemoryLabel,
            QuickActionKind.OpenTodos => CoreStrings.FallbackActionOpenTodosTitle,
            QuickActionKind.AddTodo => CoreStrings.FallbackActionNewTodoLabel,
            _ => CoreStrings.FallbackAskLabel,
        };

        return CoreStrings.FallbackPrefixActionTitle(singleLineRaw, actionLabel);
    }

    public static FallbackRankTargetTier ResolveTargetTier(
        QueryIntentLevel intentLevel,
        FallbackRankingMode rankingMode,
        NonAiFallbackBehavior nonAiBehavior) =>
        rankingMode switch
        {
            FallbackRankingMode.AlwaysPrioritize => FallbackRankTargetTier.Prefix,
            FallbackRankingMode.Classic => FallbackRankTargetTier.AcronymWordBoundary,
            _ => intentLevel switch
            {
                QueryIntentLevel.Explicit or QueryIntentLevel.High => FallbackRankTargetTier.Prefix,
                QueryIntentLevel.Medium => FallbackRankTargetTier.AcronymWordBoundary,
                _ => nonAiBehavior == NonAiFallbackBehavior.Hide
                    ? FallbackRankTargetTier.Hidden
                    : FallbackRankTargetTier.FallbackFloor,
            },
        };

    public static string NormalizeSingleLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        if (!trimmed.Contains('\r') && !trimmed.Contains('\n'))
        {
            return trimmed;
        }

        return trimmed
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ');
    }
}
