using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ExtractedCodeBlock(
    int Index,
    string Language,
    string Code,
    int LineCount,
    string PreviewLine);

public enum MarkdownSegmentKind
{
    Markdown = 0,
    CodeBlock = 1,
    ImageActionBar = 2,
}

public sealed record MarkdownContentSegment(
    bool IsCodeBlock,
    string Content,
    string Language = "",
    int LineCount = 0,
    int CodeBlockIndex = 0,
    MarkdownSegmentKind Kind = MarkdownSegmentKind.Markdown,
    ExtractedMarkdownImage? Image = null,
    string FullInfoString = "");

public sealed record ConversationFormatOptions(
    bool CollapseCompletedReasoning = true,
    bool IncludeInlineHeader = false,
    bool IncludeInlineStreamingStatus = false,
    bool ShowMermaidSourceWhenRendered = false,
    bool HideDuplicateMarkdownSource = true,
    bool IncludeAssistantHeader = true)
{
    public static ConversationFormatOptions CleanCanvas { get; } = new(
        CollapseCompletedReasoning: true,
        IncludeInlineHeader: false,
        IncludeInlineStreamingStatus: false,
        ShowMermaidSourceWhenRendered: false,
        HideDuplicateMarkdownSource: true,
        IncludeAssistantHeader: true);

    public static ConversationFormatOptions LegacyInline { get; } = new(
        CollapseCompletedReasoning: false,
        IncludeInlineHeader: true,
        IncludeInlineStreamingStatus: true,
        ShowMermaidSourceWhenRendered: true,
        HideDuplicateMarkdownSource: false,
        IncludeAssistantHeader: true);
}

public static partial class MarkdownConversationFormatter
{
    public static string FormatConversation(
        ChatSession session,
        IReadOnlyList<ChatMessage> recentMessages,
        ChatRuntimeSnapshot? liveSnapshot,
        ContextWindowStats contextStats,
        int maxRenderedTurns,
        Func<string, MermaidCacheEntry>? mermaidResolver = null,
        ConversationFormatOptions? options = null,
        Func<string, string?>? dataUriImageResolver = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null)
    {
        var opts = options ?? ConversationFormatOptions.CleanCanvas;
        var sb = new StringBuilder(2048);

        if (opts.IncludeInlineHeader)
        {
            var providerShort = AiProviderMetadata.GetShortTagName(session.ProviderId);
            var statusBadge = FormatStatusBadge(liveSnapshot?.Status ?? session.Status, liveSnapshot);

            sb.Append("**").Append(EscapeInline(session.Title)).Append("**")
              .Append(" · `").Append(providerShort).Append(" / ").Append(session.Model).Append('`')
              .Append(" · `").Append(statusBadge).Append('`')
              .Append("\n\n");

            sb.Append(CoreStrings.MdContextBanner(contextStats.ActiveTurns, contextStats.MaxTurns, contextStats.EstimatedChars, contextStats.EstimatedTokens));

            if (session.TurnCount > maxRenderedTurns)
            {
                sb.Append(CoreStrings.MdTruncatedInlineSuffix(maxRenderedTurns, session.TurnCount));
            }

            sb.Append("\n\n---\n\n");
        }
        else if (session.TurnCount > maxRenderedTurns)
        {
            sb.Append(CoreStrings.MdTruncatedCleanBanner(maxRenderedTurns, session.TurnCount));
        }

        if (recentMessages.Count == 0 && liveSnapshot is null)
        {
            sb.Append(CoreStrings.MdSessionReadyPrompt);
            return sb.ToString();
        }

        AppendMessages(sb, session, recentMessages, liveSnapshot, mermaidResolver, opts, dataUriImageResolver, remoteImageResolver);
        return sb.ToString();
    }

    public static string FormatMessagesSegment(
        ChatSession session,
        IReadOnlyList<ChatMessage> messages,
        ChatRuntimeSnapshot? liveSnapshot,
        Func<string, MermaidCacheEntry>? mermaidResolver,
        ConversationFormatOptions options,
        Func<string, string?>? dataUriImageResolver = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null)
    {
        if (messages.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(1024);
        AppendMessages(sb, session, messages, liveSnapshot, mermaidResolver, options, dataUriImageResolver, remoteImageResolver);
        return sb.ToString();
    }

    public static string FormatSessionPreviewMarkdown(
        ChatSession session,
        ChatTurn? latestTurn,
        ChatRuntimeSnapshot? liveSnapshot)
    {
        var sb = new StringBuilder(512);

        if (liveSnapshot is not null && !string.IsNullOrWhiteSpace(liveSnapshot.CurrentContent))
        {
            if (latestTurn?.UserMessage is not null)
            {
                sb.Append(CoreStrings.MdPreviewQuestionLabel).Append(TruncateText(latestTurn.UserMessage.Content, 160)).Append("\n\n---\n\n");
            }

            var liveText = liveSnapshot.CurrentContent.Trim();
            var snippet = liveText.Length <= 520 ? liveText : "…" + liveText[^520..];
            sb.Append(CoreStrings.MdPreviewLiveStreamingHeader).Append(snippet);
            return sb.ToString();
        }

        if (session.Status == SessionRunStatus.Error && !string.IsNullOrWhiteSpace(session.LastError))
        {
            if (latestTurn?.UserMessage is not null)
            {
                sb.Append(CoreStrings.MdPreviewQuestionLabel).Append(TruncateText(latestTurn.UserMessage.Content, 160)).Append("\n\n");
            }

            sb.Append(CoreStrings.MdPreviewLatestErrorHeader).Append(session.LastError);
            return sb.ToString();
        }

        if (latestTurn is not null && (latestTurn.UserMessage is not null || latestTurn.AssistantMessage is not null))
        {
            if (latestTurn.UserMessage is not null)
            {
                sb.Append(CoreStrings.MdPreviewShortQLabel).Append(TruncateText(latestTurn.UserMessage.Content, 200)).Append("\n\n");
            }

            if (latestTurn.AssistantMessage is not null)
            {
                var reply = latestTurn.AssistantMessage.Content?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(reply))
                {
                    sb.Append("---\n\n").Append(TruncateText(reply, 620));
                }
                else if (!string.IsNullOrWhiteSpace(latestTurn.AssistantMessage.ReasoningContent))
                {
                    sb.Append(CoreStrings.MdPreviewDeepThinking);
                }
            }

            return sb.ToString();
        }

        if (!string.IsNullOrWhiteSpace(session.LastMessagePreview))
        {
            return session.LastMessagePreview;
        }

        return CoreStrings.MdPreviewEmptySession;
    }

    public static string FormatFollowUpContextPreview(ChatSession session, ChatTurn? latestTurn, ChatRuntimeSnapshot? liveSnapshot)
    {
        var sb = new StringBuilder(512);
        var reply = liveSnapshot?.CurrentContent;
        if (string.IsNullOrWhiteSpace(reply))
        {
            reply = latestTurn?.AssistantMessage?.Content;
        }

        if (latestTurn?.UserMessage is not null)
        {
            sb.Append(CoreStrings.MdFollowUpPrevQuestion).Append(TruncateText(latestTurn.UserMessage.Content, 140)).Append("\n\n");
        }

        if (!string.IsNullOrWhiteSpace(reply))
        {
            var trimmed = reply.Trim();
            var excerpt = trimmed.Length <= 700 ? trimmed : "…\n\n" + trimmed[^700..];
            sb.Append(CoreStrings.MdFollowUpPrevAnswerHeader).Append(excerpt);
        }
        else
        {
            sb.Append(CoreStrings.MdFollowUpNoPrevReply);
        }

        return sb.ToString();
    }

