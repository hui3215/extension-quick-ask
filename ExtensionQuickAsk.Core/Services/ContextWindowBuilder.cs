using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ContextWindowStats(
    int ActiveTurns,
    int MaxTurns,
    int ActiveMessages,
    int EstimatedChars,
    int EstimatedTokens);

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
        IReadOnlyList<ChatAttachment>? latestUserAttachments = null)
    {
        var systemPrompt = !string.IsNullOrWhiteSpace(session.SystemPrompt)
            ? session.SystemPrompt.Trim()
            : globalSettings.DefaultSystemPrompt?.Trim();

        var filtered = new List<AiChatMessage>();
        var turnSet = new HashSet<int>();
        var totalChars = systemPrompt?.Length ?? 0;

        for (var i = 0; i < eligibleMessages.Count; i++)
        {
            var msg = eligibleMessages[i];
            if (excludeMessageId.HasValue && msg.Id == excludeMessageId.Value)
            {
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

            filtered.Add(new AiChatMessage(msg.Role, msg.Content));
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

        var request = new AiChatRequest(
            Model: session.Model,
            SystemPrompt: string.IsNullOrWhiteSpace(systemPrompt) ? null : systemPrompt,
            Messages: filtered,
            Temperature: globalSettings.Temperature);

        var stats = new ContextWindowStats(
            ActiveTurns: turnSet.Count,
            MaxTurns: Math.Clamp(globalSettings.MaxContextTurns, 1, 100),
            ActiveMessages: filtered.Count,
            EstimatedChars: totalChars,
            EstimatedTokens: EstimateTokens(totalChars));

        return new ContextWindowBuildResult(request, stats);
    }

    public static ContextWindowBuildResult BuildContinuationRequest(
        ChatSession session,
        IReadOnlyList<ChatMessage> eligibleMessages,
        ChatMessage pausedAssistantMessage,
        GlobalChatSettings globalSettings)
    {
        var baseResult = BuildRequest(session, eligibleMessages, globalSettings, excludeMessageId: pausedAssistantMessage.Id);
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
        GlobalChatSettings globalSettings)
    {
        var systemPrompt = !string.IsNullOrWhiteSpace(session.SystemPrompt)
            ? session.SystemPrompt.Trim()
            : globalSettings.DefaultSystemPrompt?.Trim();

        var totalChars = systemPrompt?.Length ?? 0;
        var turnSet = new HashSet<int>();
        var msgCount = 0;

        foreach (var msg in eligibleMessages)
        {
            if (msg.Role is not (ChatMessageRole.User or ChatMessageRole.Assistant))
            {
                continue;
            }

            if (msg.Status == MessageStatus.Error || string.IsNullOrWhiteSpace(msg.Content))
            {
                continue;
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
            EstimatedTokens: EstimateTokens(totalChars));
    }

    public static int EstimateTokens(int charCount) =>
        charCount <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(charCount * 0.55));
}
