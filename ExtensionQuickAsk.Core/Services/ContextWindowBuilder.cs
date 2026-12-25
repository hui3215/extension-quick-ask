using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ContextWindowStats(
    int ActiveTurns,
    int MaxTurns,
    int ActiveMessages,
    int EstimatedChars,
    int EstimatedTokens,
    int RealLastInputTokens = 0,
    int RealLastOutputTokens = 0,
    int CachedTokens = 0,
    int ModelContextWindowTokens = 128_000,
    int InjectedMemoryCount = 0,
    int InjectedMemoryChars = 0,
    int TruncatedMessageCount = 0,
    int EffectiveMaxOutputTokens = 0)
{
    public int EffectiveContextTokens => RealLastInputTokens > 0 ? RealLastInputTokens : EstimatedTokens;

    public double UsageRatio =>
        ModelContextWindowTokens <= 0
            ? 0.0
            : Math.Min(1.0, (double)EffectiveContextTokens / ModelContextWindowTokens);

    public bool IsNearCapacity => UsageRatio >= 0.80;
}

public enum SessionThinkingMode
{
    Unsupported = 0,
    Off = 1,
    On = 2,
    AlwaysOn = 3,
}

public sealed record SessionThinkingResolution(
    SessionThinkingMode Mode,
    bool SupportsReasoning,
    bool CanToggleOff,
    bool IsEnabled,
    string? EffectiveReasoningEffort,
    bool IsExplicitOverride);

public sealed record ContextWindowBuildResult(
    AiChatRequest Request,
    ContextWindowStats Stats);

public static class ContextWindowBuilder
{
    public const int DefaultMaxImageHistoryTurns = 2;

    public static string OmittedImagePlaceholder => CoreStrings.OmittedImagePlaceholder;

    public static SessionThinkingResolution ResolveSessionThinking(
        ChatSession session,
        ResolvedModelConfig? resolvedModel)
    {
        if (resolvedModel is null ||
            !resolvedModel.SupportsReasoning.Value ||
            resolvedModel.ReasoningStrategy == ReasoningMappingStrategy.None)
        {
            return new SessionThinkingResolution(
                SessionThinkingMode.Unsupported,
                SupportsReasoning: false,
                CanToggleOff: false,
                IsEnabled: false,
                EffectiveReasoningEffort: null,
                IsExplicitOverride: false);
        }

        var canToggleOff = resolvedModel.ReasoningStrategy != ReasoningMappingStrategy.AlwaysOn &&
                           (resolvedModel.SupportedReasoningLevels.Count == 0 ||
                            resolvedModel.SupportedReasoningLevels.Any(static l => string.Equals(l, "off", StringComparison.OrdinalIgnoreCase)));

        if (!canToggleOff)
        {
            return new SessionThinkingResolution(
                SessionThinkingMode.AlwaysOn,
                SupportsReasoning: true,
                CanToggleOff: false,
                IsEnabled: true,
                EffectiveReasoningEffort: resolvedModel.ReasoningEffort.Value,
                IsExplicitOverride: resolvedModel.ReasoningEffort.Source == ModelValueSource.UserOverride);
        }

        if (session.UseReasoning.HasValue)
        {
            if (!session.UseReasoning.Value)
            {
                return new SessionThinkingResolution(
                    SessionThinkingMode.Off,
                    SupportsReasoning: true,
                    CanToggleOff: true,
                    IsEnabled: false,
                    EffectiveReasoningEffort: "off",
                    IsExplicitOverride: true);
            }

            var enabledEffort = PickEnabledReasoningEffort(resolvedModel);
            return new SessionThinkingResolution(
                SessionThinkingMode.On,
                SupportsReasoning: true,
                CanToggleOff: true,
                IsEnabled: true,
                EffectiveReasoningEffort: enabledEffort,
                IsExplicitOverride: true);
        }

        var defaultLevel = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(resolvedModel.ReasoningEffort.Value);
        var defaultEnabled = defaultLevel is not null && !string.Equals(defaultLevel, "off", StringComparison.OrdinalIgnoreCase);
        return new SessionThinkingResolution(
            defaultEnabled ? SessionThinkingMode.On : SessionThinkingMode.Off,
            SupportsReasoning: true,
            CanToggleOff: true,
            IsEnabled: defaultEnabled,
            EffectiveReasoningEffort: resolvedModel.ReasoningEffort.Value,
            IsExplicitOverride: resolvedModel.ReasoningEffort.Source == ModelValueSource.UserOverride);
    }

