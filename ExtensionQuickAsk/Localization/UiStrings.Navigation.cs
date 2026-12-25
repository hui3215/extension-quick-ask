using System.Globalization;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // ExtensionQuickAskCommandsProvider
    public static string ProviderDisplayName => AppLocalization.T("AI Chat（快捷 AI 对话）", "AI Chat (QuickAsk)");

    public static string TopQuickAskTitle => AppLocalization.T("快速提问 · AI Chat", "Quick Ask · AI Chat");
    public static string TopQuickAskSubtitle => AppLocalization.T(
        "打开即打字回车提问 · Tab 补全 /tr /fix @ds · Ctrl+Enter 附带剪贴板",
        "Type & Enter to ask · Tab completes /tr /fix @ds · Ctrl+Enter attaches clipboard");
    public static string TopMultilineFormTitle => AppLocalization.T("多行输入与文件 / 图片附件", "Multiline Input & Attachments");
    public static string TopNewSessionTitle => AppLocalization.T("新建定制 AI 会话", "New Custom AI Session");
    public static string TopSwitchDefaultModelTitle => AppLocalization.T("快速切换默认 AI 模型", "Switch Default AI Model");
    public static string TopSwitchDefaultModelShort => AppLocalization.T("快捷切换默认模型", "Switch Default Model");
    public static string TopProviderConfigTitle => AppLocalization.T("AI 模型与 API 配置", "AI Models & API Config");
    public static string TopProviderConfigShort => AppLocalization.T("模型与 API 配置", "Models & API Config");
    public static string TopProviderConfigSubtitle => AppLocalization.T(
        "配置 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 与自动拉取模型",
        "Configure OpenAI / Claude / DeepSeek / Gemini / Zhipu GLM and auto-fetch models");
    public static string TopToolsTitle => AppLocalization.T("AI 工具管理（Tools）", "AI Tools Management");
    public static string TopOpenGlobalSettingsTitle => AppLocalization.T("打开扩展全局设置", "Open Extension Settings");

    public static string TopContinueRecentTitle => AppLocalization.T("继续最近 AI 对话", "Continue Recent AI Chat");
    public static string TopContinueRecentEmptySubtitle => AppLocalization.T(
        "尚无历史会话，按 Enter 发起快速提问",
        "No chat history yet — press Enter to start a Quick Ask");
    public static string TopContinueRecentWithTitle(string statusPrefix, string shortTitle) => AppLocalization.IsZh
        ? $"继续对话 · {statusPrefix}{shortTitle}"
        : $"Continue · {statusPrefix}{shortTitle}";
    public static string TopContinueRecentSubtitle(string providerShort, string model, int turns, string relTime) => AppLocalization.IsZh
        ? $"{providerShort} · {model} · {turns} 轮 · {relTime}"
        : $"{providerShort} · {model} · {FormatTurnsCount(turns)} · {relTime}";
    public static string TopContinueStatusPrefix(SessionRunStatus status) => status switch
    {
        SessionRunStatus.CompletedUnread => AppLocalization.T("新回复 · ", "Unread · "),
        SessionRunStatus.Streaming or SessionRunStatus.Pending => AppLocalization.T("生成中 · ", "Streaming · "),
        SessionRunStatus.Error => AppLocalization.T("异常 · ", "Error · "),
        SessionRunStatus.Paused => AppLocalization.T("已暂停 · ", "Paused · "),
        _ => string.Empty,
    };
    public static string TopDirectFollowUp => AppLocalization.T("直接继续追问", "Quick Follow-Up");
    public static string TopCopyFullReply => AppLocalization.T("复制最新完整回复", "Copy Latest Full Reply");
    public static string TopCopyCodeBlock => AppLocalization.T("复制最新代码块", "Copy Latest Code Block");

    public static string TopSessionsListTitle => AppLocalization.T("AI 会话列表与历史", "AI Sessions & History");
    public static string TopSessionsListSubtitle => AppLocalization.T(
        "按时间/状态分组浏览、末轮问答预览与快捷复制",
        "Browse sessions by time/status with previews and quick copy");
    public static string TopViewActiveTasksTitle => AppLocalization.T("查看后台活动会话", "View Active Background Tasks");
    public static string TopClearSpecificSessionTitle => AppLocalization.T("清除指定会话信息", "Clear Specific Session");
    public static string TopClearAllSessionsTitle => AppLocalization.T("清除所有会话信息", "Clear All Sessions");

    public static string TopActiveTasksTitle => AppLocalization.T("后台活动 AI 会话", "Active Background AI Tasks");
    public static string TopActiveTasksSubtitle => AppLocalization.T(
        "实时扫读正在生成、未读新回复、已暂停或异常任务",
        "Monitor streaming, unread, paused, and failed tasks in real time");

    public static string TopTokenUsageTitle => AppLocalization.T("AI Token 用量统计", "AI Token Usage Stats");
    public static string TopTokenUsageInitialSubtitle => AppLocalization.T("今日 0 Tokens · 本月 0 Tokens", "Today 0 Tokens · Month 0 Tokens");
    public static string TopTokenUsageEmptySubtitle => AppLocalization.T(
        "暂无用量记录 · 查看活跃度热力图与多模型用量趋势",
        "No usage yet · View activity heatmap & multi-model trends");
    public static string TopTokenUsageSummary(string today, string month) => AppLocalization.IsZh
        ? $"今日 {today} Tokens · 本月 {month} Tokens"
        : $"Today {today} Tokens · Month {month} Tokens";
    public static string TopTokenUsageFallbackSubtitle => AppLocalization.T(
        "查看活跃度热力图、缓存命中率与多模型用量趋势",
        "View activity heatmap, cache hit rates, and multi-model usage trends");

    public static string TopMemoriesTitle => AppLocalization.T("AI 长期记忆库 · Memory", "AI Long-Term Memory");
    public static string TopMemoriesInitialSubtitle => AppLocalization.T(
        "暂无长期记忆 · 按 Enter 新建或用 /mem 速记",
        "No memories yet · Press Enter to create or type /mem");
    public static string TopMemoriesEmptySubtitle => AppLocalization.T(
        "暂无长期记忆 · 支持 /mem 速记与会话内 Ctrl+Shift+M 提炼",
        "No memories yet · Use /mem or press Ctrl+Shift+M in chat to extract");
    public static string TopMemoriesCounts(int total, int enabled, int pinned) => AppLocalization.IsZh
        ? $"共 {total} 条记忆 · {enabled} 条已启用 · {pinned} 条常驻"
        : $"{total} {(total == 1 ? "memory" : "memories")} · {enabled} enabled · {pinned} pinned";
    public static string TopMemoriesFallbackSubtitle => AppLocalization.T(
        "管理偏好、项目与长期约束记忆（支持 FTS5 检索与备份）",
        "Manage preferences, project notes, and standing rules (FTS5 search & backup)");

    public static string TopTodosTitle => AppLocalization.T("AI 待办清单 · Todo", "AI Todo List");
    public static string TopTodosInitialSubtitle => AppLocalization.T("待完成 0 · 今日到期 0 · 逾期 0", "0 open · 0 due today · 0 overdue");
    public static string TopTodosEmptySubtitle => AppLocalization.T(
        "暂无待办事项 · 支持 /todo 速记与 Ctrl+Enter AI 拆解",
        "No todos yet · Type /todo or press Ctrl+Enter for AI breakdown");
    public static string TopTodosCounts(int open, int dueToday, int overdue) => AppLocalization.IsZh
        ? $"待完成 {open} · 今日到期 {dueToday} · 逾期 {overdue}"
        : $"{open} open · {dueToday} due today · {overdue} overdue";
    public static string TopTodosFallbackSubtitle => AppLocalization.T(
        "自然速记、AI 任务拆解与到期提醒",
        "Quick capture, AI task breakdown, and due reminders");

    public static string LegacyPinnedMultilineTitle => AppLocalization.T("多行与附件提问", "Multiline & Attachment Ask");
    public static string LegacyPinnedNewSessionTitle => AppLocalization.T("新建 AI 会话", "New AI Session");
    public static string LegacyPinnedClearSessionTitle => AppLocalization.T("清除指定 AI 会话", "Clear Specific AI Session");
    public static string LegacyPinnedClearAllTitle => AppLocalization.T("清除所有 AI 会话", "Clear All AI Sessions");
    public static string LegacyPinnedSwitchModelTitle => AppLocalization.T("快捷切换默认 AI 模型", "Switch Default AI Model");
    public static string PinnedSessionSubtitle(string model, int turns) => $"{model} · {FormatTurnsCount(turns)}";

    public static string FormatTurnsCount(int turns) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{turns} 轮")
        : string.Create(CultureInfo.InvariantCulture, $"{turns} {(turns == 1 ? "turn" : "turns")}");

    public static string ClearAllCmdName => AppLocalization.T("清除所有会话", "Clear All Sessions");
    public static string ClearAllNothingToast => AppLocalization.T("当前没有任何可清除的 AI 会话", "No AI sessions to clear");
    public static string ClearAllRunningWarning(int running) => AppLocalization.IsZh
        ? $"\n\n注意：当前有 {running} 个后台 AI 生成任务正在运行，确认后将先安全中止全部任务再清空数据。"
        : $"\n\nNote: {running} background AI {(running == 1 ? "task is" : "tasks are")} currently running and will be stopped safely before clearing.";
    public static string ClearAllConfirmTitle(int total) => AppLocalization.IsZh
        ? $"确认永久清除全部 {total} 个 AI 会话？"
        : $"Permanently delete all {total} AI {(total == 1 ? "session" : "sessions")}?";
    public static string ClearAllConfirmDesc(string runningWarning) => AppLocalization.IsZh
        ? $"此操作将删除所有会话及历史消息记录，且不可撤销（您的 AI 平台 API Key 与全局设置将被保留）。{runningWarning}"
        : $"This permanently deletes all sessions and chat history (your API keys and global settings are preserved).{runningWarning}";
    public static string ClearAllConfirmPrimary(int total) => AppLocalization.IsZh
        ? $"确认清除全部 ({total})"
        : $"Confirm Delete All ({total})";
    public static string ClearAllSuccessToast(int total) => AppLocalization.IsZh
        ? $"已安全中止后台任务并清除全部 {total} 个 AI 会话"
        : $"Stopped background tasks and cleared all {total} AI {(total == 1 ? "session" : "sessions")}";

    // AiChatDockManager
    public static string DockBandTitle => AppLocalization.T("AI 对话状态栏", "AI Chat Status Bar");
    public static string DockIdleTitle => AppLocalization.T("AI 对话", "AI Chat");
    public static string DockIdleSubtitle => AppLocalization.T("空闲 · 快速提问", "Idle · Quick Ask");
    public static string DockQuickAskInitialSub => AppLocalization.T("快速提问", "Quick Ask");
    public static string DockQuickAskButtonTooltip => AppLocalization.T("发起新的快速提问", "Start a new Quick Ask");
    public static string DockMultiStreaming(int n) => AppLocalization.IsZh ? $"{n} 生成中" : $"{n} streaming";
    public static string DockMultiUnread(int n) => AppLocalization.IsZh ? $"{n} 未读" : $"{n} unread";
    public static string DockMultiError(int n) => AppLocalization.IsZh ? $"{n} 异常" : $"{n} error";
    public static string DockStreamingTitle(string shortTitle) => AppLocalization.IsZh ? $"生成中 · {shortTitle}" : $"Streaming · {shortTitle}";
    public static string DockStreamingProgress(int chars, string elapsed) => AppLocalization.IsZh
        ? $"已输出 {chars} 字 · {elapsed}"
        : $"{chars} chars · {elapsed}";
    public static string DockConnecting => AppLocalization.T("正在连接模型…", "Connecting to model…");
    public static string DockUnreadTitle(string shortTitle) => AppLocalization.IsZh ? $"新回复 · {shortTitle}" : $"Unread · {shortTitle}";
    public static string DockUnreadSubtitle => AppLocalization.T("后台回复已完成 · 打开查看", "Background reply ready · Open to view");
    public static string DockErrorTitle => AppLocalization.T("AI 异常", "AI Error");
    public static string DockErrorSubtitle(string shortTitle) => AppLocalization.IsZh
        ? $"{shortTitle} · 查看错误并重试"
        : $"{shortTitle} · View error & retry";
    public static string DockPausedTitle(int count) => AppLocalization.IsZh ? $"已暂停 ({count})" : $"Paused ({count})";
    public static string DockPausedSubtitle(string shortTitle) => AppLocalization.IsZh
        ? $"{shortTitle} · 继续生成"
        : $"{shortTitle} · Resume";
    public static string DockMenuNewQuickAsk => AppLocalization.T("新建快速提问", "New Quick Ask");
    public static string DockMenuStopCurrent => AppLocalization.T("停止当前生成", "Stop Current Generation");
    public static string DockMenuStoppedToast(string title) => AppLocalization.IsZh
        ? $"已停止「{title}」的生成并保留片段"
        : $"Stopped \"{title}\" and kept partial reply";
    public static string DockMenuStopAll => AppLocalization.T("停止全部后台生成", "Stop All Background Tasks");
    public static string DockMenuStopAllWithCount(int count) => AppLocalization.IsZh
        ? $"停止全部后台生成 ({count})"
        : $"Stop All Background Tasks ({count})";
    public static string DockMenuStoppedAllToast => AppLocalization.T(
        "已停止全部后台生成任务并保留片段",
        "Stopped all background tasks and kept partial replies");
    public static string DockMenuViewAllSessions => AppLocalization.T("查看全部历史会话", "View All Chat Sessions");

    // QuickAskFallbackItem
    public static string FallbackDisplayTitle => AppLocalization.T("向 AI 快速提问", "Quick Ask AI");
    public static string FallbackDefaultSubtitle => AppLocalization.T("输入任意问题一键发起 AI 对话", "Type any question to start an AI chat instantly");
    public static string FallbackOpenMemoriesTitle => AppLocalization.T("打开 AI 长期记忆库 · Memory", "Open AI Long-Term Memory");
    public static string FallbackSaveMemoryTitle(string shortContent) => AppLocalization.IsZh
        ? $"记入长期记忆：{shortContent}"
        : $"Save to Memory: {shortContent}";
    public static string FallbackSaveMemorySubtitle => AppLocalization.T(
        "Enter 零延迟本地落库（不耗 Token） · Ctrl+L 编辑分类与常驻置顶",
        "Enter to save locally (0 tokens) · Ctrl+L to edit category & pin");
    public static string FallbackSaveMemoryName => AppLocalization.T("记入长期记忆", "Save to Memory");
    public static string FallbackSavedMemoryToast(string shortTitle) => AppLocalization.IsZh
        ? $"已记入长期记忆「{shortTitle}」"
        : $"Saved memory \"{shortTitle}\"";
    public static string FallbackEditMemoryForm => AppLocalization.T("在表单中完善分类、关键词与置顶", "Edit Category, Keywords & Pin in Form");
    public static string FallbackOpenMemoriesShort => AppLocalization.T("打开 AI 长期记忆库", "Open AI Long-Term Memory");

    public static string FallbackOpenTodosTitle => AppLocalization.T("打开 AI 待办清单 · Todo", "Open AI Todo List");
    public static string FallbackNewTodoTitle(string shortTitle) => AppLocalization.IsZh
        ? $"新建待办：{shortTitle}"
        : $"New Todo: {shortTitle}";
    public static string FallbackNewTodoSubtitle(string preview) => AppLocalization.IsZh
        ? $"{preview} · Enter 立即入库 · Ctrl+L 完整表单"
        : $"{preview} · Enter to save · Ctrl+L for full form";
    public static string FallbackNewTodoName => AppLocalization.T("新建待办", "New Todo");
    public static string FallbackCreatedTodoToast(string shortTitle) => AppLocalization.IsZh
        ? $"已新建待办「{shortTitle}」"
        : $"Added todo \"{shortTitle}\"";
    public static string FallbackEditTodoForm => AppLocalization.T("在表单中完善备注与提醒时间", "Edit Notes & Reminder in Form");
    public static string FallbackOpenTodosShort => AppLocalization.T("打开 AI 待办清单", "Open AI Todo List");

    public static string FallbackClipboardPrefix => AppLocalization.T("[剪贴板] ", "[Clipboard] ");
    public static string FallbackAnalyzeClipboard => AppLocalization.T("分析当前剪贴板内容", "Analyze current clipboard content");
    public static string FallbackWebHint(string engineShort) => AppLocalization.IsZh
        ? $" · 联网：{engineShort}"
        : $" · Web: {engineShort}";
    public static string FallbackAskTitle(string prefix, string shortPrompt) => AppLocalization.IsZh
        ? $"向 AI 提问：{prefix}{shortPrompt}"
        : $"Ask AI: {prefix}{shortPrompt}";
    public static string FallbackAskSubtitle(string providerShort, string model, string webHint) => AppLocalization.IsZh
        ? $"{providerShort} · {model}{webHint} · Enter 立即回答 · Ctrl+Enter 附带剪贴板"
        : $"{providerShort} · {model}{webHint} · Enter to ask · Ctrl+Enter with clipboard";
    public static string FallbackAskWithClipboardTitle => AppLocalization.T("结合剪贴板内容提问", "Ask with Clipboard Content");
    public static string FallbackAskWithClipboardSubtitle => AppLocalization.T(
        "自动附带当前剪贴板文本或截图一起发送",
        "Automatically attach current clipboard text or screenshot");

    // IconCatalog tags & tooltips
    public static string TagPending => AppLocalization.T("排队中", "Pending");
    public static string TagStreaming => AppLocalization.T("生成中", "Streaming");
    public static string TagStreamingChars(int chars) => AppLocalization.IsZh ? $"生成中 · {chars}字" : $"Streaming · {chars}c";
    public static string TagUnread => AppLocalization.T("新回复", "Unread");
    public static string TagPaused => AppLocalization.T("已暂停", "Paused");
    public static string TagError => AppLocalization.T("异常", "Error");
    public static string TagPinned => AppLocalization.T("置顶", "Pinned");
    public static string TagDefault => AppLocalization.T("默认", "Default");
    public static string TagDisabled => AppLocalization.T("已停用", "Disabled");
    public static string TagDeprecated => AppLocalization.T("已弃用", "Deprecated");
    public static string TagDeprecatedDefaultTooltip => AppLocalization.T("该模型已被厂商标为弃用", "This model has been deprecated by its provider");
    public static string TagDefaultDeprecatedTooltip(string? note) => string.IsNullOrWhiteSpace(note)
        ? AppLocalization.T("当前默认模型已弃用，建议切换至推荐模型", "Current default model is deprecated; consider switching to a recommended model")
        : (AppLocalization.IsZh ? $"当前默认模型已弃用：{note}" : $"Current default model is deprecated: {note}");
    public static string TagRecommended => AppLocalization.T("推荐", "Recommended");
    public static string TagRecommendedTooltip => AppLocalization.T("来自模型目录的推荐模型", "Recommended model from the model catalog");
    public static string TagContextTooltip(int tokens, string? sourceLabel) => sourceLabel is not null
        ? (AppLocalization.IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"上下文窗口 {tokens:N0} tokens（{sourceLabel}）")
            : string.Create(CultureInfo.InvariantCulture, $"Context window {tokens:N0} tokens ({sourceLabel})"))
        : (AppLocalization.IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"上下文窗口 {tokens:N0} tokens")
            : string.Create(CultureInfo.InvariantCulture, $"Context window {tokens:N0} tokens"));
    public static string TagVision => AppLocalization.T("视觉", "Vision");
    public static string TagVisionTooltip(string? sourceLabel) => sourceLabel is not null
        ? (AppLocalization.IsZh ? $"支持视觉与多模态理解（{sourceLabel}）" : $"Supports vision & multimodal input ({sourceLabel})")
        : AppLocalization.T("支持视觉与多模态理解", "Supports vision & multimodal input");
    public static string TagReasoning => AppLocalization.T("推理", "Reasoning");
    public static string TagReasoningTooltip(string? sourceLabel) => sourceLabel is not null
        ? (AppLocalization.IsZh ? $"支持深度推理（{sourceLabel}）" : $"Supports deep reasoning ({sourceLabel})")
        : AppLocalization.T("支持深度推理", "Supports deep reasoning");

    // DesktopNotificationService
    public static string NotifChatErrorHeading(string title) => AppLocalization.IsZh ? $"AI 对话异常：{title}" : $"AI Chat Error: {title}";
    public static string NotifChatReplyHeading(string title) => AppLocalization.IsZh ? $"AI 新回复：{title}" : $"AI Reply Ready: {title}";
    public static string NotifChatErrorFallbackBody => AppLocalization.T(
        "请求失败，点击 Dock 栏或命令面板查看详情并重试。",
        "Request failed. Open from the Dock or Command Palette to inspect and retry.");
    public static string NotifChatReplyFallbackBody => AppLocalization.T(
        "后台回复已完成，可在 Dock 栏一键查看。",
        "Background reply finished. Open from the Dock to view.");
    public static string NotifTodoHeading(string priorityLabel, string title) => AppLocalization.IsZh
        ? $"待办提醒（{priorityLabel}）：{title}"
        : $"Todo Reminder ({priorityLabel}): {title}";
    public static string NotifTodoDue(string badge) => AppLocalization.IsZh ? $"截止：{badge}" : $"Due: {badge}";
    public static string NotifTodoFallbackBody => AppLocalization.T(
        "打开 Command Palette「AI 待办清单」查看或让 AI 协助拆解。",
        "Open 'AI Todo List' in Command Palette to view or break down with AI.");

    // ClipboardInspectionService
    public static string ClipboardFilesCount(int n) => AppLocalization.IsZh ? $"{n} 个文件" : $"{n} files";
    public static string ClipboardImagesAndTextWithFile(int imgCount, int textChars, string fileLabel) => AppLocalization.IsZh
        ? $"{imgCount} 张图片 + {textChars} 字文本（{fileLabel}）"
        : $"{imgCount} {(imgCount == 1 ? "image" : "images")} + {textChars} chars ({fileLabel})";
    public static string ClipboardImagesWithFile(int imgCount, string fileLabel) => AppLocalization.IsZh
        ? (imgCount > 1 ? $"{imgCount} 张剪贴板图片" : $"1 张剪贴板图片（{fileLabel}）")
        : (imgCount > 1 ? $"{imgCount} clipboard images" : $"1 clipboard image ({fileLabel})");
    public static string ClipboardFileText(int textChars, string fileLabel) => AppLocalization.IsZh
        ? $"{textChars} 字文件文本（{fileLabel}）"
        : $"{textChars} chars from file ({fileLabel})";
    public static string ClipboardImagesAndText(int imgCount, int textChars) => AppLocalization.IsZh
        ? $"{imgCount} 张图片 + {textChars} 字文本"
        : $"{imgCount} {(imgCount == 1 ? "image" : "images")} + {textChars} chars";
    public static string ClipboardImagesOnly(int imgCount) => AppLocalization.IsZh
        ? (imgCount > 1 ? $"{imgCount} 张剪贴板图片" : "1 张剪贴板图片")
        : (imgCount > 1 ? $"{imgCount} clipboard images" : "1 clipboard image");
    public static string ClipboardTextOnly(int textChars) => AppLocalization.IsZh
        ? $"{textChars} 字文本"
        : $"{textChars} chars text";
    public static string ClipboardEmpty => AppLocalization.T("当前剪贴板为空", "Clipboard is empty");
    public static string ClipboardEmptyMd => AppLocalization.T("*当前剪贴板为空。*", "*Clipboard is empty.*");
    public static string ClipboardImageReadyMd(string fileHint) => AppLocalization.IsZh
        ? $"> **剪贴板图片**{fileHint}：已就绪，提交时自动压缩并附带给视觉模型。\n\n"
        : $"> **Clipboard Image**{fileHint}: Ready — will be compressed and attached for vision models.\n\n";
    public static string ClipboardTextPreviewMd(int charCount, string snippet) => AppLocalization.IsZh
        ? $"**剪贴板文本**（{charCount} 字符）：\n\n```\n{snippet}\n```"
        : $"**Clipboard Text** ({charCount} chars):\n\n```\n{snippet}\n```";
    public static string ClipboardFilesTruncated => AppLocalization.T(
        "...（多个剪贴板文件总长度超限，已自动截断）",
        "... (combined clipboard files exceeded length limit and were truncated)");
    public static string ClipboardFileHeader(string fileName) => AppLocalization.IsZh
        ? $"// 剪贴板文件：{fileName}"
        : $"// Clipboard file: {fileName}";

    // NativeFilePicker
    public static string FilePickerDefaultJsonTitle => AppLocalization.T("选择要导入的 JSON 备份文件", "Select JSON Backup File to Import");
    public static string FilePickerJsonFilter => AppLocalization.T(
        "JSON 备份文件 (*.json)\0*.json\0所有文件 (*.*)\0*.*\0\0",
        "JSON Backup Files (*.json)\0*.json\0All Files (*.*)\0*.*\0\0");
    public static string FilePickerDefaultZipTitle => AppLocalization.T("选择要还原的 QuickAsk 备份包 (.zip)", "Select QuickAsk Backup Archive (.zip) to Restore");
    public static string FilePickerZipFilter => AppLocalization.T(
        "QuickAsk 备份包 (*.zip)\0*.zip\0所有文件 (*.*)\0*.*\0\0",
        "QuickAsk Backup Archives (*.zip)\0*.zip\0All Files (*.*)\0*.*\0\0");
    public static string FilePickerImagesFilter => AppLocalization.T(
        "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp)\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp\0所有文件 (*.*)\0*.*\0\0",
        "Image Files (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp)\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp\0All Files (*.*)\0*.*\0\0");
    public static string FilePickerAllAttachmentsFilter => AppLocalization.T(
        "支持的文件与图片\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.txt;*.md;*.csv;*.json;*.xml;*.yaml;*.yml;*.cs;*.py;*.js;*.ts;*.java;*.go;*.rs;*.sql;*.log;*.html;*.css\0图片文件\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp\0所有文件 (*.*)\0*.*\0\0",
        "Supported Files & Images\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.txt;*.md;*.csv;*.json;*.xml;*.yaml;*.yml;*.cs;*.py;*.js;*.ts;*.java;*.go;*.rs;*.sql;*.log;*.html;*.css\0Image Files\0*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp\0All Files (*.*)\0*.*\0\0");
    public static string FilePickerImagesTitle => AppLocalization.T("选择要发送给 AI 的图片", "Select Images to Send to AI");
    public static string FilePickerFilesTitle => AppLocalization.T("选择要附加给 AI 的文件或图片", "Select Files or Images to Attach");
    public static string FileNotFoundOrInaccessible => AppLocalization.T("所选文件不存在或无法访问", "Selected file does not exist or cannot be accessed");
    public static string FileImageEmpty(string name) => AppLocalization.IsZh ? $"图片「{name}」内容为空" : $"Image \"{name}\" is empty";
    public static string FileImageTooLargeMb(string name, double sizeMb) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"图片「{name}」大小 {sizeMb:F1} MB，超过 8 MB 限制")
        : string.Create(CultureInfo.InvariantCulture, $"Image \"{name}\" is {sizeMb:F1} MB, exceeding the 8 MB limit");
    public static string FileImageExceeds8Mb(string name) => AppLocalization.IsZh
        ? $"图片「{name}」超过 8 MB 限制"
        : $"Image \"{name}\" exceeds the 8 MB limit";
    public static string FileBinaryFormatRejected(string name, string ext) => AppLocalization.IsZh
        ? $"文件「{name}」为二进制格式（{ext}），暂不支持作为文本附件"
        : $"File \"{name}\" is a binary format ({ext}) and cannot be attached as text";
    public static string FileBinaryContentRejected(string name) => AppLocalization.IsZh
        ? $"文件「{name}」包含二进制内容，已拦截（仅支持纯文本与代码文件）"
        : $"File \"{name}\" contains binary content and was blocked (plain text and code files only)";
    public static string FileTextTruncatedNotice => AppLocalization.T(
        "...（文件较大，已自动截断至前 120 KB）",
        "... (file truncated to first 120 KB)");
    public static string FileReadFailed(string name, string error) => AppLocalization.IsZh
        ? $"无法读取「{name}」：{error}"
        : $"Cannot read \"{name}\": {error}";

    // ImageActionService
    public static string ImgNoOpenableSource => AppLocalization.T("该图片没有可打开的地址或本地文件", "This image has no openable URL or local file");
    public static string ImgPathEmpty => AppLocalization.T("图片路径为空", "Image path is empty");
    public static string ImgPathInvalid => AppLocalization.T("图片路径无效", "Invalid image path");
    public static string ImgFileMissing => AppLocalization.T("图片文件不存在或已被清理", "Image file no longer exists or was cleared");
    public static string ImgUnsafeExt => AppLocalization.T("出于安全限制，仅允许打开常见图片格式文件", "For security, only standard image file types can be opened");
    public static string ImgOpenFailed(string err) => AppLocalization.IsZh ? $"无法打开图片：{err}" : $"Failed to open image: {err}";
    public static string ImgHttpUrlOnly => AppLocalization.T("仅支持在浏览器中打开有效的 http / https 图片链接", "Only valid http/https image URLs can be opened in browser");
    public static string ImgOpenBrowserFailed(string err) => AppLocalization.IsZh ? $"无法在浏览器中打开链接：{err}" : $"Failed to open link in browser: {err}";
    public static string ImgNoRevealFile => AppLocalization.T("没有可定位的本地图片文件", "No local image file to reveal");
    public static string ImgLocalMissing => AppLocalization.T("本地图片文件不存在或已被移除", "Local image file does not exist or was removed");
    public static string ImgOpenExplorerFailed(string err) => AppLocalization.IsZh ? $"无法打开资源管理器：{err}" : $"Failed to open File Explorer: {err}";
    public static string ImgCacheDirEmpty => AppLocalization.T("缓存目录路径为空", "Cache directory path is empty");
    public static string ImgOpenDirFailed(string err) => AppLocalization.IsZh ? $"无法打开目录：{err}" : $"Failed to open directory: {err}";
    public static string ImgNoCopyableSource => AppLocalization.T("没有可复制的图片链接或路径", "No image URL or path to copy");
    public static string ImgCopiedUrl => AppLocalization.T("已复制图片链接", "Image URL copied");
    public static string ImgCopiedLocalPath => AppLocalization.T("已复制本地图片路径", "Local image path copied");
    public static string ImgRetryMissingUrl => AppLocalization.T("无法重试：缺少有效的远程图片链接", "Cannot retry: missing valid remote image URL");
    public static string ImgRetryDisabledInSettings => AppLocalization.T("已在设置中关闭远程图片加载，请先开启后再试", "Remote image loading is disabled in Settings; enable it first");
    public static string ImgRetryBlocked => AppLocalization.T("无法重试：图片链接无效或被安全策略拦截", "Cannot retry: invalid URL or blocked by security policy");
    public static string ImgReloadingToast => AppLocalization.T("正在重新加载图片…", "Reloading image…");
    public static string ImgBitmapLocalOnly => AppLocalization.T("仅本地或已缓存的图片支持直接复制位图", "Only local or cached images can be copied as bitmap");
    public static string ImgUnsupportedCopyType => AppLocalization.T("不支持复制该文件类型", "Copying this file type is not supported");
    public static string ImgCopyClipboardFailed => AppLocalization.T("复制图片到剪贴板失败", "Failed to copy image to clipboard");
    public static string ImgCopyClipboardFailedWithReason(string err) => AppLocalization.IsZh ? $"复制图片失败：{err}" : $"Failed to copy image: {err}";
    public static string ImgCopiedBitmapToast(string fileName) => AppLocalization.IsZh ? $"已复制图片到剪贴板（{fileName}）" : $"Image copied to clipboard ({fileName})";
    public static string ImgCopiedFileToast(string fileName) => AppLocalization.IsZh ? $"已复制图片文件到剪贴板（{fileName}）" : $"Image file copied to clipboard ({fileName})";
    public static string ImgClipboardBusy => AppLocalization.T("剪贴板当前正被其他程序占用，请稍后重试", "Clipboard is currently in use by another app; try again");
    public static string ImgClipboardClearFailed => AppLocalization.T("无法清空系统剪贴板", "Failed to clear system clipboard");
    public static string ImgClipboardWriteFailed => AppLocalization.T("写入系统剪贴板失败", "Failed to write to system clipboard");
    public static string ImgClipboardTimeout => AppLocalization.T("写入剪贴板超时", "Timed out writing to clipboard");
}
