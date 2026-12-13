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
    int InjectedMemoryChars = 0)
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
        int injectedMemoryCount = 0)
    {
        var baseSystemPrompt = !string.IsNullOrWhiteSpace(session.SystemPrompt)
            ? session.SystemPrompt.Trim()
            : globalSettings.DefaultSystemPrompt?.Trim();

        var cleanMemoryBlock = string.IsNullOrWhiteSpace(injectedMemoryBlock) ? null : injectedMemoryBlock.Trim();
        var memoryChars = cleanMemoryBlock?.Length ?? 0;

        var summaryBlocks = new List<string>();
        var filtered = new List<AiChatMessage>();
        var turnSet = new HashSet<int>();
        var totalChars = (baseSystemPrompt?.Length ?? 0) + memoryChars;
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
                    totalChars += msg.Content.Length;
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

            filtered.Add(new AiChatMessage(msg.Role, msg.Content, restoredAttachments));
            turnSet.Add(msg.TurnIndex);
            totalChars += msg.Content.Length;
        }

        if (latestUserAttachments is { Count: > 0 })
        {
            for (var i = filtered.Count - 1; i >= 0; i--)
            {
                if (string.Equals(filtered[i].Role, ChatMessageRole.User, StringComparison.OrdinalIgnoreCase))
                {
                    filtered[i] = filtered[i] with { Attachments = latestUserAttachments };
                    break;
                }
            }
        }

        var mergedSystemPrompt = MergeSystemPromptWithMemoryAndSummaries(baseSystemPrompt, cleanMemoryBlock, summaryBlocks);
        var request = new AiChatRequest(
            Model: session.Model,
            SystemPrompt: mergedSystemPrompt,
            Messages: filtered,
            Temperature: globalSettings.Temperature);

        var stats = new ContextWindowStats(
            ActiveTurns: turnSet.Count,
            MaxTurns: Math.Clamp(globalSettings.MaxContextTurns, 1, 100),
            ActiveMessages: filtered.Count,
            EstimatedChars: totalChars,
            EstimatedTokens: EstimateTokens(totalChars),
            RealLastInputTokens: lastInputTokens,
            RealLastOutputTokens: lastOutputTokens,
            CachedTokens: lastCachedTokens,
            ModelContextWindowTokens: modelContextWindowTokens,
            InjectedMemoryCount: memoryChars > 0 ? Math.Max(0, injectedMemoryCount) : 0,
            InjectedMemoryChars: memoryChars);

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
        int injectedMemoryCount = 0)
    {
        var baseResult = BuildRequest(
            session,
            eligibleMessages,
            globalSettings,
            excludeMessageId: pausedAssistantMessage.Id,
            attachmentLoader: attachmentLoader,
            modelContextWindowTokens: modelContextWindowTokens,
            injectedMemoryBlock: injectedMemoryBlock,
            injectedMemoryCount: injectedMemoryCount);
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

        var totalChars = (baseResult.Request.SystemPrompt?.Length ?? 0) + messages.Sum(m => m.Content.Length);
        var request = baseResult.Request with { Messages = messages };
        var stats = baseResult.Stats with
        {
            ActiveMessages = messages.Count,
            EstimatedChars = totalChars,
            EstimatedTokens = EstimateTokens(totalChars),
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