    public static string FormatTurnDetail(
        ChatSession session,
        ChatTurn turn,
        Func<string, MermaidCacheEntry>? mermaidResolver = null,
        bool collapseCompletedReasoning = false,
        Func<string, string?>? dataUriImageResolver = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null)
    {
        var sb = new StringBuilder(1024);
        sb.Append(CoreStrings.MdTurnDetailHeading(EscapeInline(session.Title), turn.TurnIndex));
        sb.Append(CoreStrings.MdTurnDetailTimePrefix).Append(FormatAbsoluteTime(turn.CreatedAtUtc));
        if (!string.IsNullOrWhiteSpace(turn.AssistantMessage?.Model))
        {
            sb.Append(CoreStrings.MdTurnDetailModelPrefix).Append(turn.AssistantMessage.Model).Append('`');
        }

        sb.Append("\n\n---\n\n");

        if (turn.UserMessage is not null)
        {
            var normalizedUser = MarkdownImageProcessor.NormalizeForCmdPal(
                turn.UserMessage.Content.Trim(),
                MarkdownImageOptions.Default,
                dataUriImageResolver,
                remoteImageResolver);
            sb.Append(CoreStrings.MdTurnDetailQuestionHeading).Append(normalizedUser).Append("\n\n---\n\n");
        }

        if (turn.AssistantMessage is not null)
        {
            var m = turn.AssistantMessage;
            var opts = new ConversationFormatOptions(
                CollapseCompletedReasoning: collapseCompletedReasoning,
                IncludeInlineHeader: false,
                IncludeInlineStreamingStatus: false,
                ShowMermaidSourceWhenRendered: false);
            AppendAssistantMessage(
                sb,
                m.Model ?? session.Model,
                m.Content,
                m.ReasoningContent,
                m.Status,
                m.ErrorMessage,
                m.ElapsedMs,
                mermaidResolver,
                opts,
                outputTokens: 0,
                dataUriImageResolver: dataUriImageResolver,
                remoteImageResolver: remoteImageResolver,
                normalizeImagesForCmdPal: true);
        }

        return sb.ToString();
    }

    public static string BuildExportMarkdown(ChatSession session, IReadOnlyList<ChatMessage> allMessages)
    {
        var sb = new StringBuilder(4096);
        sb.Append("# ").Append(session.Title).Append("\n\n");
        sb.Append(CoreStrings.MdExportProviderPrefix).Append(AiProviderMetadata.GetDefaultDisplayName(AiProviderMetadata.ParseProviderId(session.ProviderId))).Append('\n');
        sb.Append(CoreStrings.MdExportModelPrefix).Append(session.Model).Append("`\n");
        sb.Append(CoreStrings.MdExportCreatedPrefix).Append(FormatAbsoluteTime(session.CreatedAtUtc)).Append('\n');
        sb.Append(CoreStrings.MdExportExportedPrefix).Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('\n');
        if (!string.IsNullOrWhiteSpace(session.SystemPrompt))
        {
            sb.Append(CoreStrings.MdExportSystemPromptPrefix).Append(session.SystemPrompt.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)).Append('\n');
        }

        sb.Append("\n---\n\n");

