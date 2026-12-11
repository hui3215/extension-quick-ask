using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public static partial class MarkdownConversationFormatter
{
    public static string FormatConversation(
        ChatSession session,
        IReadOnlyList<ChatMessage> recentMessages,
        ChatRuntimeSnapshot? liveSnapshot,
        ContextWindowStats contextStats,
        int maxRenderedTurns,
        Func<string, MermaidCacheEntry>? mermaidResolver = null)
    {
        var sb = new StringBuilder(2048);

        var providerShort = AiProviderMetadata.GetShortTagName(session.ProviderId);
        var statusBadge = FormatStatusBadge(liveSnapshot?.Status ?? session.Status, liveSnapshot);

        sb.Append("**").Append(EscapeInline(session.Title)).Append("**")
          .Append(" · `").Append(providerShort).Append(" / ").Append(session.Model).Append('`')
          .Append(" · `").Append(statusBadge).Append('`')
          .Append("\n\n");

        sb.Append("> **上下文**：当前携带 **").Append(contextStats.ActiveTurns).Append('/').Append(contextStats.MaxTurns)
          .Append(" 轮**（约 ").Append(contextStats.EstimatedChars).Append(" 字 / ~")
          .Append(contextStats.EstimatedTokens).Append(" tokens）");

        if (session.TurnCount > maxRenderedTurns)
        {
            sb.Append(" · 仅显示最近 **").Append(maxRenderedTurns).Append(" 轮**（共 ")
              .Append(session.TurnCount).Append(" 轮，按 `Ctrl+H` 可分页检索全部历史）");
        }

        sb.Append("\n\n---\n\n");

        if (recentMessages.Count == 0 && liveSnapshot is null)
        {
            sb.Append("会话已就绪，请在下方输入框提问或按 `Ctrl+Enter` 开始对话。");
            return sb.ToString();
        }

        foreach (var msg in recentMessages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.SystemDivider, StringComparison.Ordinal))
            {
                sb.Append("\n---\n\n> *[已从此处开启新上下文 — 上方记录仅保留在本地历史，不再发送给模型]*\n\n---\n\n");
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                sb.Append("### 用户  `#").Append(msg.TurnIndex).Append("`\n\n");
                sb.Append(msg.Content.Trim()).Append("\n\n");
                continue;
            }

            var isLiveTarget = liveSnapshot is not null && liveSnapshot.ActiveMessageId == msg.Id;
            var content = isLiveTarget ? liveSnapshot!.CurrentContent : msg.Content;
            var reasoning = isLiveTarget ? liveSnapshot!.CurrentReasoning : msg.ReasoningContent;
            var msgStatus = isLiveTarget ? MapRunStatusToMessageStatus(liveSnapshot!.Status) : msg.Status;
            var errorMsg = isLiveTarget ? liveSnapshot!.ErrorMessage : msg.ErrorMessage;
            var elapsedMs = isLiveTarget ? liveSnapshot!.ElapsedMs : msg.ElapsedMs;
            var modelLabel = string.IsNullOrWhiteSpace(msg.Model) ? session.Model : msg.Model;

            AppendAssistantMessage(sb, modelLabel, content, reasoning, msgStatus, errorMsg, elapsedMs, mermaidResolver);
        }

        return sb.ToString();
    }

    public static string FormatTurnDetail(
        ChatSession session,
        ChatTurn turn,
        Func<string, MermaidCacheEntry>? mermaidResolver = null)
    {
        var sb = new StringBuilder(1024);
        sb.Append("# ").Append(EscapeInline(session.Title)).Append(" — 第 ").Append(turn.TurnIndex).Append(" 轮\n\n");
        sb.Append("> 时间：").Append(FormatAbsoluteTime(turn.CreatedAtUtc));
        if (!string.IsNullOrWhiteSpace(turn.AssistantMessage?.Model))
        {
            sb.Append(" · 模型：`").Append(turn.AssistantMessage.Model).Append('`');
        }

        sb.Append("\n\n---\n\n");

        if (turn.UserMessage is not null)
        {
            sb.Append("## 提问\n\n").Append(turn.UserMessage.Content.Trim()).Append("\n\n---\n\n");
        }

        if (turn.AssistantMessage is not null)
        {
            var m = turn.AssistantMessage;
            AppendAssistantMessage(
                sb,
                m.Model ?? session.Model,
                m.Content,
                m.ReasoningContent,
                m.Status,
                m.ErrorMessage,
                m.ElapsedMs,
                mermaidResolver);
        }

        return sb.ToString();
    }

    public static string BuildExportMarkdown(ChatSession session, IReadOnlyList<ChatMessage> allMessages)
    {
        var sb = new StringBuilder(4096);
        sb.Append("# ").Append(session.Title).Append("\n\n");
        sb.Append("- **服务商**：").Append(AiProviderMetadata.GetDefaultDisplayName(AiProviderMetadata.ParseProviderId(session.ProviderId))).Append('\n');
        sb.Append("- **模型**：`").Append(session.Model).Append("`\n");
        sb.Append("- **创建时间**：").Append(FormatAbsoluteTime(session.CreatedAtUtc)).Append('\n');
        sb.Append("- **导出时间**：").Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('\n');
        if (!string.IsNullOrWhiteSpace(session.SystemPrompt))
        {
            sb.Append("- **System Prompt**：").Append(session.SystemPrompt.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)).Append('\n');
        }

        sb.Append("\n---\n\n");

        foreach (var msg in allMessages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.SystemDivider, StringComparison.Ordinal))
            {
                sb.Append("\n---\n\n> *[上下文重置分割线]*\n\n---\n\n");
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                sb.Append("## 用户 (#").Append(msg.TurnIndex).Append(") · ")
                  .Append(FormatAbsoluteTime(msg.CreatedAtUtc)).Append("\n\n")
                  .Append(msg.Content.Trim()).Append("\n\n");
            }
            else
            {
                AppendAssistantMessage(
                    sb,
                    msg.Model ?? session.Model,
                    msg.Content,
                    msg.ReasoningContent,
                    msg.Status,
                    msg.ErrorMessage,
                    msg.ElapsedMs,
                    mermaidResolver: null);
            }
        }

        return sb.ToString();
    }

    public static string TransformMermaidBlocks(string markdown, Func<string, MermaidCacheEntry>? mermaidResolver)
    {
        if (mermaidResolver is null || string.IsNullOrWhiteSpace(markdown) || !markdown.Contains("```mermaid", StringComparison.OrdinalIgnoreCase))
        {
            return markdown;
        }

        return ClosedMermaidBlockRegex().Replace(markdown, match =>
        {
            var code = match.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(code))
            {
                return match.Value;
            }

            var entry = mermaidResolver(code);
            return entry.State switch
            {
                MermaidRenderState.Ready when !string.IsNullOrWhiteSpace(entry.ImageFilePath) =>
                    $"![Mermaid 图表]({new Uri(entry.ImageFilePath, UriKind.Absolute).AbsoluteUri}?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)\n\n" +
                    $"> *Mermaid 图表已渲染（按 `Ctrl+Shift+K` 可复制源码）*\n\n" +
                    match.Value,
                MermaidRenderState.Rendering =>
                    $"> *正在渲染 Mermaid 图表，稍后自动显示…*\n\n{match.Value}",
                MermaidRenderState.Failed =>
                    $"> *Mermaid 图表渲染暂不可用（已保留源码）*\n\n{match.Value}",
                _ => match.Value,
            };
        });
    }

    public static string? ExtractLastCodeBlock(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return null;
        }

        var matches = ClosedCodeBlockRegex().Matches(markdown);
        if (matches.Count > 0)
        {
            return matches[^1].Groups[1].Value.Trim('\r', '\n');
        }

        var openIdx = markdown.LastIndexOf("```", StringComparison.Ordinal);
        if (openIdx >= 0)
        {
            var afterFence = markdown[(openIdx + 3)..];
            var nl = afterFence.IndexOf('\n');
            if (nl >= 0 && nl + 1 < afterFence.Length)
            {
                var candidate = afterFence[(nl + 1)..].Trim('\r', '\n');
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static string FormatRelativeTime(long unixMs)
    {
        if (unixMs <= 0)
        {
            return string.Empty;
        }

        var dt = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
        var diff = DateTimeOffset.Now - dt;
        if (diff.TotalSeconds < 60)
        {
            return "刚刚";
        }

        if (diff.TotalMinutes < 60)
        {
            return $"{(int)diff.TotalMinutes} 分钟前";
        }

        if (diff.TotalHours < 24 && dt.Date == DateTimeOffset.Now.Date)
        {
            return $"{(int)diff.TotalHours} 小时前";
        }

        if (dt.Date == DateTimeOffset.Now.Date.AddDays(-1))
        {
            return $"昨天 {dt:HH:mm}";
        }

        return dt.Year == DateTimeOffset.Now.Year
            ? dt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
            : dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static string FormatAbsoluteTime(long unixMs)
    {
        if (unixMs <= 0)
        {
            return string.Empty;
        }

        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime()
            .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public static string GenerateAutoTitle(string firstUserPrompt)
    {
        if (string.IsNullOrWhiteSpace(firstUserPrompt))
        {
            return "新对话";
        }

        var singleLine = firstUserPrompt
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("#", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Trim();

        while (singleLine.Contains("  ", StringComparison.Ordinal))
        {
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);
        }

        if (singleLine.Length <= 20)
        {
            return singleLine;
        }

        return singleLine[..19] + "…";
    }

    private static void AppendAssistantMessage(
        StringBuilder sb,
        string modelLabel,
        string? content,
        string? reasoning,
        MessageStatus status,
        string? errorMsg,
        long elapsedMs,
        Func<string, MermaidCacheEntry>? mermaidResolver)
    {
        sb.Append("### ").Append(modelLabel);
        if (elapsedMs > 0 && status != MessageStatus.Streaming)
        {
            sb.Append(" · `").Append((elapsedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture)).Append("s`");
        }

        sb.Append("\n\n");

        if (!string.IsNullOrWhiteSpace(reasoning))
        {
            sb.Append("> **思考过程**\n>\n");
            var lines = reasoning.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            foreach (var line in lines)
            {
                sb.Append("> ").Append(line).Append('\n');
            }

            sb.Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(content))
        {
            var rendered = TransformMermaidBlocks(content.TrimEnd(), mermaidResolver);
            sb.Append(rendered).Append("\n\n");
        }
        else if (status == MessageStatus.Streaming)
        {
            sb.Append(string.IsNullOrWhiteSpace(reasoning) ? "*正在连接模型并等待首字返回…*\n\n" : "*正在推理中…*\n\n");
        }

        switch (status)
        {
            case MessageStatus.Streaming:
                var sec = elapsedMs > 0 ? $" · {elapsedMs / 1000.0:F1}s" : string.Empty;
                var chars = (content?.Length ?? 0) + (reasoning?.Length ?? 0);
                sb.Append("> *[流式生成中] 已输出 ").Append(chars).Append(" 字").Append(sec)
                  .Append(" — 可随时按 `Esc` 关闭面板转入后台继续，或按 `Ctrl+Shift+S` 停止生成。*\n\n");
                break;

            case MessageStatus.Paused:
                sb.Append("> *[已中止/暂停] 以上已生成片段已完整保留。可按 `Ctrl+Shift+G` 继续生成，或按 `Ctrl+R` 重新生成。*\n\n");
                break;

            case MessageStatus.Error:
                sb.Append("> **[请求失败]** ").Append(string.IsNullOrWhiteSpace(errorMsg) ? "未知错误" : errorMsg)
                  .Append("\n>\n> *可按 `Ctrl+R` 重新生成，或前往「模型与 API 配置」检查设置。*\n\n");
                break;
        }

        sb.Append("---\n\n");
    }

    private static string FormatStatusBadge(SessionRunStatus status, ChatRuntimeSnapshot? live) => status switch
    {
        SessionRunStatus.Pending => "排队中",
        SessionRunStatus.Streaming => live is not null
            ? $"生成中 · {live.TotalGeneratedChars} 字 · {live.ElapsedMs / 1000.0:F1}s"
            : "生成中",
        SessionRunStatus.Paused => "已暂停",
        SessionRunStatus.CompletedUnread => "新回复",
        SessionRunStatus.Completed => "已完成",
        SessionRunStatus.Error => "异常",
        _ => "空闲",
    };

    private static MessageStatus MapRunStatusToMessageStatus(SessionRunStatus runStatus) => runStatus switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => MessageStatus.Streaming,
        SessionRunStatus.Paused => MessageStatus.Paused,
        SessionRunStatus.Error => MessageStatus.Error,
        _ => MessageStatus.Complete,
    };

    private static string EscapeInline(string text) =>
        text.Replace("*", "\\*", StringComparison.Ordinal).Replace("`", "\\`", StringComparison.Ordinal);

    [GeneratedRegex(@"```[^\r\n]*\r?\n([\s\S]*?)```", RegexOptions.Compiled)]
    private static partial Regex ClosedCodeBlockRegex();

    [GeneratedRegex(@"```mermaid\s*\r?\n([\s\S]*?)```", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex ClosedMermaidBlockRegex();
}
