using System.Globalization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    // MarkdownConversationFormatter
    public static string MdContextBanner(int activeTurns, int maxTurns, int chars, int tokens) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"> **上下文**：当前携带 **{activeTurns}/{maxTurns} 轮**（约 {chars} 字 / ~{tokens} tokens）")
        : string.Create(CultureInfo.InvariantCulture, $"> **Context**: carrying **{activeTurns}/{maxTurns} {(maxTurns == 1 ? "turn" : "turns")}** (~{chars} chars / ~{tokens} tokens)");

    public static string MdTruncatedInlineSuffix(int maxRenderedTurns, int totalTurns) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $" · 仅显示最近 **{maxRenderedTurns} 轮**（共 {totalTurns} 轮，按 `Ctrl+H` 可分页检索全部历史）")
        : string.Create(CultureInfo.InvariantCulture, $" · showing latest **{maxRenderedTurns} {(maxRenderedTurns == 1 ? "turn" : "turns")}** (of {totalTurns}; press `Ctrl+H` to browse full history)");

    public static string MdTruncatedCleanBanner(int maxRenderedTurns, int totalTurns) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"> *已显示最近 {maxRenderedTurns} / {totalTurns} 轮对话 · 按 `Ctrl+H` 检索完整历史*\n\n")
        : string.Create(CultureInfo.InvariantCulture, $"> *Showing latest {maxRenderedTurns} of {totalTurns} turns · Press `Ctrl+H` to browse full history*\n\n");

    public static string MdSessionReadyPrompt => AppLocalization.T(
        "*会话已就绪，按 `Enter` 开始提问。*",
        "*Session ready — press `Enter` to start asking.*");

    public static string MdPreviewQuestionLabel => AppLocalization.T("**提问**：", "**Prompt**: ");
    public static string MdPreviewShortQLabel => AppLocalization.T("**问**：", "**Q**: ");
    public static string MdPreviewLiveStreamingHeader => AppLocalization.T("**实时生成中：**\n\n", "**Generating live:**\n\n");
    public static string MdPreviewLatestErrorHeader => AppLocalization.T("> **[最近一次错误]**\n>\n> ", "> **[Latest Error]**\n>\n> ");
    public static string MdPreviewDeepThinking => AppLocalization.T("---\n\n*深度思考中…*", "---\n\n*Thinking deeply…*");
    public static string MdPreviewEmptySession => AppLocalization.T(
        "*该会话尚无对话内容，按 `Enter` 立即提问。*",
        "*No messages in this session yet — press `Enter` to ask.*");

    public static string MdFollowUpPrevQuestion => AppLocalization.T("**上一轮提问**：", "**Previous Prompt**: ");
    public static string MdFollowUpPrevAnswerHeader => AppLocalization.T("---\n\n**上一轮回答参考：**\n\n", "---\n\n**Previous Reply Reference:**\n\n");
    public static string MdFollowUpNoPrevReply => AppLocalization.T(
        "*当前暂无上一轮回复，直接输入问题开始本轮对话。*",
        "*No previous reply yet — type your question to begin.*");

    public static string MdTurnDetailHeading(string escapedTitle, int turnIndex) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"# {escapedTitle} — 第 {turnIndex} 轮\n\n")
        : string.Create(CultureInfo.InvariantCulture, $"# {escapedTitle} — Turn #{turnIndex}\n\n");
    public static string MdTurnDetailTimePrefix => AppLocalization.T("> 时间：", "> Time: ");
    public static string MdTurnDetailModelPrefix => AppLocalization.T(" · 模型：`", " · Model: `");
    public static string MdTurnDetailQuestionHeading => AppLocalization.T("## 提问\n\n", "## Prompt\n\n");

    public static string MdExportProviderPrefix => AppLocalization.T("- **服务商**：", "- **Provider**: ");
    public static string MdExportModelPrefix => AppLocalization.T("- **模型**：`", "- **Model**: `");
    public static string MdExportCreatedPrefix => AppLocalization.T("- **创建时间**：", "- **Created**: ");
    public static string MdExportExportedPrefix => AppLocalization.T("- **导出时间**：", "- **Exported**: ");
    public static string MdExportSystemPromptPrefix => AppLocalization.T("- **System Prompt**：", "- **System Prompt**: ");
    public static string MdExportContextDivider => AppLocalization.T(
        "\n---\n\n> *[上下文重置分割线]*\n\n---\n\n",
        "\n---\n\n> *[Context Reset Divider]*\n\n---\n\n");
    public static string MdExportUserHeading(int turnIndex, string time) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"## 用户 (#{turnIndex}) · {time}\n\n")
        : string.Create(CultureInfo.InvariantCulture, $"## User (#{turnIndex}) · {time}\n\n");

    public static string MermaidAltText => AppLocalization.T("Mermaid 图表", "Mermaid Diagram");
    public static string MermaidRenderedWithSourceHint => AppLocalization.T(
        "> *Mermaid 图表已渲染（按 `Ctrl+Shift+K` 可复制源码）*\n\n",
        "> *Mermaid diagram rendered (press `Ctrl+Shift+K` to copy source)*\n\n");
    public static string MermaidRenderedHint => AppLocalization.T(
        "> *Mermaid 图表已渲染 · 按 `Ctrl+Shift+K` 复制源码*",
        "> *Mermaid diagram rendered · Press `Ctrl+Shift+K` to copy source*");
    public static string MermaidRenderingHint => AppLocalization.T("> *正在渲染 Mermaid 图表…*\n\n", "> *Rendering Mermaid diagram…*\n\n");
    public static string MermaidRenderUnavailableHint => AppLocalization.T(
        "> *Mermaid 图表渲染暂不可用（已保留源码）*\n\n",
        "> *Mermaid rendering unavailable (source preserved)*\n\n");

    public static string RelativeTimeJustNow => AppLocalization.T("刚刚", "Just now");
    public static string RelativeTimeMinutesAgo(int minutes) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{minutes} 分钟前")
        : string.Create(CultureInfo.InvariantCulture, $"{minutes}m ago");
    public static string RelativeTimeHoursAgo(int hours) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{hours} 小时前")
        : string.Create(CultureInfo.InvariantCulture, $"{hours}h ago");
    public static string RelativeTimeYesterday(string hhmm) => AppLocalization.IsZh
        ? $"昨天 {hhmm}"
        : $"Yesterday {hhmm}";

    public static string MdContextResetBanner => AppLocalization.T(
        "\n---\n\n> *[已从此处开启新上下文 — 上方记录仅保留在本地历史，不再发送给模型]*\n\n---\n\n",
        "\n---\n\n> *[New context starts here — earlier turns remain in local history only]*\n\n---\n\n");
    public static string MdContextSummaryHeader => AppLocalization.T(
        "> **前情摘要**（已自动压缩历史上下文）\n>\n",
        "> **Context Summary** (earlier conversation compressed)\n>\n");
    public static string MdUserTurnHeading(int turnIndex) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"### 提问  `#{turnIndex}`\n\n")
        : string.Create(CultureInfo.InvariantCulture, $"### Prompt  `#{turnIndex}`\n\n");
    public static string MdReasoningCollapsed(int charCount) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"> *已完成深度思考（{charCount} 字）· 按 `Ctrl+Shift+T` 展开查看*\n\n")
        : string.Create(CultureInfo.InvariantCulture, $"> *Thought process completed ({charCount} chars) · Press `Ctrl+Shift+T` to expand*\n\n");
    public static string MdReasoningThinkingActive => AppLocalization.T("> **深度思考中…**\n>\n", "> **Thinking…**\n>\n");
    public static string MdReasoningExpandedHeader => AppLocalization.T(
        "> **思考过程**（按 `Ctrl+Shift+T` 收起）\n>\n",
        "> **Reasoning** (press `Ctrl+Shift+T` to collapse)\n>\n");
    public static string MdWaitingFirstToken => AppLocalization.T("*正在连接模型并等待首字返回…*\n\n", "*Connecting to model and waiting for first token…*\n\n");
    public static string MdReasoningInProgress => AppLocalization.T("*正在推理中…*\n\n", "*Reasoning…*\n\n");
    public static string MdInlineStreamingStatus(int chars, string secSuffix) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"> *[流式生成中] 已输出 {chars} 字{secSuffix} — 按 `Esc` 转入后台，或按 `Enter` / `Ctrl+Shift+S` 停止。*\n\n")
        : string.Create(CultureInfo.InvariantCulture, $"> *[Streaming] {chars} chars{secSuffix} — Press `Esc` to run in background, or `Enter` / `Ctrl+Shift+S` to stop.*\n\n");
    public static string MdPausedNotice => AppLocalization.T(
        "> *已暂停输出并保留以上片段 · 按 `Enter` 继续生成，或 `Ctrl+R` 重新生成。*\n\n",
        "> *Generation paused (partial reply kept) · Press `Enter` to continue or `Ctrl+R` to regenerate.*\n\n");
    public static string MdErrorNotice(string? errorMsg) => AppLocalization.IsZh
        ? $"> **[请求失败]** {(string.IsNullOrWhiteSpace(errorMsg) ? UnknownError : errorMsg)}\n>\n> *按 `Ctrl+R` 重试，或前往「模型与 API 配置」检查设置。*\n\n"
        : $"> **[Request Failed]** {(string.IsNullOrWhiteSpace(errorMsg) ? UnknownError : errorMsg)}\n>\n> *Press `Ctrl+R` to retry, or check 'AI Models & API Config'.*\n\n";

    public static string MdStatusBadge(SessionRunStatus status, int? chars = null, double? elapsedSec = null) => status switch
    {
        SessionRunStatus.Pending => AppLocalization.T("排队中", "Pending"),
        SessionRunStatus.Streaming => chars.HasValue && elapsedSec.HasValue
            ? (AppLocalization.IsZh
                ? string.Create(CultureInfo.InvariantCulture, $"生成中 · {chars.Value} 字 · {elapsedSec.Value:F1}s")
                : string.Create(CultureInfo.InvariantCulture, $"Streaming · {chars.Value} chars · {elapsedSec.Value:F1}s"))
            : AppLocalization.T("生成中", "Streaming"),
        SessionRunStatus.Paused => AppLocalization.T("已暂停", "Paused"),
        SessionRunStatus.CompletedUnread => AppLocalization.T("新回复", "Unread"),
        SessionRunStatus.Completed => AppLocalization.T("已完成", "Completed"),
        SessionRunStatus.Error => AppLocalization.T("异常", "Error"),
        _ => AppLocalization.T("空闲", "Idle"),
    };

    // CodeBlockCardBuilder
    public static string CodeBlockHeader(string langLabel, bool isAutoDetected, int lines)
    {
        if (AppLocalization.IsZh)
        {
            return isAutoDetected
                ? string.Create(CultureInfo.InvariantCulture, $"{langLabel} (自动) · {lines} 行")
                : string.Create(CultureInfo.InvariantCulture, $"{langLabel} · {lines} 行");
        }

        var lineWord = lines == 1 ? "line" : "lines";
        return isAutoDetected
            ? string.Create(CultureInfo.InvariantCulture, $"{langLabel} (Auto) · {lines} {lineWord}")
            : string.Create(CultureInfo.InvariantCulture, $"{langLabel} · {lines} {lineWord}");
    }

    public static string CodeBlockCopyButton => AppLocalization.T("复制", "Copy");

    // ImageActionCardBuilder & MarkdownImageProcessor & ImagePlaceholderRenderer
    public static string ImageDefaultAlt => AppLocalization.T("图片", "Image");
    public static string ImageBase64Title => AppLocalization.T("Base64 图片", "Base64 Image");
    public static string ImageActionRetry => AppLocalization.T("重试加载", "Retry");
    public static string ImageActionOpenInBrowser => AppLocalization.T("浏览器打开", "Open URL");
    public static string ImageActionCopyUrl => AppLocalization.T("复制链接", "Copy URL");
    public static string ImageActionOpenFile => AppLocalization.T("打开原图", "Open Image");
    public static string ImageActionCopyImage => AppLocalization.T("复制图片", "Copy Image");
    public static string ImageActionRevealFolder => AppLocalization.T("定位目录", "Show in Folder");

    public static string ImageSourceKindLabel(Services.MarkdownImageSourceKind kind) => kind switch
    {
        Services.MarkdownImageSourceKind.RemoteHttp => AppLocalization.T("网络图片", "Remote Image"),
        Services.MarkdownImageSourceKind.RemoteCached => AppLocalization.T("网络图片（已缓存）", "Remote Image (Cached)"),
        Services.MarkdownImageSourceKind.LocalFile => AppLocalization.T("本地图片", "Local Image"),
        Services.MarkdownImageSourceKind.DataUriCached => AppLocalization.T("Base64 缓存", "Cached Base64"),
        Services.MarkdownImageSourceKind.DataUriInline => AppLocalization.T("内联 Data URI", "Inline Data URI"),
        Services.MarkdownImageSourceKind.MermaidDiagram => AppLocalization.T("Mermaid 图表", "Mermaid Diagram"),
        _ => ImageDefaultAlt,
    };

    public static string ImageStatusLoadingShort => AppLocalization.T("加载中…", "Loading…");
    public static string ImageStatusFailedShort => AppLocalization.T("加载失败", "Failed");
    public static string ImageStatusCachedShort => AppLocalization.T("已缓存", "Cached");

    public static string ImagePlaceholderPrimary(bool isError, bool isCompact)
    {
        if (isError)
        {
            return isCompact
                ? AppLocalization.T("加载失败", "Load Failed")
                : AppLocalization.T("图片加载失败", "Failed to Load Image");
        }

        return isCompact
            ? AppLocalization.T("图片加载中…", "Loading…")
            : AppLocalization.T("正在加载图片…", "Loading Image…");
    }

    public static string ImagePlaceholderErrorFallback(bool isCompact) => isCompact
        ? AppLocalization.T("点击浏览器打开", "Open in browser")
        : AppLocalization.T("请点击下方重试或在浏览器中打开", "Click Retry below or open in browser");

    public static string ImagePlaceholderHostLoading(string host) => AppLocalization.IsZh
        ? $"{host} · 加载完成后将自动显示"
        : $"{host} · Will display once loaded";

    public static string ImagePlaceholderLoadingAutoShow => AppLocalization.T("加载完成后将自动显示", "Will display automatically once loaded");

    public static string ImageBlockedFallbackLabel(bool isLoading) => isLoading
        ? AppLocalization.T("图片加载中", "Loading image")
        : AppLocalization.T("图片已拦截", "Image blocked");

    public static string ImageBlockedFallbackWithAlt(string label, string alt) => AppLocalization.IsZh
        ? $"[{label}：{alt}]"
        : $"[{label}: {alt}]";

    // Zero-InlineUIContainer live streaming placeholders (prevents WinUI 3 MarkdownTextBlock LayoutCycleException)
    public static string StreamingImageLoading(string? alt) => !IsGenericImageAlt(alt)
        ? (AppLocalization.IsZh ? $"🖼️ *正在加载图片：{alt!.Trim()}…*" : $"🖼️ *Loading image: {alt!.Trim()}…*")
        : AppLocalization.T("🖼️ *正在加载图片…*", "🖼️ *Loading image…*");

    public static string StreamingImageReady(string? alt) => !IsGenericImageAlt(alt)
        ? (AppLocalization.IsZh ? $"🖼️ *图片已就绪：{alt!.Trim()}（生成完成后展示）*" : $"🖼️ *Image ready: {alt!.Trim()} (shown when finished)*")
        : AppLocalization.T("🖼️ *图片已就绪（生成完成后展示）*", "🖼️ *Image ready (shown when finished)*");

    public static string StreamingImageFailed(string? alt, string? error)
    {
        var label = !IsGenericImageAlt(alt) ? alt!.Trim() : ImageDefaultAlt;
        var reason = string.IsNullOrWhiteSpace(error) ? null : error.Trim();
        return reason is not null
            ? (AppLocalization.IsZh ? $"🖼️ *图片暂不可用：{label}（{reason}）*" : $"🖼️ *Image unavailable: {label} ({reason})*")
            : (AppLocalization.IsZh ? $"🖼️ *图片暂不可用：{label}*" : $"🖼️ *Image unavailable: {label}*");
    }

    public static string StreamingMermaidRendering => AppLocalization.T(
        "📊 *正在渲染 Mermaid 图表…*",
        "📊 *Rendering Mermaid diagram…*");

    public static string StreamingMermaidReady => AppLocalization.T(
        "📊 *Mermaid 图表已就绪（生成完成后展示）*",
        "📊 *Mermaid diagram ready (shown when finished)*");

    public static bool IsGenericImageAlt(string? alt)
    {
        var trimmed = alt?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ||
               string.Equals(trimmed, "图片", StringComparison.Ordinal) ||
               string.Equals(trimmed, "Image", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsMermaidAlt(string? alt)
    {
        var trimmed = alt?.Trim();
        return string.Equals(trimmed, "Mermaid 图表", StringComparison.Ordinal) ||
               string.Equals(trimmed, "Mermaid Diagram", StringComparison.OrdinalIgnoreCase);
    }
}
