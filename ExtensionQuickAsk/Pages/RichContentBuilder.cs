using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Rendering.Mermaid;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed record RichBuildDiagnostics(
    double NormalizeMs,
    double SanitizeMs,
    double SegmentAndBuildMs,
    int TotalContentCount,
    int MarkdownSegmentCount,
    int AdaptiveProseCardCount,
    int AdaptiveElementCount,
    int FallbackBlockCount,
    int CodeCardCount,
    int ImageActionBarCount,
    int TotalAdaptiveCardJsonBytes,
    MarkdownNormalizationStats NormalizationStats,
    IReadOnlyList<SafeLinkDiagnostic> LinkDiagnostics,
    IReadOnlyList<MermaidBlockConfigDiagnostic> MermaidConfigDiagnostics,
    IReadOnlyList<string> AdaptiveCardJsonPayloads,
    RenderFeatureFlags EffectiveFlags);

internal sealed record MermaidBlockConfigDiagnostic(
    int BlockIndex,
    SanitizedMermaidConfig Config);

internal static class RichContentBuilder
{
    /// <summary>
    /// Prepares raw Markdown for direct <see cref="MarkdownContent"/> display:
    /// always enforces the mandatory link whitelist (Spec 12.2) and applies
    /// Markdown normalization (Spec 3.3) when enabled in feature flags.
    /// </summary>
    public static string PrepareProseForMarkdownContent(
        string? markdown,
        RenderFeatureFlags? flags = null)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return string.Empty;
        }

        var working = markdown;
        if (flags?.EnableAdaptiveProseRendering == true)
        {
            working = MarkdownNormalizer.Normalize(working).NormalizedMarkdown;
        }

        // Security policy (Spec 12.2): ALWAYS enforce link whitelist before handing Markdown to CmdPal
        return SafeLinkPolicy.SanitizeMarkdownLinks(working).SanitizedMarkdown;
    }

    public static List<IContent> BuildMarkdownWithHighlightedCode(
        AppServices services,
        string? markdown,
        bool includeImageActionBars = true,
        RenderFeatureFlags? flagsOverride = null,
        FluentCodeCardOptions? codeCardOptionsOverride = null,
        AdaptiveCardObjectPool? cardPool = null,
        IReadOnlyList<CitationSource>? citationSources = null,
        AssistantHeaderInfo? leadingHeader = null)
    {
        var (items, _) = BuildWithDiagnostics(
            services,
            markdown,
            includeImageActionBars,
            flagsOverride,
            codeCardOptionsOverride,
            collectPayloads: false,
            cardPool: cardPool,
            citationSources: citationSources,
            leadingHeader: leadingHeader);
        return items;
    }

    public static AssistantHeaderInfo BuildAssistantHeaderInfo(
        AppServices services,
        ChatSession session,
        ChatMessage? message,
        bool isStreaming = false)
    {
        var providerId = !string.IsNullOrWhiteSpace(message?.ProviderId) ? message!.ProviderId : session.ProviderId;
        var modelLabel = !string.IsNullOrWhiteSpace(message?.Model) ? message!.Model! : session.Model;
        var providerCfg = !string.IsNullOrWhiteSpace(providerId) ? services.Repository.GetProviderConfig(providerId) : null;
        var brandKey = ModelBrandResolver.ResolveModelBrandKey(modelLabel, providerCfg);
        var brandIconUri = services.GetBrandIconUri(brandKey);
        var metrics = isStreaming || message is null
            ? null
            : MarkdownConversationFormatter.FormatAssistantMetrics(message.ElapsedMs, message.Status, message.OutputTokens);
        return new AssistantHeaderInfo(modelLabel, brandIconUri, metrics);
    }

    public static IContent BuildStandaloneAssistantHeader(
        AssistantHeaderInfo header,
        AdaptiveCardObjectPool? cardPool = null,
        string? poolScope = null)
    {
        if (cardPool is null)
        {
            return new AssistantHeaderFormContent(header);
        }

        var scope = poolScope ?? $"{AppLocalization.CurrentLanguageTag}|{SystemThemeDetector.IsSystemDarkTheme()}";
        var key = StreamingBlockSplitter.ComputeBlockHash(
            $"{header.ModelLabel}|{header.BrandIconUri}|{header.MetricsText}",
            $"assthdr|{scope}");
        return cardPool.GetOrAdd(key, () => new AssistantHeaderFormContent(header));
    }

    public static IReadOnlyList<ExecutionTraceNode> BuildLiveTraceNodes(ChatRuntimeSnapshot? live)
    {
        if (live is null)
        {
            return [];
        }

        if (live.TraceNodes is { Count: > 0 })
        {
            return live.TraceNodes;
        }

        if (!string.IsNullOrWhiteSpace(live.CurrentReasoning))
        {
            var trimmed = live.CurrentReasoning.Trim();
            var isThinking = string.IsNullOrWhiteSpace(live.CurrentContent) &&
                             live.Status is SessionRunStatus.Pending or SessionRunStatus.Streaming;
            return
            [
                new ExecutionTraceNode
                {
                    Id = $"live_t_{live.ActiveMessageId}",
                    Kind = ExecutionTraceNodeKind.Thinking,
                    Status = isThinking ? ExecutionTraceStatus.Running : ExecutionTraceStatus.Completed,
                    Summary = ExecutionTraceHelper.ExtractThinkingHeadline(trimmed, isThinking),
                    DetailText = trimmed,
                    ElapsedMs = live.ElapsedMs,
                },
            ];
        }

        return [];
    }

    public static bool HasTraceOrReasoning(ChatRuntimeSnapshot? live, IReadOnlyList<ChatMessage> messages)
    {
        if (live is not null &&
            (!string.IsNullOrWhiteSpace(live.CurrentReasoning) || live.TraceNodes is { Count: > 0 }))
        {
            return true;
        }

        for (var i = 0; i < messages.Count; i++)
        {
            var m = messages[i];
            if (!string.IsNullOrWhiteSpace(m.ReasoningContent) || !string.IsNullOrWhiteSpace(m.ExecutionTraceJson))
            {
                return true;
            }
        }

        return false;
    }

    public static string BuildTraceUiStateSignature(
        IReadOnlyDictionary<long, bool>? reasoningExpandedOverrides,
        IReadOnlyDictionary<long, ExecutionTraceUiState>? traceUiStates)
    {
        var parts = new List<string>();
        if (reasoningExpandedOverrides is { Count: > 0 })
        {
            foreach (var kv in reasoningExpandedOverrides.OrderBy(static kv => kv.Key))
            {
                parts.Add($"r{kv.Key}:{(kv.Value ? 1 : 0)}");
            }
        }

        if (traceUiStates is { Count: > 0 })
        {
            foreach (var kv in traceUiStates.OrderBy(static kv => kv.Key))
            {
                parts.Add($"t{kv.Key}:{kv.Value.BuildSignature()}");
            }
        }

        return parts.Count == 0 ? string.Empty : string.Join('|', parts);
    }

    /// <summary>
    /// Builds a structured conversation turn list supporting unified Thinking &amp; Tool Execution
    /// Timeline panels, ChatGPT-layout Adaptive Prose Cards, Fluent/VitePress Code Cards,
    /// and Citation Source Pills with object-pool reference reuse.
    /// </summary>
    public static List<IContent> BuildStructuredMessages(
        AppServices services,
        ChatSession session,
        IReadOnlyList<ChatMessage> messages,
        GlobalChatSettings global,
        ConversationFormatOptions formatOptions,
        Func<string, MermaidCacheEntry> mermaidResolver,
        Func<string, string?> dataUriImageResolver,
        Func<RemoteImageRequest, RemoteImageResolution> remoteImageResolver,
        AdaptiveCardObjectPool? cardPool,
        IReadOnlyDictionary<long, bool>? reasoningExpandedOverrides,
        Action<long, bool>? onReasoningToggled,
        string? prefixBannerMarkdown = null,
        IDictionary<long, ExecutionTraceUiState>? traceUiStates = null,
        Action<long, ExecutionTraceUiState>? onTraceUiStateChanged = null)
    {
        var flags = global.GetRenderFeatureFlags();
        var items = new List<IContent>(messages.Count * 3);
        var themeTag = SystemThemeDetector.IsSystemDarkTheme() ? "d" : "l";

        if (!string.IsNullOrWhiteSpace(prefixBannerMarkdown))
        {
            items.Add(new MarkdownContent(PrepareProseForMarkdownContent(prefixBannerMarkdown, flags)));
        }

        var fluentCodeOpts = BuildEffectiveCodeCardOptions(services, flags);

        for (var msgIdx = 0; msgIdx < messages.Count; msgIdx++)
        {
            var msg = messages[msgIdx];
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.SystemDivider, StringComparison.Ordinal))
            {
                items.Add(new MarkdownContent(CoreStrings.MdContextResetBanner));
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.ContextSummary, StringComparison.Ordinal))
            {
                var summaryMd = MarkdownConversationFormatter.FormatMessagesSegment(
                    session,
                    [msg],
                    liveSnapshot: null,
                    mermaidResolver,
                    formatOptions,
                    dataUriImageResolver,
                    remoteImageResolver);
                items.AddRange(BuildMarkdownWithHighlightedCode(
                    services,
                    summaryMd,
                    includeImageActionBars: false,
                    flagsOverride: flags,
                    codeCardOptionsOverride: fluentCodeOpts,
                    cardPool: cardPool));
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                var normalizedUser = MarkdownImageProcessor.NormalizeForCmdPal(
                    msg.Content.Trim(),
                    MarkdownImageOptions.Default,
                    dataUriImageResolver,
                    remoteImageResolver);

                if (TrySplitCompactUserPrompt(normalizedUser, out var headerPrompt, out var trailingUserMd))
                {
                    var userKey = StreamingBlockSplitter.ComputeBlockHash(
                        headerPrompt,
                        $"userbar|{msg.Id}|{msg.TurnIndex}|{themeTag}");
                    IContent promptCard = cardPool is not null
                        ? cardPool.GetOrAdd(userKey, () => new UserPromptFormContent(services, msg.TurnIndex, headerPrompt))
                        : new UserPromptFormContent(services, msg.TurnIndex, headerPrompt);
                    items.Add(promptCard);

                    if (!string.IsNullOrWhiteSpace(trailingUserMd))
                    {
                        items.AddRange(BuildMarkdownWithHighlightedCode(
                            services,
                            trailingUserMd,
                            includeImageActionBars: true,
                            flagsOverride: flags,
                            codeCardOptionsOverride: fluentCodeOpts,
                            cardPool: cardPool));
                    }
                }
                else
                {
                    var userMd = MarkdownConversationFormatter.FormatMessagesSegment(
                        session,
                        [msg],
                        liveSnapshot: null,
                        mermaidResolver,
                        formatOptions,
                        dataUriImageResolver,
                        remoteImageResolver);
                    items.AddRange(BuildMarkdownWithHighlightedCode(
                        services,
                        userMd,
                        includeImageActionBars: true,
                        flagsOverride: flags,
                        codeCardOptionsOverride: fluentCodeOpts,
                        cardPool: cardPool));
                }

                continue;
            }

            // Assistant message
            var citations = CitationSourceExtractor.ExtractForTurn(messages, msg.TurnIndex);
            var headerInfo = BuildAssistantHeaderInfo(services, session, msg, isStreaming: false);

            // 1. Resolve trace nodes and prepare body markdown up front so the first Adaptive Prose
            // segment can be merged directly beneath the timeline card (18px spacing, zero host card gap!)
            var traceNodes = ExecutionTraceHelper.ResolveForMessage(msg, out var cleanBodyContent);
            var useTracePanel = traceNodes.Count > 0 && flags.EnableFluentReasoningPanel;
            var msgForBody = useTracePanel
                ? new ChatMessage
                {
                    Id = msg.Id,
                    SessionId = msg.SessionId,
                    TurnIndex = msg.TurnIndex,
                    Role = msg.Role,
                    Content = cleanBodyContent,
                    ReasoningContent = null,
                    ProviderId = msg.ProviderId,
                    Model = msg.Model,
                    Status = msg.Status,
                    ErrorMessage = msg.ErrorMessage,
                    ElapsedMs = msg.ElapsedMs,
                    InputTokens = msg.InputTokens,
                    OutputTokens = msg.OutputTokens,
                    CachedTokens = msg.CachedTokens,
                    AttachmentsJson = msg.AttachmentsJson,
                    ExecutionTraceJson = msg.ExecutionTraceJson,
                    CreatedAtUtc = msg.CreatedAtUtc,
                    UpdatedAtUtc = msg.UpdatedAtUtc,
                }
                : msg;

            var bodyFormatOptions = formatOptions with { IncludeAssistantHeader = false };
            var hasVisibleBodyOrStatus = !string.IsNullOrWhiteSpace(msgForBody.Content) ||
                                         !string.IsNullOrWhiteSpace(msgForBody.ReasoningContent) ||
                                         msgForBody.Status is MessageStatus.Paused or MessageStatus.Error ||
                                         (!flags.EnableCitationPills && citations.Count > 0);

            CompiledMarkdownSegment? mergedLeadingProse = null;
            List<IContent>? trailingBodyItems = null;
            if (hasVisibleBodyOrStatus || !useTracePanel)
            {
                var bodyMd = MarkdownConversationFormatter.FormatMessagesSegment(
                    session,
                    [msgForBody],
                    liveSnapshot: null,
                    mermaidResolver,
                    bodyFormatOptions,
                    dataUriImageResolver,
                    remoteImageResolver);

                if (!flags.EnableCitationPills && citations.Count > 0)
                {
                    bodyMd += CitationSourceExtractor.BuildFallbackMarkdownList(citations);
                }

                if (useTracePanel)
                {
                    (trailingBodyItems, mergedLeadingProse) = BuildMarkdownExtractingLeadingProse(
                        services,
                        bodyMd,
                        includeImageActionBars: true,
                        flagsOverride: flags,
                        codeCardOptionsOverride: fluentCodeOpts,
                        cardPool: cardPool,
                        citationSources: flags.EnableCitationPills ? citations : null);
                }
                else
                {
                    trailingBodyItems = BuildMarkdownWithHighlightedCode(
                        services,
                        bodyMd,
                        includeImageActionBars: true,
                        flagsOverride: flags,
                        codeCardOptionsOverride: fluentCodeOpts,
                        cardPool: cardPool,
                        citationSources: flags.EnableCitationPills ? citations : null,
                        leadingHeader: headerInfo);
                }
            }

            // 2. Unified Thinking & Tool Execution Timeline Card (with Model Header + Leading Prose directly merged!)
            if (useTracePanel)
            {
                var defaultExpanded = !formatOptions.CollapseCompletedReasoning;
                ExecutionTraceUiState? uiState = null;
                if (traceUiStates is not null)
                {
                    if (!traceUiStates.TryGetValue(msg.Id, out uiState))
                    {
                        uiState = new ExecutionTraceUiState();
                        if (reasoningExpandedOverrides is not null &&
                            reasoningExpandedOverrides.TryGetValue(msg.Id, out var legacyExp))
                        {
                            uiState.IsCardExpandedOverride = legacyExp;
                        }

                        traceUiStates[msg.Id] = uiState;
                    }
                }
                else if (reasoningExpandedOverrides is not null &&
                         reasoningExpandedOverrides.TryGetValue(msg.Id, out var legacyExp))
                {
                    uiState = new ExecutionTraceUiState { IsCardExpandedOverride = legacyExp };
                }

                var traceSeed = !string.IsNullOrEmpty(msg.ExecutionTraceJson)
                    ? msg.ExecutionTraceJson
                    : (msg.ReasoningContent ?? string.Empty);
                var proseSeed = mergedLeadingProse is not null
                    ? $"{mergedLeadingProse.TemplateJson}\0{mergedLeadingProse.DataJson}"
                    : string.Empty;
                var traceKey = StreamingBlockSplitter.ComputeBlockHash(
                    $"{traceSeed}\u001E{proseSeed}",
                    $"trace|{msg.Id}|{msg.ElapsedMs}|{(int)msg.Status}|{headerInfo.ModelLabel}|{headerInfo.BrandIconUri}|{headerInfo.MetricsText}|{flags.ComputeCacheSignature()}|{AppLocalization.CurrentLanguageTag}|{themeTag}");

                Action<long, ExecutionTraceUiState> stateCallback = (mid, st) =>
                {
                    onTraceUiStateChanged?.Invoke(mid, st);
                    if (st.IsCardExpandedOverride.HasValue)
                    {
                        onReasoningToggled?.Invoke(mid, st.IsCardExpandedOverride.Value);
                    }
                };

                IContent panelObj = cardPool is not null
                    ? cardPool.GetOrAdd(
                        traceKey,
                        () => new ExecutionTracePanelFormContent(
                            services,
                            msg.Id,
                            traceNodes,
                            isRunning: false,
                            messageStatus: msg.Status,
                            totalElapsedMs: msg.ElapsedMs,
                            defaultExpanded: defaultExpanded,
                            uiState: uiState,
                            onUiStateChanged: stateCallback,
                            leadingHeader: headerInfo,
                            trailingProse: mergedLeadingProse))
                    : new ExecutionTracePanelFormContent(
                        services,
                        msg.Id,
                        traceNodes,
                        isRunning: false,
                        messageStatus: msg.Status,
                        totalElapsedMs: msg.ElapsedMs,
                        defaultExpanded: defaultExpanded,
                        uiState: uiState,
                        onUiStateChanged: stateCallback,
                        leadingHeader: headerInfo,
                        trailingProse: mergedLeadingProse);

                if (panelObj is ExecutionTracePanelFormContent existingTracePanel)
                {
                    existingTracePanel.SetDefaultExpanded(defaultExpanded);
                }

                items.Add(panelObj);
            }

            // 3. Remaining assistant body items (code blocks, code groups, images, math, subsequent prose)
            if (trailingBodyItems is { Count: > 0 })
            {
                items.AddRange(trailingBodyItems);
            }

            // 3. Footer Citation Source Pills card (Spec 12.4)
            if (flags.EnableCitationPills && citations.Count > 0)
            {
                var globeUri = services.GetFluentIconUri("globe");
                var citPayload = CitationSourcesCardBuilder.Build(
                    citations,
                    allowRemoteFavicons: global.AllowRemoteImageLoading,
                    fallbackGlobeIconUrl: globeUri);
                if (citPayload is not null)
                {
                    var citKey = StreamingBlockSplitter.ComputeBlockHash(
                        citPayload.TemplateJson,
                        $"citations|{msg.Id}|{global.AllowRemoteImageLoading}|{AppLocalization.CurrentLanguageTag}");
                    var citCard = cardPool is not null
                        ? cardPool.GetOrAdd(citKey, () => new CitationSourcesFormContent(citPayload))
                        : new CitationSourcesFormContent(citPayload);
                    items.Add(citCard);
                }
            }
        }

        return items;
    }

    private static bool TrySplitCompactUserPrompt(
        string normalizedUser,
        out string headerPrompt,
        out string? trailingMarkdown)
    {
        headerPrompt = string.Empty;
        trailingMarkdown = null;
        if (string.IsNullOrWhiteSpace(normalizedUser))
        {
            return false;
        }

        var imgIdx = normalizedUser.IndexOf("![", StringComparison.Ordinal);
        var backtickIdx = normalizedUser.IndexOf("```", StringComparison.Ordinal);
        var tildeIdx = normalizedUser.IndexOf("~~~", StringComparison.Ordinal);

        var firstSpecial = int.MaxValue;
        if (imgIdx >= 0 && imgIdx < firstSpecial)
        {
            firstSpecial = imgIdx;
        }

        if (backtickIdx >= 0 && backtickIdx < firstSpecial)
        {
            firstSpecial = backtickIdx;
        }

        if (tildeIdx >= 0 && tildeIdx < firstSpecial)
        {
            firstSpecial = tildeIdx;
        }

        if (firstSpecial == int.MaxValue)
        {
            headerPrompt = normalizedUser;
            return true;
        }

        if (firstSpecial == 0)
        {
            return false;
        }

        var lineStart = normalizedUser.LastIndexOf('\n', firstSpecial - 1);
        var splitAt = lineStart >= 0 ? lineStart : firstSpecial;
        var leading = normalizedUser[..splitAt].Trim();
        if (string.IsNullOrWhiteSpace(leading))
        {
            return false;
        }

        headerPrompt = leading;
        trailingMarkdown = normalizedUser[splitAt..].Trim();
        return true;
    }

    private static (List<IContent> RemainingItems, CompiledMarkdownSegment? ExtractedLeadingProse) BuildMarkdownExtractingLeadingProse(
        AppServices services,
        string? markdown,
        bool includeImageActionBars,
        RenderFeatureFlags flagsOverride,
        FluentCodeCardOptions codeCardOptionsOverride,
        AdaptiveCardObjectPool? cardPool,
        IReadOnlyList<CitationSource>? citationSources)
    {
        var (items, _, extracted) = BuildWithDiagnosticsCore(
            services,
            markdown,
            includeImageActionBars,
            flagsOverride,
            codeCardOptionsOverride,
            collectPayloads: false,
            cardPool: cardPool,
            citationSources: citationSources,
            leadingHeader: null,
            extractLeadingProse: true);
        return (items, extracted);
    }

    public static (List<IContent> Items, RichBuildDiagnostics Diagnostics) BuildWithDiagnostics(
        AppServices services,
        string? markdown,
        bool includeImageActionBars = true,
        RenderFeatureFlags? flagsOverride = null,
        FluentCodeCardOptions? codeCardOptionsOverride = null,
        bool collectPayloads = true,
        AdaptiveCardObjectPool? cardPool = null,
        IReadOnlyList<CitationSource>? citationSources = null,
        AssistantHeaderInfo? leadingHeader = null)
    {
        var (items, diagnostics, _) = BuildWithDiagnosticsCore(
            services,
            markdown,
            includeImageActionBars,
            flagsOverride,
            codeCardOptionsOverride,
            collectPayloads,
            cardPool,
            citationSources,
            leadingHeader,
            extractLeadingProse: false);
        return (items, diagnostics);
    }

    private static (List<IContent> Items, RichBuildDiagnostics Diagnostics, CompiledMarkdownSegment? ExtractedLeadingProse) BuildWithDiagnosticsCore(
        AppServices services,
        string? markdown,
        bool includeImageActionBars,
        RenderFeatureFlags? flagsOverride,
        FluentCodeCardOptions? codeCardOptionsOverride,
        bool collectPayloads,
        AdaptiveCardObjectPool? cardPool,
        IReadOnlyList<CitationSource>? citationSources,
        AssistantHeaderInfo? leadingHeader,
        bool extractLeadingProse)
    {
        var flags = flagsOverride ?? services.SettingsManager.GetSnapshot().GetRenderFeatureFlags();
        var emptyNorm = new MarkdownNormalizationStats(0, 0, 0, 0, 0);

        if (string.IsNullOrEmpty(markdown))
        {
            var emptyItems = leadingHeader is not null
                ? new List<IContent> { BuildStandaloneAssistantHeader(leadingHeader, cardPool) }
                : new List<IContent>();
            return (
                emptyItems,
                new RichBuildDiagnostics(
                    0, 0, 0, emptyItems.Count, 0, emptyItems.Count, 0, 0, 0, 0, 0,
                    emptyNorm,
                    [],
                    [],
                    [],
                    flags),
                null);
        }

        // 1. Optional Markdown normalization (Spec 3.3)
        var sw = Stopwatch.StartNew();
        var working = markdown;
        var normStats = emptyNorm;
        if (flags.EnableAdaptiveProseRendering)
        {
            var normResult = MarkdownNormalizer.Normalize(working);
            working = normResult.NormalizedMarkdown;
            normStats = normResult.Stats;
        }

        var normalizeMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();

        // 2. Mandatory link whitelist across all Markdown prose (Spec 12.2, always active)
        var linkResult = SafeLinkPolicy.SanitizeMarkdownLinks(working);
        working = linkResult.SanitizedMarkdown;
        var allLinkDiagnostics = new List<SafeLinkDiagnostic>(linkResult.Diagnostics);
        var sanitizeMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();

        // 3. Inspect any mermaid code blocks for config whitelist diagnostics when requested
        var mermaidConfigs = new List<MermaidBlockConfigDiagnostic>();
        if (collectPayloads)
        {
            var codeBlocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(markdown);
            for (var i = 0; i < codeBlocks.Count; i++)
            {
                if (string.Equals(codeBlocks[i].Language, "mermaid", StringComparison.OrdinalIgnoreCase))
                {
                    mermaidConfigs.Add(new MermaidBlockConfigDiagnostic(
                        i + 1,
                        MermaidConfigWhitelist.ParseAndFilter(codeBlocks[i].Code)));
                }
            }
        }

        var codeOptions = codeCardOptionsOverride ?? BuildEffectiveCodeCardOptions(services, flags);
        var result = new List<IContent>();
        var mdCount = 0;
        var adaptiveProseCount = 0;
        var adaptiveElements = 0;
        var fallbackCount = 0;
        var codeCount = 0;
        var imgBarCount = 0;
        var totalJsonBytes = 0;
        var jsonPayloads = collectPayloads ? new List<string>() : [];
        var poolScope = $"{flags.ComputeCacheSignature()}|{AppLocalization.CurrentLanguageTag}|{codeOptions.ShowLineNumbers}|{SystemThemeDetector.IsSystemDarkTheme()}";
        CompiledMarkdownSegment? extractedProse = null;

        if (flags.EnableAdaptiveProseRendering)
        {
            // M2 Path: Markdig -> ChatGPT-layout Adaptive Card compiler
            var style = new ChatGptAdaptiveStyle(
                EnableInlineCitationPills: flags.EnableCitationPills && citationSources is { Count: > 0 });
            var compiled = AdaptiveMarkdownCompiler.Compile(working, style, citationSources, leadingHeader);
            allLinkDiagnostics.AddRange(compiled.LinkDiagnostics);
            fallbackCount = compiled.FallbackBlockCount;

            for (var segIdx = 0; segIdx < compiled.Segments.Count; segIdx++)
            {
                var seg = compiled.Segments[segIdx];
                if (segIdx == 0 &&
                    extractLeadingProse &&
                    seg.Kind == CompiledSegmentKind.AdaptiveProseCard &&
                    !string.IsNullOrEmpty(seg.TemplateJson) &&
                    !string.IsNullOrEmpty(seg.DataJson))
                {
                    extractedProse = seg;
                    continue;
                }

                if (seg.Kind == CompiledSegmentKind.AdaptiveProseCard && !string.IsNullOrEmpty(seg.TemplateJson))
                {
                    var key = StreamingBlockSplitter.ComputeBlockHash(seg.TemplateJson + seg.DataJson, $"prose|{poolScope}");
                    var card = cardPool is not null
                        ? cardPool.GetOrAdd(key, () => new AdaptiveProseFormContent(services, seg))
                        : new AdaptiveProseFormContent(services, seg);
                    result.Add(card);
                    adaptiveProseCount++;
                    adaptiveElements += seg.ElementCount;
                    var bytes = seg.TemplateJson.Length + (seg.DataJson?.Length ?? 0);
                    totalJsonBytes += bytes;
                    if (collectPayloads)
                    {
                        jsonPayloads.Add(string.Create(CultureInfo.InvariantCulture, $"// AdaptiveProseCard (elements={seg.ElementCount}, bytes={bytes})\n{seg.TemplateJson}"));
                    }
                }
                else if (seg.Kind == CompiledSegmentKind.CodeBlock && seg.RawContent is not null)
                {
                    var fullInfo = !string.IsNullOrWhiteSpace(seg.FullInfoString) ? seg.FullInfoString : seg.Language;
                    if (flags.CodeBlockStyle == CodeBlockStyle.VitePressMac)
                    {
                        var key = StreamingBlockSplitter.ComputeBlockHash($"{fullInfo}\0{seg.RawContent}", $"vpcode|{poolScope}");
                        var cardObj = cardPool is not null
                            ? cardPool.GetOrAdd(key, () => new VitePressCodeBlockFormContent(services, seg.RawContent, fullInfo, flags.ShowCodeLineNumbers))
                            : new VitePressCodeBlockFormContent(services, seg.RawContent, fullInfo, flags.ShowCodeLineNumbers);
                        result.Add(cardObj);
                        codeCount++;
                        if (cardObj is VitePressCodeBlockFormContent vpCard)
                        {
                            totalJsonBytes += vpCard.PayloadJsonBytes;
                            if (collectPayloads)
                            {
                                jsonPayloads.Add($"// VitePressCodeBlock ({fullInfo}, Bands={vpCard.BandCount}, Collapsible={vpCard.IsCollapsible})\n{vpCard.TemplateJson}");
                            }
                        }
                    }
                    else
                    {
                        var parsedDoc = VitePressCodeParser.ParseCodeDocument(seg.RawContent, fullInfo);
                        var effectiveOpts = codeOptions with { ShowLineNumbers = parsedDoc.ResolveShowLineNumbers(codeOptions.ShowLineNumbers) };
                        var key = StreamingBlockSplitter.ComputeBlockHash($"{fullInfo}\0{parsedDoc.CleanCode}", $"code|{poolScope}");
                        var cardObj = cardPool is not null
                            ? cardPool.GetOrAdd(key, () => new CodeBlockFormContent(services, parsedDoc.CleanCode, parsedDoc.ResolvedLanguageId, parsedDoc.LineCount, effectiveOpts))
                            : new CodeBlockFormContent(services, parsedDoc.CleanCode, parsedDoc.ResolvedLanguageId, parsedDoc.LineCount, effectiveOpts);
                        result.Add(cardObj);
                        codeCount++;
                        if (cardObj is CodeBlockFormContent cbc)
                        {
                            totalJsonBytes += cbc.PayloadJsonBytes;
                            if (collectPayloads)
                            {
                                jsonPayloads.Add($"// CodeBlock ({seg.Language}, Fluent={cbc.IsFluentDesign}, Collapsible={cbc.IsCollapsible})\n{cbc.TemplateJson}");
                            }
                        }
                    }
                }
                else if (seg.Kind == CompiledSegmentKind.CodeGroup && seg.CodeGroupTabs is { Count: > 0 })
                {
                    if (flags.CodeBlockStyle == CodeBlockStyle.VitePressMac)
                    {
                        var groupSeed = string.Join("\u001E", seg.CodeGroupTabs.Select(static t => $"{t.TabTitle}\0{t.ImageUrl}\0{t.CodeBlock?.CleanCode}"));
                        var key = StreamingBlockSplitter.ComputeBlockHash(groupSeed, $"vpgroup|{poolScope}");
                        var groupObj = cardPool is not null
                            ? cardPool.GetOrAdd(key, () => new VitePressCodeGroupFormContent(services, seg.CodeGroupTabs, flags.ShowCodeLineNumbers))
                            : new VitePressCodeGroupFormContent(services, seg.CodeGroupTabs, flags.ShowCodeLineNumbers);
                        result.Add(groupObj);
                        codeCount++;
                        if (groupObj is VitePressCodeGroupFormContent vpGroup)
                        {
                            totalJsonBytes += vpGroup.PayloadJsonBytes;
                            if (collectPayloads)
                            {
                                jsonPayloads.Add($"// VitePressCodeGroup (tabs={vpGroup.TabCount}, active={vpGroup.ActiveTabIndex})\n{vpGroup.TemplateJson}");
                            }
                        }
                    }
                    else
                    {
                        foreach (var tab in seg.CodeGroupTabs)
                        {
                            if (tab.CodeBlock is not null)
                            {
                                var tabOpts = codeOptions with { ShowLineNumbers = tab.CodeBlock.ResolveShowLineNumbers(codeOptions.ShowLineNumbers) };
                                var tabCard = new CodeBlockFormContent(services, tab.CodeBlock.CleanCode, tab.CodeBlock.ResolvedLanguageId, tab.CodeBlock.LineCount, tabOpts);
                                result.Add(tabCard);
                                codeCount++;
                                totalJsonBytes += tabCard.PayloadJsonBytes;
                            }
                            else if (!string.IsNullOrWhiteSpace(tab.ImageMarkdown))
                            {
                                result.Add(new MarkdownContent(tab.ImageMarkdown));
                                mdCount++;
                            }
                        }
                    }
                }
                else if (seg.Kind == CompiledSegmentKind.MathBlock && !string.IsNullOrWhiteSpace(seg.RawContent))
                {
                    if (flags.EnableNativeMathRendering)
                    {
                        var rendered = services.MathRenderer.RenderOrGetCached(seg.RawContent, isDisplayMode: true);
                        if (rendered.Success && !string.IsNullOrWhiteSpace(rendered.CachedFilePath))
                        {
                            var fileUri = new Uri(rendered.CachedFilePath, UriKind.Absolute).AbsoluteUri;
                            result.Add(new MarkdownContent($"![Math Formula]({fileUri}?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)"));
                            mdCount++;
                            continue;
                        }
                    }

                    result.Add(new MarkdownContent($"$$\n{seg.RawContent}\n$$"));
                    mdCount++;
                }
                else if (!string.IsNullOrWhiteSpace(seg.RawContent))
                {
                    // Fallback blocks (images, mermaid blocks, >8 col tables, >4 depth, math blocks)
                    var subSegments = MarkdownConversationFormatter.SplitIntoRichSegments(
                        seg.RawContent,
                        includeImageActionBars: includeImageActionBars,
                        localPathMetadataLookup: services.TryLookupRemoteImageMetadata);
                    foreach (var sub in subSegments)
                    {
                        if (sub.Kind == MarkdownSegmentKind.ImageActionBar && sub.Image is not null)
                        {
                            var bar = new ImageActionFormContent(services, sub.Image);
                            result.Add(bar);
                            imgBarCount++;
                            totalJsonBytes += (bar.TemplateJson?.Length ?? 0) + (bar.DataJson?.Length ?? 0);
                        }
                        else if (!string.IsNullOrWhiteSpace(sub.Content))
                        {
                            result.Add(new MarkdownContent(sub.Content));
                            mdCount++;
                        }
                    }
                }
            }
        }
        else
        {
            // Legacy prose path (still applies mandatory SafeLinkPolicy & optional FluentCodeCard)
            if (leadingHeader is not null)
            {
                result.Add(BuildStandaloneAssistantHeader(leadingHeader, cardPool, poolScope));
            }

            var segments = MarkdownConversationFormatter.SplitIntoRichSegments(
                working,
                includeImageActionBars: includeImageActionBars,
                localPathMetadataLookup: services.TryLookupRemoteImageMetadata);

            foreach (var seg in segments)
            {
                if (seg.Kind == MarkdownSegmentKind.CodeBlock || seg.IsCodeBlock)
                {
                    var fullInfo = !string.IsNullOrWhiteSpace(seg.FullInfoString) ? seg.FullInfoString : seg.Language;
                    if (flags.CodeBlockStyle == CodeBlockStyle.VitePressMac)
                    {
                        var key = StreamingBlockSplitter.ComputeBlockHash($"{fullInfo}\0{seg.Content}", $"vpcode|{poolScope}");
                        var cardObj = cardPool is not null
                            ? cardPool.GetOrAdd(key, () => new VitePressCodeBlockFormContent(services, seg.Content, fullInfo, flags.ShowCodeLineNumbers))
                            : new VitePressCodeBlockFormContent(services, seg.Content, fullInfo, flags.ShowCodeLineNumbers);
                        result.Add(cardObj);
                        codeCount++;
                        if (cardObj is VitePressCodeBlockFormContent vpCard)
                        {
                            totalJsonBytes += vpCard.PayloadJsonBytes;
                            if (collectPayloads)
                            {
                                jsonPayloads.Add($"// VitePressCodeBlock ({fullInfo}, Bands={vpCard.BandCount}, Collapsible={vpCard.IsCollapsible})\n{vpCard.TemplateJson}");
                            }
                        }
                    }
                    else
                    {
                        var key = StreamingBlockSplitter.ComputeBlockHash($"{seg.Language}\0{seg.Content}", $"code|{poolScope}");
                        var cardObj = cardPool is not null
                            ? cardPool.GetOrAdd(key, () => new CodeBlockFormContent(services, seg.Content, seg.Language, seg.LineCount, codeOptions))
                            : new CodeBlockFormContent(services, seg.Content, seg.Language, seg.LineCount, codeOptions);
                        result.Add(cardObj);
                        codeCount++;
                        if (cardObj is CodeBlockFormContent cbc)
                        {
                            totalJsonBytes += cbc.PayloadJsonBytes;
                            if (collectPayloads)
                            {
                                jsonPayloads.Add($"// CodeBlock ({seg.Language}, Fluent={cbc.IsFluentDesign}, Collapsible={cbc.IsCollapsible})\n{cbc.TemplateJson}");
                            }
                        }
                    }
                }
                else if (seg.Kind == MarkdownSegmentKind.ImageActionBar && seg.Image is not null)
                {
                    var bar = new ImageActionFormContent(services, seg.Image);
                    result.Add(bar);
                    imgBarCount++;
                    totalJsonBytes += (bar.TemplateJson?.Length ?? 0) + (bar.DataJson?.Length ?? 0);
                    if (collectPayloads && !string.IsNullOrEmpty(bar.TemplateJson))
                    {
                        jsonPayloads.Add($"// ImageActionBar\n{bar.TemplateJson}");
                    }
                }
                else if (!string.IsNullOrWhiteSpace(seg.Content))
                {
                    result.Add(new MarkdownContent(seg.Content));
                    mdCount++;
                }
            }
        }

        if (result.Count == 0 && extractedProse is null)
        {
            result.Add(new MarkdownContent(working));
            mdCount = 1;
        }

        var segmentMs = sw.Elapsed.TotalMilliseconds;
        var diag = new RichBuildDiagnostics(
            NormalizeMs: normalizeMs,
            SanitizeMs: sanitizeMs,
            SegmentAndBuildMs: segmentMs,
            TotalContentCount: result.Count,
            MarkdownSegmentCount: mdCount,
            AdaptiveProseCardCount: adaptiveProseCount,
            AdaptiveElementCount: adaptiveElements,
            FallbackBlockCount: fallbackCount,
            CodeCardCount: codeCount,
            ImageActionBarCount: imgBarCount,
            TotalAdaptiveCardJsonBytes: totalJsonBytes,
            NormalizationStats: normStats,
            LinkDiagnostics: allLinkDiagnostics,
            MermaidConfigDiagnostics: mermaidConfigs,
            AdaptiveCardJsonPayloads: jsonPayloads,
            EffectiveFlags: flags);

        return (result, diag, extractedProse);
    }

    public static FluentCodeCardOptions BuildEffectiveCodeCardOptions(AppServices services, RenderFeatureFlags flags) =>
        flags.CodeBlockStyle == CodeBlockStyle.Legacy && !flags.EnableFluentCodeCard
            ? FluentCodeCardOptions.Legacy
            : (flags.EnableFluentCodeCard || flags.CodeBlockStyle == CodeBlockStyle.Fluent
                ? FluentCodeCardOptions.FluentDefault with
                {
                    ShowLineNumbers = flags.ShowCodeLineNumbers,
                    CopyIconUrl = services.GetFluentIconUri("copy"),
                }
                : FluentCodeCardOptions.Legacy);

    public static string BuildImagesStateSignature(IReadOnlyList<ExtractedMarkdownImage> images)
    {
        if (images.Count == 0)
        {
            return "0";
        }

        var readyCount = 0;
        var loadingCount = 0;
        var failedCount = 0;
        for (var i = 0; i < images.Count; i++)
        {
            switch (images[i].LoadState)
            {
                case RemoteImageLoadState.Ready:
                    readyCount++;
                    break;
                case RemoteImageLoadState.Loading:
                    loadingCount++;
                    break;
                case RemoteImageLoadState.Failed:
                    failedCount++;
                    break;
            }
        }

        return $"{images.Count}|{readyCount}|{loadingCount}|{failedCount}";
    }
}