        foreach (var msg in allMessages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.SystemDivider, StringComparison.Ordinal))
            {
                sb.Append(CoreStrings.MdExportContextDivider);
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                sb.Append(CoreStrings.MdExportUserHeading(msg.TurnIndex, FormatAbsoluteTime(msg.CreatedAtUtc)))
                  .Append(msg.Content.Trim()).Append("\n\n");
            }
            else
            {
                var traceSummary = !string.IsNullOrWhiteSpace(msg.ExecutionTraceJson)
                    ? ExecutionTraceHelper.FormatExportMarkdownSummary(ExecutionTraceCodec.Deserialize(msg.ExecutionTraceJson))
                    : string.Empty;
                var exportContent = string.IsNullOrEmpty(traceSummary)
                    ? msg.Content
                    : (string.IsNullOrWhiteSpace(msg.Content) ? traceSummary.TrimEnd() : traceSummary + msg.Content);

                AppendAssistantMessage(
                    sb,
                    msg.Model ?? session.Model,
                    exportContent,
                    msg.ReasoningContent,
                    msg.Status,
                    msg.ErrorMessage,
                    msg.ElapsedMs,
                    mermaidResolver: null,
                    ConversationFormatOptions.LegacyInline,
                    outputTokens: 0,
                    dataUriImageResolver: null,
                    normalizeImagesForCmdPal: false);
            }
        }

        return sb.ToString();
    }

    public static string TransformMermaidBlocks(
        string markdown,
        Func<string, MermaidCacheEntry>? mermaidResolver,
        bool showSourceWhenRendered = false,
        bool streamingTextOnly = false)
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
            if (streamingTextOnly)
            {
                return entry.State switch
                {
                    MermaidRenderState.Ready => CoreStrings.StreamingMermaidReady,
                    MermaidRenderState.Rendering => CoreStrings.StreamingMermaidRendering,
                    MermaidRenderState.Failed => $"{CoreStrings.MermaidRenderUnavailableHint}{match.Value}",
                    _ => match.Value,
                };
            }

            return entry.State switch
            {
                MermaidRenderState.Ready when !string.IsNullOrWhiteSpace(entry.ImageFilePath) =>
                    showSourceWhenRendered
                        ? $"![{CoreStrings.MermaidAltText}]({new Uri(entry.ImageFilePath, UriKind.Absolute).AbsoluteUri}?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)\n\n" +
                          CoreStrings.MermaidRenderedWithSourceHint +
                          match.Value
                        : $"![{CoreStrings.MermaidAltText}]({new Uri(entry.ImageFilePath, UriKind.Absolute).AbsoluteUri}?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)\n\n" +
                          CoreStrings.MermaidRenderedHint,
                MermaidRenderState.Rendering when !string.IsNullOrWhiteSpace(entry.LoadingPlaceholderFilePath) =>
                    $"![{CoreStrings.MermaidAltText}]({new Uri(entry.LoadingPlaceholderFilePath, UriKind.Absolute).AbsoluteUri}?--x-cmdpal-fit=none&--x-cmdpal-width={ImagePlaceholderRenderer.DefaultMermaidSpinnerSize}&--x-cmdpal-height={ImagePlaceholderRenderer.DefaultMermaidSpinnerSize})\n\n" +
                    CoreStrings.MermaidRenderingHint.TrimEnd(),
                MermaidRenderState.Rendering =>
                    $"{CoreStrings.MermaidRenderingHint}{match.Value}",
                MermaidRenderState.Failed =>
                    $"{CoreStrings.MermaidRenderUnavailableHint}{match.Value}",
                _ => match.Value,
            };
        });
    }

    public static IReadOnlyList<ExtractedCodeBlock> ExtractAllCodeBlocks(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        var result = new List<ExtractedCodeBlock>();
        var matches = ClosedCodeBlockWithLangRegex().Matches(markdown);
        var lastMatchEnd = 0;

        foreach (Match match in matches)
        {
            var lang = match.Groups[1].Value.Trim();
            var code = match.Groups[2].Value.Trim('\r', '\n');
            lastMatchEnd = match.Index + match.Length;
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            result.Add(BuildExtractedCodeBlock(result.Count + 1, lang, code));
        }

        // Also handle an unclosed trailing code fence (e.g. during active streaming)
        if (lastMatchEnd < markdown.Length)
        {
            var tail = markdown[lastMatchEnd..];
            var openIdx = tail.IndexOf("```", StringComparison.Ordinal);
            if (openIdx >= 0)
            {
                var afterFence = tail[(openIdx + 3)..];
                var nl = afterFence.IndexOf('\n');
                if (nl >= 0 && nl + 1 < afterFence.Length)
                {
                    var lang = afterFence[..nl].Trim('\r', ' ', '\t');
                    var candidate = afterFence[(nl + 1)..].Trim('\r', '\n');
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        result.Add(BuildExtractedCodeBlock(result.Count + 1, lang, candidate));
                    }
                }
            }
        }

        return result;
    }

    public static string? ExtractLastCodeBlock(string? markdown)
    {
        var blocks = ExtractAllCodeBlocks(markdown);
        return blocks.Count > 0 ? blocks[^1].Code : null;
    }

    public static IReadOnlyList<MarkdownContentSegment> SplitIntoSegments(string? markdown, int maxCodeCardChars = 20_000)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return [];
        }

        if (!markdown.Contains("```", StringComparison.Ordinal) && !markdown.Contains("~~~", StringComparison.Ordinal))
        {
            return [new MarkdownContentSegment(false, markdown)];
        }

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var segments = new List<MarkdownContentSegment>();
        var proseStart = 0;
        var pos = 0;
        var len = normalized.Length;
        var codeBlockIndex = 0;

        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;
        var fenceOpenLineStart = 0;
        var codeBodyStart = 0;
        var fenceLang = string.Empty;
        var fenceFullInfo = string.Empty;

        while (pos < len)
        {
            var lineStart = pos;
            var nlIndex = normalized.IndexOf('\n', pos);
            var lineEnd = nlIndex >= 0 ? nlIndex : len;
            var nextPos = nlIndex >= 0 ? nlIndex + 1 : len;

            // Count up to 3 leading spaces (CommonMark fenced code block indentation rule)
            var scan = lineStart;
            var spaces = 0;
            while (scan < lineEnd && normalized[scan] == ' ' && spaces < 4)
            {
                scan++;
                spaces++;
            }

            if (!inFence)
            {
                if (spaces <= 3 && scan < lineEnd && normalized[scan] is '`' or '~')
                {
                    var ch = normalized[scan];
                    var count = 0;
                    while (scan + count < lineEnd && normalized[scan + count] == ch)
                    {
                        count++;
                    }

                    if (count >= 3)
                    {
                        var infoSpan = normalized.AsSpan(scan + count, lineEnd - (scan + count));
                        // CommonMark: backtick fence info string cannot contain backticks
                        if (ch != '`' || infoSpan.IndexOf('`') < 0)
                        {
                            inFence = true;
                            fenceChar = ch;
                            fenceLen = count;
                            fenceOpenLineStart = lineStart;
                            codeBodyStart = nextPos;
                            var trimmedInfo = infoSpan.Trim().ToString();
                            fenceFullInfo = trimmedInfo;
                            var parsedFence = VitePressCodeParser.ParseFenceInfo(trimmedInfo);
                            fenceLang = parsedFence.NormalizedLanguage;
                        }
                    }
                }
            }
            else
            {
                if (spaces <= 3 && scan < lineEnd && normalized[scan] == fenceChar)
                {
                    var count = 0;
                    while (scan + count < lineEnd && normalized[scan + count] == fenceChar)
                    {
                        count++;
                    }

                    if (count >= fenceLen && normalized.AsSpan(scan + count, lineEnd - (scan + count)).IsWhiteSpace())
                    {
                        // Found matching closing fence
                        var codeBodyLen = Math.Max(0, lineStart - codeBodyStart);
                        var rawCode = codeBodyLen > 0
                            ? normalized.Substring(codeBodyStart, codeBodyLen).TrimEnd('\n')
                            : string.Empty;

                        var isMermaid = string.Equals(fenceLang, "mermaid", StringComparison.OrdinalIgnoreCase);
                        var shouldEmitCodeCard = !isMermaid &&
                                                 !string.IsNullOrWhiteSpace(rawCode) &&
                                                 rawCode.Length <= maxCodeCardChars;

                        if (shouldEmitCodeCard)
                        {
                            if (fenceOpenLineStart > proseStart)
                            {
                                var prose = normalized[proseStart..fenceOpenLineStart].Trim('\n');
                                if (!string.IsNullOrWhiteSpace(prose))
                                {
                                    segments.Add(new MarkdownContentSegment(false, prose));
                                }
                            }

                            var lineCount = rawCode.Count(static c => c == '\n') + 1;
                            segments.Add(new MarkdownContentSegment(
                                IsCodeBlock: true,
                                Content: rawCode,
                                Language: fenceLang,
                                LineCount: lineCount,
                                CodeBlockIndex: ++codeBlockIndex,
                                Kind: MarkdownSegmentKind.CodeBlock,
                                FullInfoString: fenceFullInfo));
                            proseStart = nextPos;
                        }

                        inFence = false;
                    }
                }
            }

            pos = nextPos;
        }

        if (segments.Count == 0)
        {
            return [new MarkdownContentSegment(false, markdown)];
        }

        if (proseStart < len)
        {
            var trailingProse = normalized[proseStart..].Trim('\n');
            if (!string.IsNullOrWhiteSpace(trailingProse))
            {
                segments.Add(new MarkdownContentSegment(false, trailingProse));
            }
        }

        return segments;
    }

    public static string HideDuplicateMarkdownSourceBlocks(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown) ||
            (!markdown.Contains("```", StringComparison.Ordinal) && !markdown.Contains("~~~", StringComparison.Ordinal)))
        {
            return markdown ?? string.Empty;
        }

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var len = normalized.Length;
        var sb = new StringBuilder(len);
        var pos = 0;

        while (pos < len)
        {
            if (TryMatchClosedFence(normalized, pos, out var fenceLang, out var bodyStart, out var bodyEnd, out var afterFence))
            {
                if (IsMarkdownFenceLanguage(fenceLang))
                {
                    var codeBody = normalized[bodyStart..bodyEnd].TrimEnd('\n');
                    if (!string.IsNullOrWhiteSpace(codeBody) &&
                        TryFindImmediateDuplicateStart(normalized, afterFence, codeBody, out var duplicateStart))
                    {
                        // Skip the redundant ```markdown source block (and any optional preview bridge label);
                        // keep the rendered Markdown starting at duplicateStart verbatim.
                        pos = duplicateStart;
                        continue;
                    }
                }

                sb.Append(normalized, pos, afterFence - pos);
                pos = afterFence;
                continue;
            }

            var nl = normalized.IndexOf('\n', pos);
            var nextPos = nl >= 0 ? nl + 1 : len;
            sb.Append(normalized, pos, nextPos - pos);
            pos = nextPos;
        }

        return sb.ToString();
    }

    public static IReadOnlyList<MarkdownContentSegment> SplitIntoRichSegments(
        string? markdown,
        int maxCodeCardChars = 20_000,
        bool includeImageActionBars = true,
        int maxImageActionBars = 16,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup = null)
    {
        var baseSegments = SplitIntoSegments(markdown, maxCodeCardChars);
        if (!includeImageActionBars || maxImageActionBars <= 0 || baseSegments.Count == 0)
        {
            return baseSegments;
        }

        // First count total eligible standalone images so when a multi-turn session exceeds the cap,
        // we keep the MOST RECENT images (bottom of conversation) rather than starving the latest reply.
        var totalStandaloneImages = 0;
        foreach (var seg in baseSegments)
        {
            if (!seg.IsCodeBlock && seg.Content.Contains("![", StringComparison.Ordinal))
            {
                totalStandaloneImages += CountStandaloneImageLines(seg.Content, localPathMetadataLookup);
            }
        }

        if (totalStandaloneImages == 0)
        {
            return baseSegments;
        }

        var skipCount = Math.Max(0, totalStandaloneImages - maxImageActionBars);
        var seenCount = 0;
        var emittedBars = 0;
        var result = new List<MarkdownContentSegment>(baseSegments.Count + Math.Min(totalStandaloneImages, maxImageActionBars));

        foreach (var seg in baseSegments)
        {
            if (seg.IsCodeBlock || !seg.Content.Contains("![", StringComparison.Ordinal))
            {
                result.Add(seg);
                continue;
            }

            AppendProseWithImageActionBars(
                seg.Content,
                result,
                ref seenCount,
                skipCount,
                ref emittedBars,
                maxImageActionBars,
                localPathMetadataLookup);
        }

        return result;
    }

    private static int CountStandaloneImageLines(
        string prose,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup)
    {
        var normalized = prose.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var count = 0;
        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;

        foreach (var line in lines)
        {
            UpdateFenceState(line, ref inFence, ref fenceChar, ref fenceLen);
            if (!inFence && MarkdownImageProcessor.TryParseStandaloneImageLine(line, out _, localPathMetadataLookup: localPathMetadataLookup))
            {
                count++;
            }
        }

        return count;
    }

    private static void AppendProseWithImageActionBars(
        string prose,
        List<MarkdownContentSegment> target,
        ref int seenCount,
        int skipCount,
        ref int emittedBars,
        int maxImageActionBars,
        Func<string, RemoteImagePathMetadata?>? localPathMetadataLookup)
    {
        var normalized = prose.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var buffer = new StringBuilder(normalized.Length);

        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;

        foreach (var line in lines)
        {
            UpdateFenceState(line, ref inFence, ref fenceChar, ref fenceLen);

            if (buffer.Length > 0)
            {
                buffer.Append('\n');
            }

            buffer.Append(line);

            if (!inFence &&
                MarkdownImageProcessor.TryParseStandaloneImageLine(line, out var img, localPathMetadataLookup: localPathMetadataLookup) &&
                img is not null)
            {
                seenCount++;
                if (seenCount > skipCount && emittedBars < maxImageActionBars)
                {
                    var chunk = buffer.ToString().Trim('\n');
                    if (!string.IsNullOrWhiteSpace(chunk))
                    {
                        target.Add(new MarkdownContentSegment(false, chunk, Kind: MarkdownSegmentKind.Markdown));
                    }

                    buffer.Clear();
                    emittedBars++;
                    target.Add(new MarkdownContentSegment(
                        IsCodeBlock: false,
                        Content: line.Trim(),
                        Kind: MarkdownSegmentKind.ImageActionBar,
                        Image: img with { Index = emittedBars }));
                }
            }
        }

        var trailing = buffer.ToString().Trim('\n');
        if (!string.IsNullOrWhiteSpace(trailing))
        {
            target.Add(new MarkdownContentSegment(false, trailing, Kind: MarkdownSegmentKind.Markdown));
        }
    }

    private static bool TryMatchClosedFence(
        string text,
        int lineStart,
        out string fenceLang,
        out int bodyStart,
        out int bodyEnd,
        out int afterFence)
    {
        fenceLang = string.Empty;
        bodyStart = lineStart;
        bodyEnd = lineStart;
        afterFence = lineStart;

        var len = text.Length;
        var nl = text.IndexOf('\n', lineStart);
        var lineEnd = nl >= 0 ? nl : len;
        var nextPos = nl >= 0 ? nl + 1 : len;

        var scan = lineStart;
        var spaces = 0;
        while (scan < lineEnd && text[scan] == ' ' && spaces < 4)
        {
            scan++;
            spaces++;
        }

        if (spaces > 3 || scan >= lineEnd || text[scan] is not ('`' or '~'))
        {
            return false;
        }

        var fenceChar = text[scan];
        var fenceLen = 0;
        while (scan + fenceLen < lineEnd && text[scan + fenceLen] == fenceChar)
        {
            fenceLen++;
        }

        if (fenceLen < 3)
        {
            return false;
        }

        var infoSpan = text.AsSpan(scan + fenceLen, lineEnd - (scan + fenceLen));
        if (fenceChar == '`' && infoSpan.IndexOf('`') >= 0)
        {
            return false;
        }

        var trimmedInfo = infoSpan.Trim().ToString();
        var parsedFence = VitePressCodeParser.ParseFenceInfo(trimmedInfo);
        fenceLang = parsedFence.IsMarkdownImageTab ? "md:img" : parsedFence.NormalizedLanguage;

        bodyStart = nextPos;
        var pos = nextPos;
        while (pos < len)
        {
            var cNl = text.IndexOf('\n', pos);
            var cEnd = cNl >= 0 ? cNl : len;
            var cNext = cNl >= 0 ? cNl + 1 : len;

            var cScan = pos;
            var cSpaces = 0;
            while (cScan < cEnd && text[cScan] == ' ' && cSpaces < 4)
            {
                cScan++;
                cSpaces++;
            }

            if (cSpaces <= 3 && cScan < cEnd && text[cScan] == fenceChar)
            {
                var cCount = 0;
                while (cScan + cCount < cEnd && text[cScan + cCount] == fenceChar)
                {
                    cCount++;
                }

                if (cCount >= fenceLen && text.AsSpan(cScan + cCount, cEnd - (cScan + cCount)).IsWhiteSpace())
                {
                    bodyEnd = pos;
                    afterFence = cNext;
                    return true;
                }
            }

            pos = cNext;
        }

        return false;
    }

    private static bool IsMarkdownFenceLanguage(string lang) =>
        string.Equals(lang, "markdown", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(lang, "md", StringComparison.OrdinalIgnoreCase);

    private static bool TryFindImmediateDuplicateStart(string text, int afterFence, string codeBody, out int duplicateStart)
    {
        duplicateStart = afterFence;
        var expectedLines = ExtractNormalizedNonEmptyLines(codeBody);
        if (expectedLines.Count == 0)
        {
            return false;
        }

        var cursor = SkipBlankLines(text, afterFence);
        if (cursor >= text.Length)
        {
            return false;
        }

        if (MatchesNormalizedLinesAt(text, cursor, expectedLines))
        {
            duplicateStart = cursor;
            return true;
        }

        // Also allow a single brief preview label line between the code block and rendered duplicate
        // (e.g. "实际渲染：", "渲染效果：", "预览：", "Preview:")
        var nl = text.IndexOf('\n', cursor);
        var lineEnd = nl >= 0 ? nl : text.Length;
        var firstLine = text[cursor..lineEnd].Trim();
        if (IsPreviewBridgeLabel(firstLine))
        {
            var afterBridge = SkipBlankLines(text, nl >= 0 ? nl + 1 : text.Length);
            if (afterBridge < text.Length && MatchesNormalizedLinesAt(text, afterBridge, expectedLines))
            {
                duplicateStart = afterBridge;
                return true;
            }
        }

        return false;
    }

    private static bool IsPreviewBridgeLabel(string trimmedLine)
    {
        if (string.IsNullOrEmpty(trimmedLine) || trimmedLine.Length > 24)
        {
            return false;
        }

        var clean = trimmedLine.Trim('*', '_', ' ', '\t', ':', '：');
        return clean is "实际渲染" or "渲染效果" or "渲染结果" or "渲染预览" or "效果预览" or "预览" or "效果"
            or "Rendered" or "Preview" or "Result" or "Output";
    }

    private static List<string> ExtractNormalizedNonEmptyLines(string block)
    {
        var lines = new List<string>();
        foreach (var raw in block.Split('\n'))
        {
            var trimmedEnd = raw.TrimEnd(' ', '\t');
            if (!string.IsNullOrWhiteSpace(trimmedEnd))
            {
                lines.Add(trimmedEnd);
            }
        }

        return lines;
    }

    private static bool MatchesNormalizedLinesAt(string text, int startPos, List<string> expectedLines)
    {
        var pos = startPos;
        var matched = 0;

        while (pos < text.Length && matched < expectedLines.Count)
        {
            var nl = text.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : text.Length;
            var nextPos = nl >= 0 ? nl + 1 : text.Length;

            var candidate = text[pos..lineEnd].TrimEnd(' ', '\t');
            if (string.IsNullOrWhiteSpace(candidate))
            {
                pos = nextPos;
                continue;
            }

            if (!string.Equals(candidate, expectedLines[matched], StringComparison.Ordinal))
            {
                return false;
            }

            matched++;
            pos = nextPos;
        }

        return matched == expectedLines.Count;
    }

    private static int SkipBlankLines(string text, int startPos)
    {
        var pos = startPos;
        while (pos < text.Length)
        {
            var nl = text.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : text.Length;
            if (!text.AsSpan(pos, lineEnd - pos).IsWhiteSpace())
            {
                return pos;
            }

            pos = nl >= 0 ? nl + 1 : text.Length;
        }

        return pos;
    }

    private static void UpdateFenceState(string line, ref bool inFence, ref char fenceChar, ref int fenceLen)
    {
        var scan = 0;
        var spaces = 0;
        while (scan < line.Length && line[scan] == ' ' && spaces < 4)
        {
            scan++;
            spaces++;
        }

        if (spaces > 3 || scan >= line.Length)
        {
            return;
        }

        if (!inFence)
        {
            if (line[scan] is '`' or '~')
            {
                var ch = line[scan];
                var count = 0;
                while (scan + count < line.Length && line[scan + count] == ch)
                {
                    count++;
                }

                if (count >= 3 && (ch != '`' || line.AsSpan(scan + count).IndexOf('`') < 0))
                {
                    inFence = true;
                    fenceChar = ch;
                    fenceLen = count;
                }
            }
        }
        else if (line[scan] == fenceChar)
        {
            var count = 0;
            while (scan + count < line.Length && line[scan + count] == fenceChar)
            {
                count++;
            }

            if (count >= fenceLen && line.AsSpan(scan + count).IsWhiteSpace())
            {
                inFence = false;
            }
        }
    }

    private static ExtractedCodeBlock BuildExtractedCodeBlock(int index, string rawLang, string code)
    {
        var fenceInfo = VitePressCodeParser.ParseFenceInfo(rawLang);
        var lang = string.IsNullOrWhiteSpace(fenceInfo.NormalizedLanguage) ? "text" : fenceInfo.NormalizedLanguage;
        var cleanCode = code.Contains("[!code", StringComparison.OrdinalIgnoreCase)
            ? VitePressCodeParser.ParseCodeDocument(code, rawLang).CleanCode
            : code;
        var lines = cleanCode.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var preview = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? string.Empty;
        if (preview.Length > 72)
        {
            preview = preview[..71] + "…";
        }

        return new ExtractedCodeBlock(index, lang, cleanCode, lines.Length, preview);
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
            return CoreStrings.RelativeTimeJustNow;
        }

        if (diff.TotalMinutes < 60)
        {
            return CoreStrings.RelativeTimeMinutesAgo((int)diff.TotalMinutes);
        }

        if (diff.TotalHours < 24 && dt.Date == DateTimeOffset.Now.Date)
        {
            return CoreStrings.RelativeTimeHoursAgo((int)diff.TotalHours);
        }

        if (dt.Date == DateTimeOffset.Now.Date.AddDays(-1))
        {
            return CoreStrings.RelativeTimeYesterday(dt.ToString("HH:mm", CultureInfo.InvariantCulture));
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
            return CoreStrings.DefaultSessionTitle;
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

    private static void AppendMessages(
        StringBuilder sb,
        ChatSession session,
        IReadOnlyList<ChatMessage> messages,
        ChatRuntimeSnapshot? liveSnapshot,
        Func<string, MermaidCacheEntry>? mermaidResolver,
        ConversationFormatOptions opts,
        Func<string, string?>? dataUriImageResolver,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver)
    {
        foreach (var msg in messages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.SystemDivider, StringComparison.Ordinal))
            {
                sb.Append(CoreStrings.MdContextResetBanner);
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.ContextSummary, StringComparison.Ordinal))
            {
                sb.Append(CoreStrings.MdContextSummaryHeader);
                foreach (var line in msg.Content.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                {
                    sb.Append("> ").Append(line).Append('\n');
                }

                sb.Append("\n---\n\n");
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                sb.Append(CoreStrings.MdUserTurnHeading(msg.TurnIndex));
                var normalizedUser = MarkdownImageProcessor.NormalizeForCmdPal(
                    msg.Content.Trim(),
                    MarkdownImageOptions.Default,
                    dataUriImageResolver,
                    remoteImageResolver);
                sb.Append(normalizedUser).Append("\n\n");
                continue;
            }

            var isLiveTarget = liveSnapshot is not null && liveSnapshot.ActiveMessageId == msg.Id;
            var content = isLiveTarget ? liveSnapshot!.CurrentContent : msg.Content;
            var reasoning = isLiveTarget ? liveSnapshot!.CurrentReasoning : msg.ReasoningContent;
            var msgStatus = isLiveTarget ? MapRunStatusToMessageStatus(liveSnapshot!.Status) : msg.Status;
            var errorMsg = isLiveTarget ? liveSnapshot!.ErrorMessage : msg.ErrorMessage;
            var elapsedMs = isLiveTarget ? liveSnapshot!.ElapsedMs : msg.ElapsedMs;
            var outputTokens = isLiveTarget ? liveSnapshot!.OutputTokens : msg.OutputTokens;
            var modelLabel = string.IsNullOrWhiteSpace(msg.Model) ? session.Model : msg.Model;

            AppendAssistantMessage(
                sb,
                modelLabel,
                content,
                reasoning,
                msgStatus,
                errorMsg,
                elapsedMs,
                mermaidResolver,
                opts,
                outputTokens,
                dataUriImageResolver,
                remoteImageResolver,
                normalizeImagesForCmdPal: true);
        }
    }

    public static string? FormatAssistantMetrics(long elapsedMs, MessageStatus status, int outputTokens = 0)
    {
        if (elapsedMs <= 0 || status == MessageStatus.Streaming)
        {
            return null;
        }

        var secVal = elapsedMs / 1000.0;
        var secText = string.Create(CultureInfo.InvariantCulture, $"{secVal:F1}s");
        if (outputTokens <= 0)
        {
            return secText;
        }

        var tps = secVal >= 0.2 ? outputTokens / secVal : 0;
        return tps >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{secText} · {outputTokens} tok · {tps:F0} tok/s")
            : string.Create(CultureInfo.InvariantCulture, $"{secText} · {outputTokens} tok");
    }

    /// <summary>
    /// Formats an active streaming assistant turn as live renderable Markdown for in-place
    /// <c>MarkdownContent.Body</c> updates: renders headings, emphasis, lists, tables, code blocks,
    /// closed Mermaid diagrams (with animated loading spinner while rendering), and remote images
    /// while auto-closing incomplete trailing fences/math blocks and omitting trailing thematic breaks.
    /// </summary>
    public static string FormatStreamingMarkdown(
        string? content,
        string? reasoning,
        long elapsedMs,
        bool collapseCompletedReasoning,
        Func<string, MermaidCacheEntry>? mermaidResolver = null,
        Func<string, string?>? dataUriImageResolver = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null,
        string? activeToolStatus = null,
        bool hideDuplicateMarkdownSource = true,
        bool suppressReasoningAndToolStatus = false)
    {
        var hasContent = !string.IsNullOrWhiteSpace(content);
        var hasReasoning = !suppressReasoningAndToolStatus && !string.IsNullOrWhiteSpace(reasoning);
        var effectiveToolStatus = suppressReasoningAndToolStatus ? null : activeToolStatus;

        if (!hasContent && !hasReasoning)
        {
            if (suppressReasoningAndToolStatus)
            {
                return string.Empty;
            }

            return !string.IsNullOrWhiteSpace(effectiveToolStatus)
                ? $"*⏳ {effectiveToolStatus.Trim()}*"
                : CoreStrings.MdWaitingFirstToken.TrimEnd();
        }

        var sb = new StringBuilder(Math.Max(256, (content?.Length ?? 0) + 256));

        if (!hasContent && hasReasoning)
        {
            var trimmedReasoning = reasoning!.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
            var title = CoreStrings.ReasoningPanelThinkingTitle(elapsedMs / 1000.0);
            var charLabel = CoreStrings.ReasoningPanelCharCount(trimmedReasoning.Length);
            sb.Append("**💭 ").Append(title).Append("** · *").Append(charLabel).Append("*\n\n");
            var lines = trimmedReasoning.Split('\n');
            var start = Math.Max(0, lines.Length - Rendering.FluentReasoningCardBuilder.StreamingPreviewLineLimit);
            for (var i = start; i < lines.Length; i++)
            {
                if (i > start)
                {
                    sb.Append("  \n");
                }

                sb.Append(lines[i]);
            }

            if (!string.IsNullOrWhiteSpace(effectiveToolStatus))
            {
                sb.Append("\n\n*⏳ ").Append(effectiveToolStatus.Trim()).Append('*');
            }

            return sb.ToString().TrimEnd('\n');
        }

        if (hasReasoning)
        {
            if (collapseCompletedReasoning)
            {
                // Static single-line notice during streaming so multi-round tool-calling thinking
                // bursts do not cause redundant MarkdownContent.Body repaints while answer text is idle.
                sb.Append('*').Append(CoreStrings.StreamingReasoningCollapsedPlainText).Append("*\n\n");
            }
            else
            {
                var trimmedReasoning = reasoning!.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
                sb.Append("**💭 ").Append(CoreStrings.ReasoningPanelDoneTitle(elapsedMs / 1000.0)).Append("**\n\n");
                var lines = trimmedReasoning.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append("  \n");
                    }

                    sb.Append(lines[i]);
                }

                sb.Append("\n\n");
            }
        }

        var prepared = content!.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd();
        if (hideDuplicateMarkdownSource)
        {
            prepared = HideDuplicateMarkdownSourceBlocks(prepared);
        }

        // Pre-warm closed ```mermaid ... ``` renders and remote image downloads in the background,
        // while keeping the rapidly mutating streaming MarkdownContent.Body free of InlineUIContainer
        // elements (images, blockquotes, pipe tables, thematic breaks) that trigger WinUI 3
        // MarkdownTextBlock LayoutCycleException (0x802B0014).
        prepared = TransformMermaidBlocks(prepared, mermaidResolver, showSourceWhenRendered: false, streamingTextOnly: true);
        prepared = MarkdownImageProcessor.ReplaceImagesWithStreamingStatus(
            prepared,
            MarkdownImageOptions.Default,
            dataUriImageResolver,
            remoteImageResolver);
        prepared = FlattenStreamingLayoutUnsafeBlocks(prepared);
        prepared = StabilizeStreamingMarkdownTail(prepared);

        sb.Append(prepared);

        if (!string.IsNullOrWhiteSpace(effectiveToolStatus))
        {
            sb.Append("\n\n*⏳ ").Append(effectiveToolStatus.Trim()).Append('*');
        }

        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Converts layout-cycle-prone <c>MarkdownTextBlock</c> <c>InlineUIContainer</c> blocks
    /// (blockquotes, pipe tables, and standalone thematic breaks) outside fenced code blocks
    /// into lightweight native text/list Markdown during active streaming so WinUI 3 never
    /// hits <c>LayoutCycleException 0x802B0014</c> during live token updates. Full tables,
    /// blockquotes, images, and diagrams render cleanly once streaming completes.
    /// </summary>
    private static string FlattenStreamingLayoutUnsafeBlocks(string markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return string.Empty;
        }

        var lines = markdown.Split('\n');
        var sb = new StringBuilder(markdown.Length + 32);
        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;
        var prevBlank = true;

        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            var line = lines[i];
            var wasInFence = inFence;
            UpdateFenceState(line, ref inFence, ref fenceChar, ref fenceLen);
            if (wasInFence || inFence)
            {
                sb.Append(line);
                prevBlank = false;
                continue;
            }

            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                prevBlank = true;
                continue;
            }

            // 1. Standalone thematic break (--- / *** / ___) after blank line -> blank separator
            if (prevBlank && IsStandaloneThematicBreak(trimmed))
            {
                prevBlank = true;
                continue;
            }

            // 2. Blockquote lines (> ...) -> clean bullet items preserving inline Markdown (**bold**, links, `code`)
            if (trimmed[0] == '>')
            {
                var inner = StripQuotePrefix(trimmed);
                if (inner.Length == 0)
                {
                    prevBlank = true;
                    continue;
                }

                if (inner.StartsWith("- ", StringComparison.Ordinal) ||
                    inner.StartsWith("* ", StringComparison.Ordinal) ||
                    inner.StartsWith("+ ", StringComparison.Ordinal) ||
                    inner.StartsWith('#'))
                {
                    sb.Append(inner);
                }
                else
                {
                    sb.Append("- ").Append(inner);
                }

                prevBlank = false;
                continue;
            }

            // 3. Markdown pipe table rows (| a | b |) -> clean bullet lines (no Grid InlineUIContainer)
            if (LooksLikePipeTableRow(trimmed))
            {
                if (IsPipeTableSeparatorRow(trimmed))
                {
                    prevBlank = false;
                    continue;
                }

                var formattedRow = FormatStreamingTableRow(trimmed);
                if (!string.IsNullOrEmpty(formattedRow))
                {
                    sb.Append(formattedRow);
                }

                prevBlank = false;
                continue;
            }

            sb.Append(line);
            prevBlank = false;
        }

        return sb.ToString();
    }

    private static string StripQuotePrefix(string trimmedLine)
    {
        var idx = 0;
        while (idx < trimmedLine.Length && (trimmedLine[idx] == '>' || trimmedLine[idx] == ' ' || trimmedLine[idx] == '\t'))
        {
            idx++;
        }

        return trimmedLine[idx..].TrimEnd();
    }

    private static bool IsStandaloneThematicBreak(string trimmed)
    {
        if (trimmed.Length < 3 || trimmed[0] is not ('-' or '*' or '_'))
        {
            return false;
        }

        var marker = trimmed[0];
        var count = 0;
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == marker)
            {
                count++;
            }
            else if (trimmed[i] is not (' ' or '\t'))
            {
                return false;
            }
        }

        return count >= 3;
    }

    private static bool LooksLikePipeTableRow(string trimmed)
    {
        if (trimmed.Length < 3 || trimmed[0] != '|')
        {
            return false;
        }

        var pipeCount = 0;
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == '|' && (i == 0 || trimmed[i - 1] != '\\'))
            {
                pipeCount++;
                if (pipeCount >= 2)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsPipeTableSeparatorRow(string trimmed)
    {
        var sawDash = false;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (c == '-')
            {
                sawDash = true;
            }
            else if (c is not ('|' or ':' or ' ' or '\t'))
            {
                return false;
            }
        }

        return sawDash;
    }

    private static string FormatStreamingTableRow(string trimmed)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var start = trimmed[0] == '|' ? 1 : 0;
        var end = trimmed[^1] == '|' && (trimmed.Length < 2 || trimmed[^2] != '\\') ? trimmed.Length - 1 : trimmed.Length;

        for (var i = start; i < end; i++)
        {
            if (trimmed[i] == '\\' && i + 1 < end && trimmed[i + 1] == '|')
            {
                sb.Append('|');
                i++;
                continue;
            }

            if (trimmed[i] == '|')
            {
                cells.Add(sb.ToString().Trim());
                sb.Clear();
                continue;
            }

            sb.Append(trimmed[i]);
        }

        cells.Add(sb.ToString().Trim());
        var nonEmpty = cells.Where(static c => c.Length > 0).ToList();
        if (nonEmpty.Count == 0)
        {
            return string.Empty;
        }

        if (nonEmpty.Count == 1)
        {
            return $"- {nonEmpty[0]}";
        }

        var first = nonEmpty[0];
        var lead = first.StartsWith("**", StringComparison.Ordinal) && first.EndsWith("**", StringComparison.Ordinal)
            ? first
            : $"**{first}**";
        return $"- {lead} · {string.Join(" · ", nonEmpty.Skip(1))}";
    }

    /// <summary>
    /// Auto-closes any unclosed trailing fenced code block or display math <c>$$</c> block in an
    /// active streaming snapshot so Markdig/MarkdownTextBlock renders cleanly and never swallows
    /// trailing status footers inside an open fence.
    /// </summary>
    public static string StabilizeStreamingMarkdownTail(string markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return string.Empty;
        }

        var hasFence = markdown.Contains("```", StringComparison.Ordinal) || markdown.Contains("~~~", StringComparison.Ordinal);
        var hasMath = markdown.Contains("$$", StringComparison.Ordinal);
        if (!hasFence && !hasMath)
        {
            return markdown;
        }

        var len = markdown.Length;
        var pos = 0;
        var inFence = false;
        var fenceChar = '\0';
        var fenceLen = 0;
        var inDisplayMath = false;

        while (pos < len)
        {
            var nl = markdown.IndexOf('\n', pos);
            var lineEnd = nl >= 0 ? nl : len;
            var nextPos = nl >= 0 ? nl + 1 : len;
            var line = markdown.AsSpan(pos, lineEnd - pos);

            var scan = 0;
            var spaces = 0;
            while (scan < line.Length && line[scan] == ' ' && spaces < 4)
            {
                scan++;
                spaces++;
            }

            if (spaces <= 3 && scan < line.Length)
            {
                if (!inFence && line[scan] is '`' or '~')
                {
                    var ch = line[scan];
                    var count = 0;
                    while (scan + count < line.Length && line[scan + count] == ch)
                    {
                        count++;
                    }

                    if (count >= 3 && (ch != '`' || line[(scan + count)..].IndexOf('`') < 0))
                    {
                        inFence = true;
                        fenceChar = ch;
                        fenceLen = count;
                        pos = nextPos;
                        continue;
                    }
                }
                else if (inFence && line[scan] == fenceChar)
                {
                    var count = 0;
                    while (scan + count < line.Length && line[scan + count] == fenceChar)
                    {
                        count++;
                    }

                    if (count >= fenceLen && line[(scan + count)..].IsWhiteSpace())
                    {
                        inFence = false;
                        fenceChar = '\0';
                        fenceLen = 0;
                        pos = nextPos;
                        continue;
                    }
                }
            }

            if (!inFence && line.Trim().SequenceEqual("$$"))
            {
                inDisplayMath = !inDisplayMath;
            }

            pos = nextPos;
        }

        if (inFence)
        {
            var closingFence = new string(fenceChar, Math.Max(3, fenceLen));
            return markdown.EndsWith('\n')
                ? markdown + closingFence
                : markdown + "\n" + closingFence;
        }

        if (inDisplayMath)
        {
            return markdown.EndsWith('\n')
                ? markdown + "$$"
                : markdown + "\n$$";
        }

        return markdown;
    }

    /// <summary>
    /// Formats an active streaming assistant turn as clean, InlineUIContainer-free plain text
    /// for Command Palette's native <c>PlainTextContent</c> control. Prevents 10Hz Markdig /
    /// WinUI <c>MarkdownTextBlock</c> visual-tree teardowns (which trigger WinUI 3
    /// <c>LayoutCycleException 0x802B0014</c> on blockquotes/thematic breaks during streaming),
    /// while finalized turns render with full Adaptive Prose, VitePress code cards, and panels.
    /// </summary>
    public static string FormatStreamingPlainText(
        string? content,
        string? reasoning,
        long elapsedMs,
        bool collapseCompletedReasoning,
        string? activeToolStatus = null)
    {
        var hasContent = !string.IsNullOrWhiteSpace(content);
        var hasReasoning = !string.IsNullOrWhiteSpace(reasoning);

        if (!hasContent && !hasReasoning)
        {
            return !string.IsNullOrWhiteSpace(activeToolStatus)
                ? $"⏳ {activeToolStatus.Trim()}"
                : CoreStrings.StreamingWaitingPlainText;
        }

        var sb = new StringBuilder(Math.Max(256, (content?.Length ?? 0) + 256));

        if (!hasContent && hasReasoning)
        {
            var trimmedReasoning = reasoning!.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
            var title = CoreStrings.ReasoningPanelThinkingTitle(elapsedMs / 1000.0);
            var charLabel = CoreStrings.ReasoningPanelCharCount(trimmedReasoning.Length);
            sb.Append("💭 ").Append(title).Append(" · ").Append(charLabel);
            var lines = trimmedReasoning.Split('\n');
            var start = Math.Max(0, lines.Length - Rendering.FluentReasoningCardBuilder.StreamingPreviewLineLimit);
            for (var i = start; i < lines.Length; i++)
            {
                sb.Append('\n').Append(lines[i]);
            }

            if (!string.IsNullOrWhiteSpace(activeToolStatus))
            {
                sb.Append("\n\n⏳ ").Append(activeToolStatus.Trim());
            }

            return sb.ToString();
        }

        if (hasReasoning)
        {
            if (collapseCompletedReasoning)
            {
                // Static one-line notice during streaming so multi-round tool-calling thinking
                // bursts do not trigger redundant per-token UI repaints when answer text is idle.
                sb.Append(CoreStrings.StreamingReasoningCollapsedPlainText).Append("\n\n");
            }
            else
            {
                var trimmedReasoning = reasoning!.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
                sb.Append("💭 ").Append(CoreStrings.ReasoningPanelDoneTitle(elapsedMs / 1000.0)).Append('\n')
                  .Append(trimmedReasoning).Append("\n\n");
            }
        }

        var normalizedContent = content!.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd();
        foreach (var rawLine in normalizedContent.Split('\n'))
        {
            sb.Append(CleanStreamingQuotePrefix(rawLine)).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(activeToolStatus))
        {
            sb.Append("\n⏳ ").Append(activeToolStatus.Trim());
        }

        return sb.ToString().TrimEnd('\n');
    }

    private static string CleanStreamingQuotePrefix(string line)
    {
        if (!line.StartsWith("> ", StringComparison.Ordinal))
        {
            return line;
        }

        var inner = line[2..].TrimStart();
        if (inner.StartsWith("**", StringComparison.Ordinal))
        {
            var closeIdx = inner.IndexOf("**", 2, StringComparison.Ordinal);
            if (closeIdx > 2)
            {
                return $"• {inner[2..closeIdx]}{inner[(closeIdx + 2)..]}";
            }
        }

        return $"• {inner}";
    }

    private static void AppendAssistantMessage(
        StringBuilder sb,
        string modelLabel,
        string? content,
        string? reasoning,
        MessageStatus status,
        string? errorMsg,
        long elapsedMs,
        Func<string, MermaidCacheEntry>? mermaidResolver,
        ConversationFormatOptions opts,
        int outputTokens = 0,
        Func<string, string?>? dataUriImageResolver = null,
        Func<RemoteImageRequest, RemoteImageResolution>? remoteImageResolver = null,
        bool normalizeImagesForCmdPal = true)
    {
        if (opts.IncludeAssistantHeader)
        {
            sb.Append("### ").Append(modelLabel);
            if (elapsedMs > 0 && status != MessageStatus.Streaming)
            {
                var secVal = elapsedMs / 1000.0;
                sb.Append(" · `").Append(secVal.ToString("F1", CultureInfo.InvariantCulture)).Append("s`");
                if (outputTokens > 0)
                {
                    var tps = secVal >= 0.2 ? outputTokens / secVal : 0;
                    sb.Append(" · `").Append(outputTokens).Append(" tok");
                    if (tps >= 1)
                    {
                        sb.Append(" · ").Append(tps.ToString("F0", CultureInfo.InvariantCulture)).Append(" tok/s");
                    }

                    sb.Append('`');
                }
            }

            sb.Append("\n\n");
        }

        if (!string.IsNullOrWhiteSpace(reasoning))
        {
            var isActivelyThinkingOnly = status == MessageStatus.Streaming && string.IsNullOrWhiteSpace(content);
            var shouldCollapse = opts.CollapseCompletedReasoning && !isActivelyThinkingOnly;

            if (shouldCollapse)
            {
                var trimmedReasoning = reasoning.Trim();
                sb.Append(CoreStrings.MdReasoningCollapsed(trimmedReasoning.Length));
            }
            else
            {
                sb.Append(isActivelyThinkingOnly
                    ? CoreStrings.MdReasoningThinkingActive
                    : CoreStrings.MdReasoningExpandedHeader);
                var lines = reasoning.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                foreach (var line in lines)
                {
                    sb.Append("> ").Append(line).Append('\n');
                }

                sb.Append('\n');
            }
        }

        if (!string.IsNullOrWhiteSpace(content))
        {
            var prepared = content.TrimEnd();
            if (opts.HideDuplicateMarkdownSource)
            {
                prepared = HideDuplicateMarkdownSourceBlocks(prepared);
            }

            var rendered = TransformMermaidBlocks(prepared, mermaidResolver, opts.ShowMermaidSourceWhenRendered);
            if (normalizeImagesForCmdPal)
            {
                rendered = MarkdownImageProcessor.NormalizeForCmdPal(
                    rendered,
                    MarkdownImageOptions.Default,
                    dataUriImageResolver,
                    remoteImageResolver);
            }

            sb.Append(rendered).Append("\n\n");
        }
        else if (status == MessageStatus.Streaming)
        {
            sb.Append(string.IsNullOrWhiteSpace(reasoning) ? CoreStrings.MdWaitingFirstToken : CoreStrings.MdReasoningInProgress);
        }

        switch (status)
        {
            case MessageStatus.Streaming when opts.IncludeInlineStreamingStatus:
                var sec = elapsedMs > 0 ? string.Create(CultureInfo.InvariantCulture, $" · {elapsedMs / 1000.0:F1}s") : string.Empty;
                var chars = (content?.Length ?? 0) + (reasoning?.Length ?? 0);
                sb.Append(CoreStrings.MdInlineStreamingStatus(chars, sec));
                break;

            case MessageStatus.Paused:
                sb.Append(CoreStrings.MdPausedNotice);
                break;

            case MessageStatus.Error:
                sb.Append(CoreStrings.MdErrorNotice(errorMsg));
                break;
        }

        sb.Append("---\n\n");
    }

    private static string TruncateText(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength] + "…";
    }

    private static string FormatStatusBadge(SessionRunStatus status, ChatRuntimeSnapshot? live) =>
        CoreStrings.MdStatusBadge(
            status,
            status == SessionRunStatus.Streaming && live is not null ? live.TotalGeneratedChars : null,
            status == SessionRunStatus.Streaming && live is not null ? live.ElapsedMs / 1000.0 : null);

    private static MessageStatus MapRunStatusToMessageStatus(SessionRunStatus runStatus) => runStatus switch
    {
        SessionRunStatus.Pending or SessionRunStatus.Streaming => MessageStatus.Streaming,
        SessionRunStatus.Paused => MessageStatus.Paused,
        SessionRunStatus.Error => MessageStatus.Error,
        _ => MessageStatus.Complete,
    };

    private static string EscapeInline(string text) =>
        text.Replace("*", "\\*", StringComparison.Ordinal).Replace("`", "\\`", StringComparison.Ordinal);

    [GeneratedRegex(@"```([^\r\n]*)\r?\n([\s\S]*?)```", RegexOptions.Compiled)]
    private static partial Regex ClosedCodeBlockWithLangRegex();

    [GeneratedRegex(@"```mermaid\s*\r?\n([\s\S]*?)```", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex ClosedMermaidBlockRegex();
}
