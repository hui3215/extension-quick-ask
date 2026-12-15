using ExtensionQuickAsk.Core.Catalog;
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

public sealed record ContextWindowBuildResult(
    AiChatRequest Request,
    ContextWindowStats Stats);

public static class ContextWindowBuilder
{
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
        ResolvedModelConfig? resolvedModel = null)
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
        var rawEntries = new List<(AiChatMessage Message, int TurnIndex, int Chars)>();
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

            IReadOnlyList<ChatAttachment>? restoredAttachments = null;
            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(msg.AttachmentsJson) &&
                attachmentLoader is not null)
            {
                var loaded = attachmentLoader(msg.AttachmentsJson);
                if (loaded.Count > 0)
                {
                    restoredAttachments = loaded;
                }
            }

            rawEntries.Add((new AiChatMessage(msg.Role, msg.Content, restoredAttachments), msg.TurnIndex, msg.Content.Length));
        }

        if (latestUserAttachments is { Count: > 0 })
        {
            for (var i = rawEntries.Count - 1; i >= 0; i--)
            {
                if (string.Equals(rawEntries[i].Message.Role, ChatMessageRole.User, StringComparison.OrdinalIgnoreCase))
                {
                    var updatedMsg = rawEntries[i].Message with { Attachments = latestUserAttachments };
                    rawEntries[i] = (updatedMsg, rawEntries[i].TurnIndex, rawEntries[i].Chars);
                    break;
                }
            }
        }

        var mergedSystemPrompt = MergeSystemPromptWithMemoryAndSummaries(baseSystemPrompt, cleanMemoryBlock, summaryBlocks);
        var systemChars = mergedSystemPrompt?.Length ?? 0;

        // Truncate oldest conversation messages when estimated input exceeds effective context window minus minimum output reserve.
        var minOutputReserve = Math.Min(desiredMaxOutput, Math.Max(1024, effectiveContextWindow / 5));
        var inputTokenBudget = Math.Max(1024, effectiveContextWindow - minOutputReserve);

        var truncatedCount = 0;
        var keptEntries = TruncateEntriesToTokenBudget(rawEntries, systemChars, inputTokenBudget, out truncatedCount);

        var filtered = new List<AiChatMessage>(keptEntries.Count);
        var turnSet = new HashSet<int>();
        var totalChars = systemChars;
        foreach (var entry in keptEntries)
        {
            filtered.Add(entry.Message);
            turnSet.Add(entry.TurnIndex);
            totalChars += entry.Chars;
        }

        var estimatedInputTokens = EstimateTokens(totalChars);
        var effectiveMaxOutputTokens = ModelCatalogService.Default.ClampMaxOutputTokens(
            desiredMaxOutput,
            estimatedInputTokens,
            effectiveContextWindow);

        var supportsTemp = resolvedModel?.SupportsTemperature.Value ?? true;
        double? effectiveTemp = supportsTemp
            ? (resolvedModel?.Temperature.Value ?? globalSettings.Temperature)
            : null;
        var supportsReasoning = resolvedModel?.SupportsReasoning.Value ?? false;
        var isExplicitEffort = supportsReasoning && resolvedModel?.ReasoningEffort.Source == ModelValueSource.UserOverride;

        var request = new AiChatRequest(
            Model: session.Model,
            SystemPrompt: mergedSystemPrompt,
            Messages: filtered,
            Temperature: effectiveTemp,
            Tools: null,
            MaxOutputTokens: effectiveMaxOutputTokens,
            ReasoningEffort: supportsReasoning ? resolvedModel?.ReasoningEffort.Value : null,
            IsReasoningEffortExplicit: isExplicitEffort,
            ReasoningStrategy: supportsReasoning ? (resolvedModel?.ReasoningStrategy ?? ReasoningMappingStrategy.None) : ReasoningMappingStrategy.None,
            ReasoningBudgetTokens: supportsReasoning ? resolvedModel?.ReasoningBudgetTokens : null,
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
        ResolvedModelConfig? resolvedModel = null)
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
            resolvedModel: resolvedModel);
        var messages = new List<AiChatMessage>(baseResult.Request.Messages);

        var partial = pausedAssistantMessage.Content?.TrimEnd() ?? string.Empty;
        if (!string.IsNullOrEmpty(partial))
        {
            messages.Add(new AiChatMessage(ChatMessageRole.Assistant, partial));
            var tailSnippet = partial.Length > 120 ? partial[^120..] : partial;
            messages.Add(new AiChatMessage(
                ChatMessageRole.User,
                $"请从你刚才中断的位置紧接着继续输出剩余内容，不要重复已经输出过的文字，也不要加开场白。中断处末尾片段：\n```\n{tailSnippet}\n```"));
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
               EstimateTokens(systemChars + messages.Sum(m => m.Content.Length)) > inputBudget)
        {
            messages.RemoveAt(0);
            extraTruncated++;
        }

        var totalChars = systemChars + messages.Sum(m => m.Content.Length);
        var estimatedInput = EstimateTokens(totalChars);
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
        int injectedMemoryCount = 0)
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

            totalChars += msg.Content.Length;
            turnSet.Add(msg.TurnIndex);
            msgCount++;
        }

        return new ContextWindowStats(
            ActiveTurns: turnSet.Count,
            MaxTurns: Math.Clamp(globalSettings.MaxContextTurns, 1, 100),
            ActiveMessages: msgCount,
            EstimatedChars: totalChars,
            EstimatedTokens: EstimateTokens(totalChars),
            RealLastInputTokens: lastInputTokens,
            RealLastOutputTokens: lastOutputTokens,
            CachedTokens: lastCachedTokens,
            ModelContextWindowTokens: modelContextWindowTokens,
            InjectedMemoryCount: memoryChars > 0 ? Math.Max(0, injectedMemoryCount) : 0,
            InjectedMemoryChars: memoryChars);
    }

    public static int EstimateTokens(int charCount) =>
        charCount <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(charCount * 0.55));

    private static List<(AiChatMessage Message, int TurnIndex, int Chars)> TruncateEntriesToTokenBudget(
        List<(AiChatMessage Message, int TurnIndex, int Chars)> entries,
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
        for (var i = 0; i < entries.Count; i++)
        {
            totalMessageChars += entries[i].Chars;
        }

        if (EstimateTokens(systemChars + totalMessageChars) <= inputTokenBudget)
        {
            return entries;
        }

        // Drop oldest messages from the front while always preserving at least the latest user message (last entry).
        var startIdx = 0;
        var remainingChars = totalMessageChars;
        while (startIdx < entries.Count - 1 && EstimateTokens(systemChars + remainingChars) > inputTokenBudget)
        {
            remainingChars -= entries[startIdx].Chars;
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

    private static string? MergeSystemPromptWithMemoryAndSummaries(
        string? baseSystemPrompt,
        string? memoryBlock,
        List<string> summaries)
    {
        var sections = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(baseSystemPrompt))
        {
            sections.Add(baseSystemPrompt);
        }

        if (!string.IsNullOrWhiteSpace(memoryBlock))
        {
            sections.Add(memoryBlock);
        }

        if (summaries.Count > 0)
        {
            sections.Add("【历史对话前情摘要（供延续上下文参考）】\n" + string.Join("\n\n", summaries));
        }

        return sections.Count == 0 ? null : string.Join("\n\n---\n\n", sections);
    }
}