    private static string PickEnabledReasoningEffort(ResolvedModelConfig resolvedModel)
    {
        var current = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(resolvedModel.ReasoningEffort.Value);
        if (current is not null && !string.Equals(current, "off", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        var smart = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(resolvedModel.SmartDefaultReasoningEffort.Value);
        if (smart is not null && !string.Equals(smart, "off", StringComparison.OrdinalIgnoreCase))
        {
            return smart;
        }

        var levels = resolvedModel.SupportedReasoningLevels;
        if (levels.Any(static l => string.Equals(l, "medium", StringComparison.OrdinalIgnoreCase)))
        {
            return "medium";
        }

        if (levels.Any(static l => string.Equals(l, "high", StringComparison.OrdinalIgnoreCase)))
        {
            return "high";
        }

        foreach (var candidate in levels)
        {
            var norm = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(candidate);
            if (norm is not null && !string.Equals(norm, "off", StringComparison.OrdinalIgnoreCase))
            {
                return norm;
            }
        }

        return "medium";
    }

    public static ContextWindowBuildResult BuildRequest(
        ChatSession session,
        IReadOnlyList<ChatMessage> eligibleMessages,
        GlobalChatSettings globalSettings,
        long? excludeMessageId = null,
        IReadOnlyList<ChatAttachment>? latestUserAttachments = null,
        Func<string?, IReadOnlyList<ChatAttachment>>? attachmentLoader = null,
        int modelContextWindowTokens = 128_000,
        string? injectedMemoryBlock = null,
        int injectedMemoryCount = 0,
        ResolvedModelConfig? resolvedModel = null,
        int maxImageHistoryTurns = DefaultMaxImageHistoryTurns,
        string? injectedSkillCoreBlock = null,
        string? injectedSkillDynamicBlock = null)
    {
        var effectiveContextWindow = resolvedModel?.ContextWindowTokens.Value is > 0
            ? resolvedModel.ContextWindowTokens.Value
            : (modelContextWindowTokens > 0 ? modelContextWindowTokens : 128_000);

        var desiredMaxOutput = resolvedModel?.MaxOutputTokens.Value is > 0
            ? resolvedModel.MaxOutputTokens.Value
            : ModelCatalogService.Default.EstimateDefaultMaxOutputTokens(effectiveContextWindow, session.ProviderId);

        var baseSystemPrompt = !string.IsNullOrWhiteSpace(session.SystemPrompt)
            ? session.SystemPrompt.Trim()
            : globalSettings.DefaultSystemPrompt?.Trim();

        var cleanMemoryBlock = string.IsNullOrWhiteSpace(injectedMemoryBlock) ? null : injectedMemoryBlock.Trim();
        var memoryChars = cleanMemoryBlock?.Length ?? 0;

        var summaryBlocks = new List<string>();
        var candidates = new List<ChatMessage>();
        var lastInputTokens = 0;
        var lastOutputTokens = 0;
        var lastCachedTokens = 0;

        for (var i = 0; i < eligibleMessages.Count; i++)
        {
            var msg = eligibleMessages[i];
            if (excludeMessageId.HasValue && msg.Id == excludeMessageId.Value)
            {
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.ContextSummary, StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    summaryBlocks.Add(msg.Content.Trim());
                }

                continue;
            }

            if (msg.Role is not (ChatMessageRole.User or ChatMessageRole.Assistant))
            {
                continue;
            }

            if (msg.Status == MessageStatus.Error || string.IsNullOrWhiteSpace(msg.Content))
            {
                continue;
            }

            if (msg.InputTokens > 0)
            {
                lastInputTokens = msg.InputTokens;
                lastCachedTokens = msg.CachedTokens;
            }

            if (msg.OutputTokens > 0)
            {
                lastOutputTokens = msg.OutputTokens;
            }

            candidates.Add(msg);
        }

        var lastUserIdx = -1;
        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            if (string.Equals(candidates[i].Role, ChatMessageRole.User, StringComparison.OrdinalIgnoreCase))
            {
                lastUserIdx = i;
                break;
            }
        }

        // Retain raw image attachments only for the most recent N image-bearing user messages;
        // degrade older image-bearing turns to a lightweight text placeholder without reading their image bytes.
        var maxImagesToRetain = Math.Max(0, maxImageHistoryTurns);
        var retainedImageMessages = 0;
        var rawEntries = new (AiChatMessage Message, int TurnIndex, int Chars, int ImageTokens)[candidates.Count];

        for (var i = candidates.Count - 1; i >= 0; i--)
        {
            var msg = candidates[i];
            var content = msg.Content;
            IReadOnlyList<ChatAttachment>? effectiveAttachments = null;

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.OrdinalIgnoreCase))
            {
                var hasLiveAttachments = i == lastUserIdx && latestUserAttachments is { Count: > 0 };
                if (hasLiveAttachments)
                {
                    var hasLiveImages = latestUserAttachments!.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data));
                    if (hasLiveImages)
                    {
                        if (retainedImageMessages < maxImagesToRetain)
                        {
                            effectiveAttachments = latestUserAttachments;
                            retainedImageMessages++;
                        }
                        else
                        {
                            var nonImage = latestUserAttachments!.Where(a => !a.IsImage).ToList();
                            effectiveAttachments = nonImage.Count > 0 ? nonImage : null;
                            content = AppendOmittedImagePlaceholder(content);
                        }
                    }
                    else
                    {
                        effectiveAttachments = latestUserAttachments;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(msg.AttachmentsJson))
                {
                    if (retainedImageMessages < maxImagesToRetain && attachmentLoader is not null)
                    {
                        var loaded = attachmentLoader(msg.AttachmentsJson);
                        if (loaded.Count > 0)
                        {
                            var hasLoadedImages = loaded.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data));
                            effectiveAttachments = loaded;
                            if (hasLoadedImages)
                            {
                                retainedImageMessages++;
                            }
                        }
                    }
                    else if (HasPersistedImageMetadata(msg.AttachmentsJson) &&
                             (attachmentLoader is not null || retainedImageMessages >= maxImagesToRetain))
                    {
                        content = AppendOmittedImagePlaceholder(content);
                    }
                }
            }

            var imageTokens = EstimateAttachmentsTokens(effectiveAttachments);
            rawEntries[i] = (new AiChatMessage(msg.Role, content, effectiveAttachments), msg.TurnIndex, content.Length, imageTokens);
        }

        var rawEntryList = new List<(AiChatMessage Message, int TurnIndex, int Chars, int ImageTokens)>(rawEntries);

        var cleanSkillCoreBlock = string.IsNullOrWhiteSpace(injectedSkillCoreBlock) ? null : injectedSkillCoreBlock.Trim();
        var cleanSkillDynamicBlock = string.IsNullOrWhiteSpace(injectedSkillDynamicBlock) ? null : injectedSkillDynamicBlock.Trim();

        var mergedSystemPrompt = MergeSystemPromptSections(
            baseSystemPrompt,
            cleanSkillCoreBlock,
            summaryBlocks,
            cleanMemoryBlock,
            cleanSkillDynamicBlock);
        var systemChars = mergedSystemPrompt?.Length ?? 0;

        // Truncate oldest conversation messages when estimated input (text + images) exceeds budget.
        var minOutputReserve = Math.Min(desiredMaxOutput, Math.Max(1024, effectiveContextWindow / 5));
        var inputTokenBudget = Math.Max(1024, effectiveContextWindow - minOutputReserve);

        var truncatedCount = 0;
        var keptEntries = TruncateEntriesToTokenBudget(rawEntryList, systemChars, inputTokenBudget, out truncatedCount);

        var filtered = new List<AiChatMessage>(keptEntries.Count);
        var turnSet = new HashSet<int>();
        var totalChars = systemChars;
        var totalImageTokens = 0;
        foreach (var entry in keptEntries)
        {
            filtered.Add(entry.Message);
            turnSet.Add(entry.TurnIndex);
            totalChars += entry.Chars;
            totalImageTokens += entry.ImageTokens;
        }

        var estimatedInputTokens = EstimateTokens(totalChars) + totalImageTokens;
        var effectiveMaxOutputTokens = ModelCatalogService.Default.ClampMaxOutputTokens(
            desiredMaxOutput,
            estimatedInputTokens,
            effectiveContextWindow);

        var supportsTemp = resolvedModel?.SupportsTemperature.Value ?? true;
        double? effectiveTemp = supportsTemp
            ? (resolvedModel?.Temperature.Value ?? globalSettings.Temperature)
            : null;
        var thinking = ResolveSessionThinking(session, resolvedModel);

        var request = new AiChatRequest(
            Model: session.Model,
            SystemPrompt: mergedSystemPrompt,
            Messages: filtered,
            Temperature: effectiveTemp,
            Tools: null,
            MaxOutputTokens: effectiveMaxOutputTokens,
            ReasoningEffort: thinking.SupportsReasoning ? thinking.EffectiveReasoningEffort : null,
            IsReasoningEffortExplicit: thinking.SupportsReasoning && thinking.IsExplicitOverride,
            ReasoningStrategy: thinking.SupportsReasoning ? (resolvedModel?.ReasoningStrategy ?? ReasoningMappingStrategy.None) : ReasoningMappingStrategy.None,
            ReasoningBudgetTokens: thinking.SupportsReasoning ? resolvedModel?.ReasoningBudgetTokens : null,
            SupportsTemperature: supportsTemp);

        var stats = new ContextWindowStats(
            ActiveTurns: turnSet.Count,
            MaxTurns: Math.Clamp(globalSettings.MaxContextTurns, 1, 100),
            ActiveMessages: filtered.Count,
            EstimatedChars: totalChars,
            EstimatedTokens: estimatedInputTokens,
            RealLastInputTokens: lastInputTokens,
            RealLastOutputTokens: lastOutputTokens,
            CachedTokens: lastCachedTokens,
            ModelContextWindowTokens: effectiveContextWindow,
            InjectedMemoryCount: memoryChars > 0 ? Math.Max(0, injectedMemoryCount) : 0,
            InjectedMemoryChars: memoryChars,
            TruncatedMessageCount: truncatedCount,
            EffectiveMaxOutputTokens: effectiveMaxOutputTokens);

        return new ContextWindowBuildResult(request, stats);
    }

    public static ContextWindowBuildResult BuildContinuationRequest(
        ChatSession session,
        IReadOnlyList<ChatMessage> eligibleMessages,
        ChatMessage pausedAssistantMessage,
        GlobalChatSettings globalSettings,
        Func<string?, IReadOnlyList<ChatAttachment>>? attachmentLoader = null,
        int modelContextWindowTokens = 128_000,
        string? injectedMemoryBlock = null,
        int injectedMemoryCount = 0,
        ResolvedModelConfig? resolvedModel = null,
        int maxImageHistoryTurns = DefaultMaxImageHistoryTurns,
        string? injectedSkillCoreBlock = null,
        string? injectedSkillDynamicBlock = null)
    {
        var baseResult = BuildRequest(
            session,
            eligibleMessages,
            globalSettings,
            excludeMessageId: pausedAssistantMessage.Id,
            attachmentLoader: attachmentLoader,
            modelContextWindowTokens: modelContextWindowTokens,
            injectedMemoryBlock: injectedMemoryBlock,
            injectedMemoryCount: injectedMemoryCount,
            resolvedModel: resolvedModel,
            maxImageHistoryTurns: maxImageHistoryTurns,
            injectedSkillCoreBlock: injectedSkillCoreBlock,
            injectedSkillDynamicBlock: injectedSkillDynamicBlock);
        var messages = new List<AiChatMessage>(baseResult.Request.Messages);

        var partial = pausedAssistantMessage.Content?.TrimEnd() ?? string.Empty;
        if (!string.IsNullOrEmpty(partial))
        {
            messages.Add(new AiChatMessage(ChatMessageRole.Assistant, partial));
            var tailSnippet = partial.Length > 120 ? partial[^120..] : partial;
            messages.Add(new AiChatMessage(
                ChatMessageRole.User,
                CoreStrings.BuildContinuationUserPrompt(tailSnippet)));
        }

        var effectiveContextWindow = baseResult.Stats.ModelContextWindowTokens;
        var desiredMaxOutput = resolvedModel?.MaxOutputTokens.Value is > 0
            ? resolvedModel.MaxOutputTokens.Value
            : (baseResult.Request.MaxOutputTokens ?? ModelCatalogService.Default.EstimateDefaultMaxOutputTokens(effectiveContextWindow, session.ProviderId));
        var systemChars = baseResult.Request.SystemPrompt?.Length ?? 0;

        // Re-check truncation after adding continuation messages while preserving the last 2 messages (partial + continue instruction)
        var minOutputReserve = Math.Min(desiredMaxOutput, Math.Max(1024, effectiveContextWindow / 5));
        var inputBudget = Math.Max(1024, effectiveContextWindow - minOutputReserve);
        var extraTruncated = 0;
        var protectedTailCount = string.IsNullOrEmpty(partial) ? 1 : 2;
        while (messages.Count > protectedTailCount &&
               EstimateTokens(systemChars + messages.Sum(m => m.Content.Length)) + messages.Sum(m => EstimateAttachmentsTokens(m.Attachments)) > inputBudget)
        {
            messages.RemoveAt(0);
            extraTruncated++;
        }

        var totalChars = systemChars + messages.Sum(m => m.Content.Length);
        var totalImageTokens = messages.Sum(m => EstimateAttachmentsTokens(m.Attachments));
        var estimatedInput = EstimateTokens(totalChars) + totalImageTokens;
        var clampedMaxOutput = ModelCatalogService.Default.ClampMaxOutputTokens(desiredMaxOutput, estimatedInput, effectiveContextWindow);

        var request = baseResult.Request with
        {
            Messages = messages,
            MaxOutputTokens = clampedMaxOutput,
        };
        var stats = baseResult.Stats with
        {
            ActiveMessages = messages.Count,
            EstimatedChars = totalChars,
            EstimatedTokens = estimatedInput,
            TruncatedMessageCount = baseResult.Stats.TruncatedMessageCount + extraTruncated,
            EffectiveMaxOutputTokens = clampedMaxOutput,
        };

        return new ContextWindowBuildResult(request, stats);
    }

    public static ContextWindowStats ComputeStats(
        ChatSession session,
        IReadOnlyList<ChatMessage> eligibleMessages,
        GlobalChatSettings globalSettings,
        int modelContextWindowTokens = 128_000,
        string? injectedMemoryBlock = null,
        int injectedMemoryCount = 0,
        int maxImageHistoryTurns = DefaultMaxImageHistoryTurns)
    {
        var systemPrompt = !string.IsNullOrWhiteSpace(session.SystemPrompt)
            ? session.SystemPrompt.Trim()
            : globalSettings.DefaultSystemPrompt?.Trim();

        var memoryChars = string.IsNullOrWhiteSpace(injectedMemoryBlock) ? 0 : injectedMemoryBlock.Trim().Length;
        var totalChars = (systemPrompt?.Length ?? 0) + memoryChars;
        var turnSet = new HashSet<int>();
        var msgCount = 0;
        var lastInputTokens = 0;
        var lastOutputTokens = 0;
        var lastCachedTokens = 0;
        var activeMessages = new List<ChatMessage>();

        foreach (var msg in eligibleMessages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.ContextSummary, StringComparison.Ordinal))
            {
                totalChars += msg.Content?.Length ?? 0;
                continue;
            }

            if (msg.Role is not (ChatMessageRole.User or ChatMessageRole.Assistant))
            {
                continue;
            }

            if (msg.Status == MessageStatus.Error || string.IsNullOrWhiteSpace(msg.Content))
            {
                continue;
            }

            if (msg.InputTokens > 0)
            {
                lastInputTokens = msg.InputTokens;
                lastCachedTokens = msg.CachedTokens;
            }

            if (msg.OutputTokens > 0)
            {
                lastOutputTokens = msg.OutputTokens;
            }

            activeMessages.Add(msg);
            totalChars += msg.Content.Length;
            turnSet.Add(msg.TurnIndex);
            msgCount++;
        }

        var maxImagesToRetain = Math.Max(0, maxImageHistoryTurns);
        var retainedImageMessages = 0;
        var totalImageTokens = 0;
        for (var i = activeMessages.Count - 1; i >= 0; i--)
        {
            var msg = activeMessages[i];
            if (!string.Equals(msg.Role, ChatMessageRole.User, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(msg.AttachmentsJson))
            {
                continue;
            }

            var persistedTokens = EstimatePersistedImagesTokens(msg.AttachmentsJson);
            if (persistedTokens <= 0)
            {
                continue;
            }

            if (retainedImageMessages < maxImagesToRetain)
            {
                totalImageTokens += persistedTokens;
                retainedImageMessages++;
            }
            else if (!ContainsOmittedImagePlaceholder(msg.Content))
            {
                totalChars += OmittedImagePlaceholder.Length + 2;
            }
        }

        return new ContextWindowStats(
            ActiveTurns: turnSet.Count,
            MaxTurns: Math.Clamp(globalSettings.MaxContextTurns, 1, 100),
            ActiveMessages: msgCount,
            EstimatedChars: totalChars,
            EstimatedTokens: EstimateTokens(totalChars) + totalImageTokens,
            RealLastInputTokens: lastInputTokens,
            RealLastOutputTokens: lastOutputTokens,
            CachedTokens: lastCachedTokens,
            ModelContextWindowTokens: modelContextWindowTokens,
            InjectedMemoryCount: memoryChars > 0 ? Math.Max(0, injectedMemoryCount) : 0,
            InjectedMemoryChars: memoryChars);
    }

    public static int EstimateTokens(int charCount) =>
        charCount <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(charCount * 0.55));

    public static int EstimateImageTokens(ChatAttachment? attachment)
    {
        if (attachment is null || !attachment.IsImage)
        {
            return 0;
        }

        var sizeBytes = attachment.SizeBytes > 0
            ? attachment.SizeBytes
            : (!string.IsNullOrEmpty(attachment.Base64Data) ? (long)attachment.Base64Data.Length * 3 / 4 : 0);

        return EstimateImageTokensByByteSize(sizeBytes);
    }

    public static int EstimateAttachmentsTokens(IReadOnlyList<ChatAttachment>? attachments)
    {
        if (attachments is null || attachments.Count == 0)
        {
            return 0;
        }

        var total = 0;
        for (var i = 0; i < attachments.Count; i++)
        {
            total += EstimateImageTokens(attachments[i]);
        }

        return total;
    }

    private static int EstimateImageTokensByByteSize(long sizeBytes)
    {
        if (sizeBytes <= 0)
        {
            return 0;
        }

        return sizeBytes switch
        {
            <= 100 * 1024 => 1000,
            <= 500 * 1024 => 1200,
            <= 2 * 1024 * 1024 => 1400,
            _ => 1600,
        };
    }

    private static bool ContainsOmittedImagePlaceholder(string content) =>
        content.Contains(CoreStrings.OmittedImagePlaceholderZh, StringComparison.Ordinal) ||
        content.Contains(CoreStrings.OmittedImagePlaceholderEn, StringComparison.Ordinal);

    private static string AppendOmittedImagePlaceholder(string content)
    {
        if (ContainsOmittedImagePlaceholder(content))
        {
            return content;
        }

        var placeholder = OmittedImagePlaceholder;
        return string.IsNullOrWhiteSpace(content)
            ? placeholder
            : $"{content.TrimEnd()}\n\n{placeholder}";
    }

    private static bool HasPersistedImageMetadata(string? attachmentsJson)
    {
        if (string.IsNullOrWhiteSpace(attachmentsJson))
        {
            return false;
        }

        var trimmed = attachmentsJson.Trim();
        if (trimmed[0] != '[')
        {
            // Non-JSON opaque attachment token (e.g., unit-test stub key)
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!elem.TryGetProperty("isImage", out var isImgProp) ||
                    isImgProp.ValueKind != JsonValueKind.False)
                {
                    return true;
                }
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static int EstimatePersistedImagesTokens(string? attachmentsJson)
    {
        if (string.IsNullOrWhiteSpace(attachmentsJson))
        {
            return 0;
        }

        var trimmed = attachmentsJson.Trim();
        if (trimmed[0] != '[')
        {
            return 1000;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return 0;
            }

            var total = 0;
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (elem.TryGetProperty("isImage", out var isImgProp) && isImgProp.ValueKind == JsonValueKind.False)
                {
                    continue;
                }

                long sizeBytes = 0;
                if (elem.TryGetProperty("sizeBytes", out var sizeProp) && sizeProp.TryGetInt64(out var parsedSize) && parsedSize > 0)
                {
                    sizeBytes = parsedSize;
                }

                total += sizeBytes > 0 ? EstimateImageTokensByByteSize(sizeBytes) : 1000;
            }

            return total;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static List<(AiChatMessage Message, int TurnIndex, int Chars, int ImageTokens)> TruncateEntriesToTokenBudget(
        List<(AiChatMessage Message, int TurnIndex, int Chars, int ImageTokens)> entries,
        int systemChars,
        int inputTokenBudget,
        out int truncatedCount)
    {
        truncatedCount = 0;
        if (entries.Count <= 1)
        {
            return entries;
        }

        var totalMessageChars = 0;
        var totalImageTokens = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            totalMessageChars += entries[i].Chars;
            totalImageTokens += entries[i].ImageTokens;
        }

        if (EstimateTokens(systemChars + totalMessageChars) + totalImageTokens <= inputTokenBudget)
        {
            return entries;
        }

        // Drop oldest messages from the front while always preserving at least the latest user message (last entry).
        var startIdx = 0;
        var remainingChars = totalMessageChars;
        var remainingImageTokens = totalImageTokens;
        while (startIdx < entries.Count - 1 &&
               EstimateTokens(systemChars + remainingChars) + remainingImageTokens > inputTokenBudget)
        {
            remainingChars -= entries[startIdx].Chars;
            remainingImageTokens -= entries[startIdx].ImageTokens;
            startIdx++;
            truncatedCount++;
        }

        // Avoid starting history with an orphaned assistant reply if a newer user turn follows.
        if (startIdx < entries.Count - 1 &&
            string.Equals(entries[startIdx].Message.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase))
        {
            startIdx++;
            truncatedCount++;
        }

        return entries.GetRange(startIdx, entries.Count - startIdx);
    }

    private static string? MergeSystemPromptSections(
        string? baseSystemPrompt,
        string? skillCoreBlock,
        List<string> summaries,
        string? memoryBlock,
        string? skillDynamicBlock)
    {
        // Order: [BaseSystemPrompt] -> [BuiltInSkillCore (stable cache prefix)] -> [LongTermMemory] -> [ContextSummaries] -> [BuiltInSkillDynamic]
        var sections = new List<string>(5);
        if (!string.IsNullOrWhiteSpace(baseSystemPrompt))
        {
            sections.Add(baseSystemPrompt);
        }

        if (!string.IsNullOrWhiteSpace(skillCoreBlock))
        {
            sections.Add(skillCoreBlock);
        }

        if (!string.IsNullOrWhiteSpace(memoryBlock))
        {
            sections.Add(memoryBlock);
        }

        if (summaries.Count > 0)
        {
            sections.Add(CoreStrings.ContextHistorySummaryHeader + "\n" + string.Join("\n\n", summaries));
        }

        if (!string.IsNullOrWhiteSpace(skillDynamicBlock))
        {
            sections.Add(skillDynamicBlock);
        }

        return sections.Count == 0 ? null : string.Join("\n\n---\n\n", sections);
    }
}
