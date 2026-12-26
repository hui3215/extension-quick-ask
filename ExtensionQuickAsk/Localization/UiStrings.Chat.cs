using System.Globalization;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // Common UI phrases shared across pages
    public static string CommonBack => AppLocalization.T("返回", "Back");
    public static string CommonCopy => AppLocalization.T("复制", "Copy");
    public static string CommonCopyContent => AppLocalization.T("复制内容", "Copy Content");
    public static string CommonNone => AppLocalization.T("无", "None");
    public static string CommonFile => AppLocalization.T("文件", "File");
    public static string CommonImage => AppLocalization.T("图片", "Image");
    public static string CommonTime => AppLocalization.T("时间", "Time");
    public static string CommonLastUpdated => AppLocalization.T("最近更新", "Last Updated");
    public static string CommonStatusAndModel => AppLocalization.T("状态与模型", "Status & Model");
    public static string CommonTurnNumber(int turnIndex) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"第 {turnIndex} 轮")
        : string.Create(CultureInfo.InvariantCulture, $"Turn {turnIndex}");
    public static string CommonHasReasoningTag => AppLocalization.T("含思考", "Reasoning");
    public static string CommonWebSearchTag => AppLocalization.T("联网搜索", "Web Search");
    public static string CommonLineCount(int lines) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{lines} 行")
        : string.Create(CultureInfo.InvariantCulture, $"{lines} {(lines == 1 ? "line" : "lines")}");
    public static string CommonCharCount(int chars) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{chars} 字符")
        : string.Create(CultureInfo.InvariantCulture, $"{chars} {(chars == 1 ? "char" : "chars")}");
    public static string CommonAttachmentCount(int count) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{count} 个附件")
        : string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "attachment" : "attachments")}");
    public static string CommonUploadFile => AppLocalization.T("上传文件", "Attach File");
    public static string CommonUploadFileSub => AppLocalization.T(
        "附加本地代码、文档、CSV 或图片（建议点卡片内按钮以自动保留未提交草稿）",
        "Attach local code, docs, CSV, or images (use card buttons to preserve unsaved draft)");
    public static string CommonPickImage => AppLocalization.T("选择图片", "Attach Image");
    public static string CommonPickImageSub => AppLocalization.T(
        "附加多模态图片输入（建议点卡片内按钮以自动保留未提交草稿）",
        "Attach images for multimodal models (use card buttons to preserve unsaved draft)");
    public static string CommonSwitchToSingleLine => AppLocalization.T("切换为单行输入", "Switch to Single-Line Input");
    public static string CommonSwitchToMultiLine => AppLocalization.T("切换为多行输入", "Switch to Multiline Input");
    public static string CommonSwitchModeCardHint => AppLocalization.T(
        "点击卡片内「切换模式」按钮可同时保留未提交草稿",
        "Use the card's mode toggle button to preserve unsaved draft text");
    public static string CommonClearAttachments => AppLocalization.T("清空附件", "Clear Attachments");
    public static string CommonClearAttachmentsCount(int count) => AppLocalization.IsZh
        ? $"清空已选附件 ({count})"
        : $"Clear Selected Attachments ({count})";
    public static string CommonClearAttachmentsCardHint => AppLocalization.T(
        "点击卡片内「清空附件」按钮可同时保留未提交草稿",
        "Use the card's Clear Attachments button to preserve unsaved draft");
    public static string CommonCardAddImage => AppLocalization.T("添加图片", "Add Image");
    public static string CommonCardAddFile => AppLocalization.T("添加文件", "Add File");
    public static string CommonCardSwitchSingle => AppLocalization.T("切换单行模式", "Single-Line Mode");
    public static string CommonCardSwitchMulti => AppLocalization.T("切换多行模式", "Multiline Mode");
    public static string CommonAttachClipboardToggle(string summary) => AppLocalization.IsZh
        ? $"附带剪贴板（{summary}）"
        : $"Attach clipboard ({summary})";
    public static string CommonAttachmentsAdded(int count, bool imagesOnly, string names) => AppLocalization.IsZh
        ? $"已添加 {count} 个{(imagesOnly ? "图片" : "附件")}：{names}"
        : $"Added {count} {(imagesOnly ? (count == 1 ? "image" : "images") : (count == 1 ? "attachment" : "attachments"))}: {names}";
    public static string CommonAttachmentsAddedPartial(int added, int skipped, string firstError) => AppLocalization.IsZh
        ? $"已添加 {added} 个附件，跳过 {skipped} 个：{firstError}"
        : $"Added {added} {(added == 1 ? "attachment" : "attachments")}, skipped {skipped}: {firstError}";
    public static string CommonAttachmentsSkippedMany(int skipped, string firstError) => AppLocalization.IsZh
        ? $"已跳过 {skipped} 个受限文件：{firstError}"
        : $"Skipped {skipped} restricted files: {firstError}";
    public static string CommonListSeparator => AppLocalization.T("、", ", ");

    // Clipboard & Web Prompt wrappers sent to AI
    public static string PromptAnalyzeClipboard(string clipText) => AppLocalization.IsZh
        ? $"请分析以下剪贴板内容：\n\n```\n{clipText}\n```"
        : $"Please analyze the following clipboard content:\n\n```\n{clipText}\n```";
    public static string PromptAnalyzeClipboardWithContext(string clipText) => AppLocalization.IsZh
        ? $"请结合当前上下文分析以下剪贴板内容：\n\n```\n{clipText}\n```"
        : $"Please analyze the following clipboard content in the context of our conversation:\n\n```\n{clipText}\n```";
    public static string PromptAppendClipboard(string prompt, string clipText) => AppLocalization.IsZh
        ? $"{prompt}\n\n---\n剪贴板文本：\n```\n{clipText}\n```"
        : $"{prompt}\n\n---\nClipboard text:\n```\n{clipText}\n```";
    public static string PromptSummarizeWebpage(string titleLine, string url, string content) => AppLocalization.IsZh
        ? $"请结构化总结以下网页的核心要点、关键结论与行动建议：\n\n**标题**：{titleLine}\n**链接**：{url}\n\n---\n\n{content}"
        : $"Please provide a structured summary of this webpage's key points, takeaways, and action items:\n\n**Title**: {titleLine}\n**URL**: {url}\n\n---\n\n{content}";
    public static string PromptAskAboutWebpage(string question, string titleLine, string url, string content) => AppLocalization.IsZh
        ? $"{question}\n\n---\n**参考网页**：{titleLine} ({url})\n\n{content}"
        : $"{question}\n\n---\n**Reference Webpage**: {titleLine} ({url})\n\n{content}";
    public static string PromptDefaultGreeting => AppLocalization.T(
        "你好，请问有什么我可以协助的？",
        "Hello! How can I help you today?");

    // ChatSessionPage
    public static string ChatLoadingMarkdown => AppLocalization.T("正在加载对话…", "Loading conversation…");
    public static string ChatOpenSessionName => AppLocalization.T("打开会话", "Open Session");
    public static string ChatAskNowName => AppLocalization.T("立即提问", "Ask Now");
    public static string ChatClipboardAskTitle => AppLocalization.T("剪贴板提问", "Clipboard Ask");
    public static string ChatSessionDeletedTitle => AppLocalization.T("会话已删除", "Session Deleted");
    public static string ChatSessionDeletedBody => AppLocalization.T("该会话已被删除。", "This session has been deleted.");
    public static string ChatWebSummaryTitle(string host) => AppLocalization.IsZh ? $"网页总结：{host}" : $"Web Summary: {host}";
    public static string ChatFetchingWebpageMd(string url) => AppLocalization.IsZh
        ? $"*正在抓取网页正文：`{url}` …*"
        : $"*Fetching webpage content: `{url}` …*";
    public static string ChatWebFetchFailedMd(string? err, string url) => AppLocalization.IsZh
        ? $"> **[网页抓取失败]** {err}\n\nURL：`{url}`"
        : $"> **[Webpage Fetch Failed]** {err}\n\nURL: `{url}`";
    public static string ChatHistoryTruncatedNotice(int maxRendered, int totalTurns) => AppLocalization.IsZh
        ? $"> *已显示最近 {maxRendered} / {totalTurns} 轮对话 · 按 `Ctrl+H` 检索完整历史*\n\n"
        : $"> *Showing latest {maxRendered} / {totalTurns} turns · Press `Ctrl+H` to browse full history*\n\n";
    public static string ChatConnectingStatus => AppLocalization.T(
        "正在连接模型并等待首字返回…",
        "Connecting to model and waiting for first token…");
    public static string ChatToolActiveStatus(string toolStatus, string elapsed) => AppLocalization.IsZh
        ? $"{toolStatus} · {elapsed} · 按 Esc 转后台 / Enter 停止"
        : $"{toolStatus} · {elapsed} · Esc to background / Enter to stop";
    public static string ChatStreamingStatus(int chars, string elapsed) => AppLocalization.IsZh
        ? $"生成中 · 已输出 {chars} 字 · {elapsed} · 按 Esc 转后台 / Enter 停止"
        : $"Streaming · {chars} chars · {elapsed} · Esc to background / Enter to stop";
    public static string ChatRecentErrorPrefix => AppLocalization.T("> **[最近错误]** ", "> **[Last Error]** ");
    public static string ChatNearCapacityNotice(int pct) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"> **[上下文占用达 {pct}%]** 建议按 `Ctrl+Shift+U` 将历史压缩为摘要并开启新上下文，避免截断或超额消耗。")
        : string.Create(CultureInfo.InvariantCulture, $"> **[Context at {pct}% capacity]** Press `Ctrl+Shift+U` to summarize history into a fresh context and avoid truncation.");
    public static string ChatDefaultShortcutsHint => AppLocalization.T(
        "按 `Enter` 极速追问，`Ctrl+E` 编辑上轮提问，`Ctrl+Shift+C` 复制完整回复，`Ctrl+Shift+B` 选择代码块。",
        "Press `Enter` for quick follow-up, `Ctrl+E` to edit last prompt, `Ctrl+Shift+C` to copy full reply, `Ctrl+Shift+B` to pick code blocks.");
    public static string ChatContextRealLabel(int activeTurns, int maxTurns, int inTok, int outTok, string pctText) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{activeTurns}/{maxTurns} 轮 · {inTok:N0} in / {outTok:N0} out{pctText}")
        : string.Create(CultureInfo.InvariantCulture, $"{activeTurns}/{maxTurns} turns · {inTok:N0} in / {outTok:N0} out{pctText}");
    public static string ChatContextEstLabel(int activeTurns, int maxTurns, int estTok, string pctText) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{activeTurns}/{maxTurns} 轮 · ~{estTok:N0} tokens{pctText}")
        : string.Create(CultureInfo.InvariantCulture, $"{activeTurns}/{maxTurns} turns · ~{estTok:N0} tokens{pctText}");
    public static string ChatDetailContextKey => AppLocalization.T("上下文与用量", "Context & Usage");
    public static string ChatDetailHistoryKey => AppLocalization.T("历史轮次", "History");
    public static string ChatDetailHistoryValue(int turns, int messages) => AppLocalization.IsZh
        ? $"共 {turns} 轮（{messages} 条消息）"
        : $"{FormatTurnsCount(turns)} ({messages} {(messages == 1 ? "message" : "messages")})";
    public static string ChatDetailMemoryKey => AppLocalization.T("长期记忆", "Long-Term Memory");
    public static string ChatDetailMemoryGlobalOff => AppLocalization.T("全局已关闭", "Disabled globally");
    public static string ChatDetailMemorySessionOff => AppLocalization.T("本会话已关闭", "Disabled for session");
    public static string ChatDetailMemoryHit(int count, int chars) => AppLocalization.IsZh
        ? $"已启用 · 已命中 {count} 条（{chars} 字）"
        : $"Enabled · {count} recalled ({chars} chars)";
    public static string ChatDetailMemoryReady(int enabledCount) => AppLocalization.IsZh
        ? $"已启用 · 待召回（共 {enabledCount} 条可用）"
        : $"Enabled · Ready ({enabledCount} active)";
    public static string ChatDetailWebSearchKey => AppLocalization.T("联网搜索", "Web Search");
    public static string ChatDetailWebSearchGlobalOff => AppLocalization.T("全局已关闭（/web 可单次触发）", "Disabled globally (/web still works per turn)");
    public static string ChatDetailWebSearchSessionOff => AppLocalization.T("本会话已关闭（Ctrl+Shift+W 开启）", "Disabled for session (Ctrl+Shift+W to enable)");
    public static string ChatDetailWebSearchEnabled(string engineShort) => AppLocalization.IsZh
        ? $"已启用 · {engineShort}"
        : $"Enabled · {engineShort}";
    public static string ChatDetailCacheHitKey => AppLocalization.T("提示词缓存命中", "Prompt Cache Hit");
    public static string ChatDetailReasoningKey => AppLocalization.T("思考链显示", "Reasoning Trace");
    public static string ChatDetailReasoningCollapsed => AppLocalization.T("已折叠（Ctrl+Shift+T 展开）", "Collapsed (Ctrl+Shift+T to expand)");
    public static string ChatDetailReasoningExpanded => AppLocalization.T("已展开（Ctrl+Shift+T 收起）", "Expanded (Ctrl+Shift+T to collapse)");

    // InlineFollowUpForm
    public static string InlineFollowUpPlaceholder => AppLocalization.T(
        "继续追问…",
        "Ask a follow-up…");
    public static string InlineFollowUpSend => AppLocalization.T("发送", "Send");
    public static string InlineFollowUpEmptyToast => AppLocalization.T("请输入追问内容", "Please enter a follow-up message");
    public static string InlineFollowUpThinkingAlwaysOnToast => AppLocalization.T(
        "当前模型默认始终开启深度思考，无法关闭",
        "Deep thinking is always enabled on this model");

    // QuickFollowUpPage
    public static (string Title, string Subtitle, string Prompt)[] GetQuickFollowUpPresets() =>
        AppLocalization.IsZh
            ?
            [
                ("精简为关键要点", "结论先行，压缩为高密度要点列表", "请将上述回答精简为最核心的关键要点，结论先行。"),
                ("给出完整可运行代码", "补充完整实现与边界处理，便于直接复制使用", "请基于上述内容给出完整、可直接运行的代码实现，并注明关键注意事项。"),
                ("举一个具体示例", "用直观的真实场景或输入输出示例加以说明", "请结合一个具体、贴近实战的示例进一步说明上述内容。"),
                ("翻译为更自然的中文 / 英文", "自动检测语言并输出地道专业的双语对照或译文", "请将上述内容翻译为更自然地道的中文（若当前为中文则译为专业英文），保留专业术语与格式。"),
            ]
            :
            [
                ("Distill into key takeaways", "Lead with the conclusion in a concise bullet list", "Please distill the above answer into the most essential key takeaways, leading with the conclusion."),
                ("Provide complete runnable code", "Include full implementation and edge-case handling ready to copy", "Based on the above, please provide complete, directly runnable code with key caveats noted."),
                ("Give a concrete example", "Illustrate with a realistic scenario or input/output example", "Please illustrate the above with a concrete, practical real-world example."),
                ("Translate to natural English / Chinese", "Auto-detect language and produce an idiomatic translation", "Please translate the above into natural, idiomatic English (or Chinese if it is already in English), preserving terminology and formatting."),
            ];

    public static string QuickFollowUpEditName => AppLocalization.T("编辑上一条提问", "Edit Last Prompt");
    public static string QuickFollowUpName => AppLocalization.T("继续追问", "Follow Up");
    public static string QuickFollowUpEditTitle(string shortTitle) => AppLocalization.IsZh ? $"编辑上轮提问 · {shortTitle}" : $"Edit Last Prompt · {shortTitle}";
    public static string QuickFollowUpTitle(string shortTitle) => AppLocalization.IsZh ? $"追问 · {shortTitle}" : $"Follow Up · {shortTitle}";
    public static string QuickFollowUpEditPlaceholder => AppLocalization.T(
        "修改上一条提问并按 Enter 替换重发 · Ctrl+L 切多行编辑…",
        "Edit last prompt and press Enter to resend · Ctrl+L for multiline…");
    public static string QuickFollowUpPlaceholder => AppLocalization.T(
        "输入追问回车即发 · Ctrl+Enter 附带剪贴板 · Ctrl+L 多行/附件…",
        "Type follow-up & Enter to send · Ctrl+Enter with clipboard · Ctrl+L for multiline/files…");
    public static string QuickFollowUpSessionMissingTitle => AppLocalization.T("该会话已不存在", "Session no longer exists");
    public static string QuickFollowUpSessionMissingSub => AppLocalization.T("按 Enter 返回上一页", "Press Enter to go back");
    public static string QuickFollowUpVerbEdit => AppLocalization.T("保存修改并重新生成", "Save & Regenerate");
    public static string QuickFollowUpVerbWeb => AppLocalization.T("联网搜索并追问", "Search Web & Follow Up");
    public static string QuickFollowUpVerbSend => AppLocalization.T("发送追问", "Send Follow-Up");
    public static string QuickFollowUpSendWithClipAction(string verb, string summary) => AppLocalization.IsZh
        ? $"附带剪贴板{verb}（{summary}）"
        : $"{verb} with clipboard ({summary})";
    public static string QuickFollowUpWebActionTitle => AppLocalization.T("联网搜索并发送追问", "Search Web & Send Follow-Up");
    public static string QuickFollowUpWebActionSub => AppLocalization.T(
        "显式引导 AI 本轮调用 web_search 核实最新资料",
        "Explicitly instruct AI to call web_search for fresh facts this turn");
    public static string QuickFollowUpToFormEdit => AppLocalization.T("转入多行表单编辑上轮提问", "Edit Last Prompt in Multiline Form");
    public static string QuickFollowUpToForm => AppLocalization.T("转入多行 / 附件追问表单", "Open Multiline / Attachment Form");
    public static string QuickFollowUpToFormSub => AppLocalization.T(
        "保留当前已输入内容并补充换行、文件或图片",
        "Carry over your draft to add line breaks, files, or images");
    public static string QuickFollowUpSectionEdit => AppLocalization.T("编辑并重新生成", "Edit & Regenerate");
    public static string QuickFollowUpSectionSend => AppLocalization.T("发送追问", "Send Follow-Up");
    public static string QuickFollowUpSendWithClipItemTitle(string shortQuery) => AppLocalization.IsZh
        ? $"附带剪贴板发送：{shortQuery}"
        : $"Send with clipboard: {shortQuery}";
    public static string QuickFollowUpWillAttach(string summary) => AppLocalization.IsZh
        ? $"将附带 {summary}"
        : $"Will attach {summary}";
    public static string QuickFollowUpSectionMore => AppLocalization.T("更多输入方式", "More Input Options");
    public static string QuickFollowUpContinueInFormTitle => AppLocalization.T("在多行 / 附件表单中继续编辑", "Continue Editing in Multiline / Attachment Form");
    public static string QuickFollowUpContinueInFormSub => AppLocalization.T(
        "带入当前草稿并支持换行、上传文件或图片",
        "Carry over your draft with multiline text, files, or images");
    public static string QuickFollowUpSectionClipboard => AppLocalization.T("剪贴板", "Clipboard");
    public static string QuickFollowUpAskClipTitle(string summary) => AppLocalization.IsZh
        ? $"结合剪贴板继续追问（{summary}）"
        : $"Follow up with clipboard ({summary})";
    public static string QuickFollowUpAskClipSub => AppLocalization.T(
        "直接将当前剪贴板文本或截图发给本会话继续分析",
        "Send current clipboard text or screenshot directly to this session");
    public static string QuickFollowUpSectionPresets => AppLocalization.T("快捷追问", "Quick Follow-Ups");
    public static string QuickFollowUpOpenFormTitle => AppLocalization.T("打开多行 / 附件追问表单", "Open Multiline / Attachment Form");
    public static string QuickFollowUpFormEntryTitle => AppLocalization.T("多行输入与文件 / 图片附件追问", "Multiline Input & File / Image Attachments");
    public static string QuickFollowUpFormEntrySub => AppLocalization.T(
        "适合粘贴多段代码或上传本地文档与截图",
        "Ideal for pasting code blocks or attaching local docs and screenshots");
    public static string QuickFollowUpSendClipCmdName => AppLocalization.T("附带剪贴板发送追问", "Send Follow-Up with Clipboard");
    public static string QuickFollowUpCurrentSessionKey => AppLocalization.T("当前会话", "Current Session");

    // FollowUpFormPage
    public static string FollowUpFormEditName => AppLocalization.T("编辑上一条提问（多行）", "Edit Last Prompt (Multiline)");
    public static string FollowUpFormName => AppLocalization.T("多行 / 附件追问", "Multiline / Attachment Follow-Up");
    public static string FollowUpFormTitle(string shortTitle) => AppLocalization.IsZh ? $"多行追问 · {shortTitle}" : $"Multiline Follow-Up · {shortTitle}";
    public static string FollowUpFormEmptyToast => AppLocalization.T(
        "请输入追问内容、添加附件或勾选剪贴板后再发送",
        "Enter a follow-up, attach a file, or toggle clipboard before sending");
    public static string FollowUpFormClearedToast => AppLocalization.T(
        "已清空已选附件（追问草稿已保留）",
        "Cleared attachments (draft preserved)");
    public static string FollowUpFormPlaceholderMulti => AppLocalization.T("输入多行追问或粘贴代码片段…", "Enter multiline follow-up or paste code…");
    public static string FollowUpFormPlaceholderSingle => AppLocalization.T("输入追问内容…", "Enter follow-up…");
    public static string FollowUpFormSubmitEdit => AppLocalization.T("保存并重新生成", "Save & Regenerate");
    public static string FollowUpFormLabel => AppLocalization.T("追问内容", "Follow-Up Message");

    // SessionCommandBuilder
    public static string CmdStopGen => AppLocalization.T("停止生成", "Stop Generation");
    public static string CmdStopGenToast => AppLocalization.T("已停止生成并保留已输出片段", "Stopped generation and kept partial reply");
    public static string CmdStopGenSub => AppLocalization.T("立即中止当前流式请求并保留已生成内容", "Abort current stream immediately and keep output so far");
    public static string CmdInterruptFollowUp => AppLocalization.T("打断并继续追问", "Interrupt & Follow Up");
    public static string CmdInterruptFollowUpSub => AppLocalization.T("直接输入新追问，发送时自动停止当前流式回复", "Enter a new follow-up; current stream stops on send");
    public static string CmdContinueGen => AppLocalization.T("继续生成", "Continue Generation");
    public static string CmdContinueGenErrorSub => AppLocalization.T("从上次中断处自动衔接已生成内容继续输出", "Resume seamlessly from where the previous stream stopped");
    public static string CmdContinueGenPausedSub => AppLocalization.T("从已暂停处自动衔接上下文继续输出", "Continue seamlessly from the paused response");
    public static string CmdQuickFollowUpSubBrief => AppLocalization.T("打开极速追问台（右侧同步对照上轮答案）", "Open Quick Follow-Up with latest answer preview");
    public static string CmdQuickFollowUpSubFull => AppLocalization.T("打开极速追问台（支持上轮答案对照、快捷意图与剪贴板）", "Open Quick Follow-Up (answer preview, presets & clipboard)");
    public static string CmdCopyFullReply => AppLocalization.T("复制完整回复", "Copy Full Reply");
    public static string CmdCopyFullReplySub => AppLocalization.T("复制最新一条 AI 回复的完整 Markdown", "Copy full Markdown of the latest AI reply");
    public static string CmdCopyLastCode => AppLocalization.T("复制最后一个代码块", "Copy Last Code Block");
    public static string CmdCopyLastCodeSub => AppLocalization.T("提取最新回复中的最后一个代码块或 Mermaid 源码", "Extract the last code block or Mermaid source from the latest reply");
    public static string CmdPickCodeBlock(int count) => AppLocalization.IsZh
        ? $"选择代码块复制（共 {count} 段）"
        : $"Pick Code Block to Copy ({count})";
    public static string CmdPickCodeBlockSub => AppLocalization.T("按语言/关键词筛选并预览每一段代码，回车即复制", "Filter and preview every code block; press Enter to copy");
    public static string CmdPickImages(int count) => AppLocalization.IsZh
        ? $"查看与操作图片（共 {count} 张）"
        : $"View & Manage Images ({count})";
    public static string CmdPickImagesSub => AppLocalization.T("大图预览、系统看图器打开、复制图片到剪贴板或定位缓存目录", "Preview, open in Photos, copy bitmap, or reveal cache folder");
    public static string CmdMultilineFollowUpSub => AppLocalization.T("粘贴多行代码或附加本地文件与图片追问", "Paste multiline code or attach local files and images");
    public static string CmdEditLastPrompt => AppLocalization.T("编辑上一条提问并重发", "Edit Last Prompt & Resend");
    public static string CmdEditLastPromptSub => AppLocalization.T("修改上轮提问内容并替换该轮回复，不污染上下文", "Modify the previous prompt and replace its reply cleanly");
    public static string CmdExpandReasoning => AppLocalization.T("展开深度思考过程", "Expand Reasoning Trace");
    public static string CmdCollapseReasoning => AppLocalization.T("收起深度思考过程", "Collapse Reasoning Trace");
    public static string CmdToggleReasoningSub => AppLocalization.T("切换当前会话推理链的显示与折叠状态", "Toggle visibility of reasoning traces in this session");
    public static string CmdRegenerateLast => AppLocalization.T("重新生成上一条回复", "Regenerate Last Reply");
    public static string CmdRegenerateLastSub => AppLocalization.T("使用当前模型重新生成最后一轮回答", "Regenerate the final reply with the current model");
    public static string CmdNewQuickAsk => AppLocalization.T("发起新的快速提问", "Start New Quick Ask");
    public static string CmdNewQuickAskSub => AppLocalization.T("打开极速提问台（当前对话安全保留在后台与历史中）", "Open Quick Ask (current chat remains safely saved)");
    public static string CmdSwitchSessionModel => AppLocalization.T("切换当前会话模型", "Switch Session Model");
    public static string CmdCurrentModelSub(string providerShort, string model) => AppLocalization.IsZh
        ? $"当前：{providerShort} / {model}"
        : $"Current: {providerShort} / {model}";
    public static string CmdBrowseHistory(int turns) => AppLocalization.IsZh
        ? $"浏览全部历史消息（共 {turns} 轮）"
        : $"Browse All History ({FormatTurnsCount(turns)})";
    public static string CmdBrowseHistorySub => AppLocalization.T("倒序分页懒加载、关键词检索与单轮精读", "Paginated reverse history, keyword search & per-turn view");
    public static string CmdNewContext => AppLocalization.T("从此处开启新上下文", "Start Fresh Context Here");
    public static string CmdNewContextToast => AppLocalization.T("已插入新上下文分割线（本地历史完整保留）", "Inserted new context divider (local history preserved)");
    public static string CmdNewContextSub => AppLocalization.T("重置发送给 AI 的历史记忆，完整保留本地记录", "Reset context sent to AI while keeping all local history");
    public static string CmdCompressingStatus => AppLocalization.T("正在调用模型压缩历史上下文为前情摘要…", "Summarizing conversation history into compact context…");
    public static string CmdCompressName => AppLocalization.T("压缩历史为摘要并开启新上下文", "Summarize History & Reset Context");
    public static string CmdCompressTitle => AppLocalization.T("智能压缩历史并开启新上下文", "Smart Summarize & Reset Context");
    public static string CmdCompressSub => AppLocalization.T("提炼前情摘要作为新上下文起点，既省 Token 又不失忆", "Distill a summary as the new context base to save tokens");
    public static string CmdExtractingMemoryStatus => AppLocalization.T("正在从当前对话提炼长期记忆…", "Extracting long-term memories from conversation…");
    public static string CmdExtractMemory => AppLocalization.T("从当前对话提炼记忆", "Extract Memories from Chat");
    public static string CmdExtractMemorySub => AppLocalization.T("AI 抽取稳定偏好、项目信息与约束并自动去重入库", "AI extracts preferences, project facts & rules with deduplication");
    public static string CmdExtractingTodosStatus => AppLocalization.T("正在从当前对话提取待办事项…", "Extracting todos from conversation…");
    public static string CmdExtractTodos => AppLocalization.T("从当前对话提取 Todo", "Extract Todos from Chat");
    public static string CmdExtractTodosSub => AppLocalization.T("优先零消耗提取回复中的 - [ ] 清单，无列表时自动 AI 智能提取", "Zero-token extraction of - [ ] checklists first, AI fallback otherwise");
    public static string CmdAiExtractingTodosStatus => AppLocalization.T("正在调用 AI 智能提取对话中的行动项为 Todo…", "Using AI to extract action items as todos…");
    public static string CmdAiExtractTodos => AppLocalization.T("AI 智能提取行动项为 Todo", "AI Extract Action Items to Todo");
    public static string CmdAiExtractTodosSub => AppLocalization.T("始终通过模型识别隐含下一步行动、优先级与截止日期", "Always use AI to identify next actions, priorities, and due dates");
    public static string CmdDisableSessionMemory => AppLocalization.T("本会话停用长期记忆", "Disable Memory for Session");
    public static string CmdEnableSessionMemory => AppLocalization.T("本会话启用长期记忆", "Enable Memory for Session");
    public static string CmdDisableSessionMemoryToast => AppLocalization.T("已在本会话停用长期记忆注入", "Long-term memory disabled for this session");
    public static string CmdEnableSessionMemoryToast => AppLocalization.T("已在本会话启用长期记忆注入", "Long-term memory enabled for this session");
    public static string CmdDisableSessionMemorySub => AppLocalization.T("当前会话已开启记忆召回，点击可临时隔离", "Memory recall is active; click to isolate this session");
    public static string CmdEnableSessionMemorySub => AppLocalization.T("当前会话已隔离历史记忆，点击重新开启", "Memory recall is isolated; click to re-enable");
    public static string CmdDisableSessionWeb => AppLocalization.T("本会话停用联网搜索", "Disable Web Search for Session");
    public static string CmdEnableSessionWeb => AppLocalization.T("本会话启用联网搜索", "Enable Web Search for Session");
    public static string CmdDisableSessionWebToast => AppLocalization.T("已在本会话停用联网搜索工具（/web 仍可单次触发）", "Web search disabled for this session (/web still works per turn)");
    public static string CmdEnableSessionWebToast => AppLocalization.T("已在本会话启用联网搜索工具（web_search / fetch_webpage）", "Web search enabled for this session (web_search / fetch_webpage)");
    public static string CmdDisableSessionWebSub(string engineShort) => AppLocalization.IsZh
        ? $"当前会话允许 AI 联网检索（{engineShort}）"
        : $"AI web search active in this session ({engineShort})";
    public static string CmdEnableSessionWebSub => AppLocalization.T("当前会话已禁用联网搜索，点击或按 Ctrl+Shift+W 重新开启", "Web search disabled; click or press Ctrl+Shift+W to re-enable");
    public static string CmdArchiveRename => AppLocalization.T("保存并重命名（归档）", "Save & Rename (Archive)");
    public static string CmdRenameSession => AppLocalization.T("重命名会话", "Rename Session");
    public static string CmdArchiveRenameSub => AppLocalization.T("将临时快速提问归档为正式会话", "Archive this temporary Quick Ask as a saved session");
    public static string CmdCurrentTitleSub(string title) => AppLocalization.IsZh ? $"当前标题：{title}" : $"Current title: {title}";
    public static string CmdUnpinSession => AppLocalization.T("取消置顶", "Unpin Session");
    public static string CmdPinSession => AppLocalization.T("置顶会话", "Pin Session");
    public static string CmdUnpinnedToast => AppLocalization.T("已取消置顶", "Session unpinned");
    public static string CmdPinnedToast => AppLocalization.T("已置顶该会话", "Session pinned");
    public static string CmdExportMdFile => AppLocalization.T("导出会话为本地 .md 文件", "Export Session to .md File");
    public static string CmdExportSaveToSub(string dir) => AppLocalization.IsZh ? $"保存至 {dir}" : $"Save to {dir}";
    public static string CmdCopyFullSessionMd => AppLocalization.T("复制完整会话 Markdown", "Copy Full Session Markdown");
    public static string CmdCopyFullSessionMdSub => AppLocalization.T("复制全部历史对话到剪贴板", "Copy all messages in this session to clipboard");
    public static string CmdClearMessagesTitle => AppLocalization.T("清空消息记录（保留配置）", "Clear Messages (Keep Config)");
    public static string CmdClearMessagesSub => AppLocalization.T("清除本会话所有历史消息，保留标题与模型设置", "Delete all messages while keeping title and model settings");
    public static string CmdDeleteSessionTitle => AppLocalization.T("彻底删除此会话", "Delete Session Permanently");
    public static string CmdDeleteSessionSub => AppLocalization.T("永久移除此会话及全部历史记录", "Permanently remove this session and all its history");
    public static string CmdClearMessagesName => AppLocalization.T("清空消息记录", "Clear Messages");
    public static string CmdClearRunningHint => AppLocalization.T(
        "\n\n注意：检测到该会话当前正在后台生成，确认后将先安全中止任务再清空记录。",
        "\n\nNote: This session is currently streaming in the background and will be safely stopped before clearing.");
    public static string CmdClearConfirmTitle(string title) => AppLocalization.IsZh
        ? $"确认清空「{title}」的消息记录？"
        : $"Clear all messages in \"{title}\"?";
    public static string CmdClearConfirmDesc(int turns, string model, string runningHint) => AppLocalization.IsZh
        ? $"将清空该会话内的 {turns} 轮对话记录，但保留会话标题与模型配置（{model}）以便继续复用。{runningHint}"
        : $"Deletes {FormatTurnsCount(turns)} from this session while keeping its title and model ({model}).{runningHint}";
    public static string CmdClearConfirmPrimary => AppLocalization.T("确认清空消息", "Confirm Clear Messages");
    public static string CmdClearSuccessToast(string title) => AppLocalization.IsZh
        ? $"已清空「{title}」的消息记录"
        : $"Cleared messages in \"{title}\"";
    public static string CmdDeleteSessionName => AppLocalization.T("彻底删除会话", "Delete Session");
    public static string CmdDeleteRunningHint => AppLocalization.T(
        "\n\n注意：检测到该会话当前正在后台生成，确认后将先安全中止后台任务再彻底删除。",
        "\n\nNote: This session is currently streaming in the background and will be safely stopped before deletion.");
    public static string CmdDeleteConfirmTitle(string title) => AppLocalization.IsZh
        ? $"确认彻底删除会话「{title}」？"
        : $"Permanently delete session \"{title}\"?";
    public static string CmdDeleteConfirmDesc(int turns, string runningHint) => AppLocalization.IsZh
        ? $"将永久移除该会话及其全部 {turns} 轮历史消息，此操作不可撤销。{runningHint}"
        : $"Permanently removes this session and all {FormatTurnsCount(turns)} of history. This cannot be undone.{runningHint}";
    public static string CmdDeleteConfirmPrimary => AppLocalization.T("确认彻底删除", "Confirm Delete");
    public static string CmdDeleteSuccessToast(string title) => AppLocalization.IsZh
        ? $"已删除会话「{title}」"
        : $"Deleted session \"{title}\"";
    public static string CmdDeleteAllSessionsTitle => AppLocalization.T("彻底删除所有会话", "Delete All Sessions Permanently");
    public static string CmdDeleteAllSessionsSub => AppLocalization.T(
        "安全中止后台任务并永久移除全部会话及历史记录",
        "Stop active tasks and permanently remove all sessions and history");
    public static string CmdDeleteAllSessionsName => AppLocalization.T("彻底删除所有会话", "Delete All Sessions");
    public static string CmdDeleteAllConfirmTitle(int total) => AppLocalization.IsZh
        ? $"确认彻底删除全部 {total} 个 AI 会话？"
        : $"Permanently delete all {total} AI {(total == 1 ? "session" : "sessions")}?";
    public static string CmdDeleteAllConfirmPrimary(int total) => AppLocalization.IsZh
        ? $"确认彻底删除 ({total})"
        : $"Confirm Delete All ({total})";
    public static string CmdDeleteAllSuccessToast(int total) => AppLocalization.IsZh
        ? $"已彻底删除全部 {total} 个 AI 会话"
        : $"Permanently deleted all {total} AI {(total == 1 ? "session" : "sessions")}";
    public static string CmdNoReplyToCopy => AppLocalization.T("当前会话暂无可复制的 AI 回复", "No AI reply available to copy");
    public static string CmdNoCodeBlockFound => AppLocalization.T("最新一条回复中未检测到代码块", "No code block found in the latest reply");
    public static string CmdCopiedLastCodeToast(int chars) => AppLocalization.IsZh
        ? $"已复制最后一个代码块（{chars} 字符）"
        : $"Copied last code block ({CommonCharCount(chars)})";
    public static string CmdCopiedFullReplyToast(int chars) => AppLocalization.IsZh
        ? $"已复制完整回复（{chars} 字符）"
        : $"Copied full reply ({CommonCharCount(chars)})";
    public static string CmdExportCopyName => AppLocalization.T("复制会话 Markdown", "Copy Session Markdown");
    public static string CmdExportFileName => AppLocalization.T("导出为 .md 文件", "Export to .md File");
    public static string CmdSessionMissingToast => AppLocalization.T("会话不存在或已被删除", "Session not found or already deleted");
    public static string CmdExportCopiedToast(int msgCount) => AppLocalization.IsZh
        ? $"已复制完整会话 Markdown（共 {msgCount} 条消息）"
        : $"Copied full session Markdown ({msgCount} {(msgCount == 1 ? "message" : "messages")})";
    public static string CmdExportSavedToast(string path) => AppLocalization.IsZh
        ? $"已导出至：{path}（路径已复制）"
        : $"Exported to: {path} (path copied)";
    public static string CmdExportFailedToast(string err) => AppLocalization.IsZh
        ? $"导出失败：{err}"
        : $"Export failed: {err}";

    // QuickAskLauncherPage
    public static string LauncherName => AppLocalization.T("快速提问", "Quick Ask");
    public static string LauncherPlaceholder => AppLocalization.T(
        "输入问题回车即问 · Tab 补全 /指令 与 @服务商 · Ctrl+Enter 附剪贴板 · Ctrl+L 多行/附件",
        "Type & Enter to ask · Tab completes /cmd & @provider · Ctrl+Enter with clipboard · Ctrl+L multiline");
    public static string LauncherSectionOnboarding => AppLocalization.T("快速上手", "Get Started");
    public static string LauncherOnboardingKeyTitle => AppLocalization.T("第一步：配置 AI 服务商 API Key", "Step 1: Configure AI Provider API Key");
    public static string LauncherOnboardingKeySub => AppLocalization.T(
        "支持 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 及任意兼容网关（DPAPI 加密）",
        "Supports OpenAI, Claude, DeepSeek, Gemini, Zhipu GLM & custom gateways (DPAPI encrypted)");
    public static string LauncherNoKeyTag => AppLocalization.T("未配置密钥", "No API Key");
    public static string LauncherNoKeyShortTag => AppLocalization.T("未配密钥", "No Key");
    public static string LauncherWelcomeTitle => AppLocalization.T("欢迎使用 AI Chat（QuickAsk）", "Welcome to AI Chat (QuickAsk)");
    public static string LauncherWelcomeBody => AppLocalization.T(
        "检测到尚未配置任何云端 API Key 或本地模型服务。\n\n- 按 `Enter` 前往配置 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 密钥\n- 或选择下方**「一键探测本地 Ollama」**免密钥接入本机离线大模型",
        "No cloud API key or local model server is configured yet.\n\n- Press `Enter` to configure keys for OpenAI, Claude, DeepSeek, Gemini, or Zhipu GLM\n- Or select **Detect Local Ollama** below for offline zero-key local models");
    public static string LauncherDetectOllamaName => AppLocalization.T("一键探测并接入本地 Ollama", "Detect & Connect Local Ollama");
    public static string LauncherDetectOllamaTitle => AppLocalization.T("一键探测并接入本地 Ollama（免 API Key）", "Detect & Connect Local Ollama (No API Key)");
    public static string LauncherDetectOllamaSub => AppLocalization.T(
        "自动检测 http://localhost:11434/v1 并导入本机已拉取的模型",
        "Auto-detect http://localhost:11434/v1 and import installed local models");
    public static string LauncherOllamaDetailsTitle => AppLocalization.T("本地私有化模型接入", "Local Private Models");
    public static string LauncherOllamaDetailsBody => AppLocalization.T(
        "如果您在本机安装了 [Ollama](https://ollama.com)，按 `Enter` 即可 1.5 秒自动探测并导入所有本地模型，无需 API Key，数据 100% 留在本地。",
        "If you have [Ollama](https://ollama.com) installed locally, press `Enter` to auto-detect and import all local models in ~1.5s — no API key, 100% private.");
    public static string LauncherStreamingSub(int chars, string elapsed) => AppLocalization.IsZh
        ? $"生成中 · 已输出 {chars} 字 · {elapsed}"
        : $"Streaming · {chars} chars · {elapsed}";
    public static string LauncherRecentSub(int turns, string relTime) => $"{FormatTurnsCount(turns)} · {relTime}";
    public static string LauncherSectionContinue => AppLocalization.T("继续对话", "Continue Conversation");
    public static string LauncherSwitchDefaultModel => AppLocalization.T("切换默认模型", "Switch Default Model");
    public static string LauncherSectionClipWeb => AppLocalization.T("剪贴板网页", "Clipboard Webpage");
    public static string LauncherFetchClipWebTitle(string shortUrl) => AppLocalization.IsZh
        ? $"抓取网页并总结：{shortUrl}"
        : $"Fetch & Summarize Webpage: {shortUrl}";
    public static string LauncherFetchClipWebSub(string providerShort, string model) => AppLocalization.IsZh
        ? $"使用 {providerShort} · {model} 抓取正文并提炼要点"
        : $"Fetch readable text & summarize with {providerShort} · {model}";
    public static string LauncherWebFetchTag => AppLocalization.T("网页抓取", "Web Fetch");
    public static string LauncherClipUrlDetailsTitle => AppLocalization.T("剪贴板链接已识别", "Clipboard URL Detected");
    public static string LauncherClipUrlDetailsBody(string url) => AppLocalization.IsZh
        ? $"检测到剪贴板包含网页链接：\n\n`{url}`\n\n按 `Enter` 自动抓取正文并总结；也可直接在上方输入具体问题（如“提炼 API 变更点”）。"
        : $"Detected a webpage URL in your clipboard:\n\n`{url}`\n\nPress `Enter` to fetch and summarize, or type a specific question above (e.g. \"extract API changes\").";
    public static string LauncherAnalyzeClipTitle(string summary) => AppLocalization.IsZh
        ? $"一键分析当前剪贴板（{summary}）"
        : $"Analyze Clipboard ({summary})";
    public static string LauncherUsingModelSub(string providerShort, string model) => AppLocalization.IsZh
        ? $"使用 {providerShort} · {model}"
        : $"Using {providerShort} · {model}";
    public static string LauncherClipPreviewTitle => AppLocalization.T("剪贴板预览", "Clipboard Preview");
    public static string LauncherTargetModelKey => AppLocalization.T("目标模型", "Target Model");
    public static string LauncherSectionTemplates => AppLocalization.T("快捷模板（按 Tab 补全）", "Quick Templates (Tab to Complete)");
    public static string LauncherFillCommand(string cmd) => AppLocalization.IsZh ? $"填入 {cmd}" : $"Insert {cmd}";
    public static string LauncherWebCmdTitle => AppLocalization.T("/web  联网搜索并回答", "/web  Web Search & Answer");
    public static string LauncherWebCmdSub(string engineShort) => AppLocalization.IsZh
        ? $"强制联网检索最新资料并附来源链接 · 当前引擎：{engineShort}"
        : $"Force live web search with citations · Engine: {engineShort}";
    public static string LauncherWebDetailsTitle => AppLocalization.T("/web · 实时联网搜索", "/web · Live Web Search");
    public static string LauncherWebDetailsBody(string engineDisplay) => AppLocalization.IsZh
        ? $"按 `Tab` 补全 `/web ` 后输入问题（支持组合如 `@ds /web .NET 10 新特性`），模型将优先调用 `web_search` 与 `fetch_webpage` 核实最新公开资料并附上引用链接。\n\n- **当前搜索引擎**：{engineDisplay}"
        : $"Press `Tab` to complete `/web ` and type your question (combinable, e.g. `@ds /web .NET 10 features`). The model will call `web_search` and `fetch_webpage` and cite sources.\n\n- **Current Search Engine**: {engineDisplay}";
    public static string LauncherConfigWebSearch => AppLocalization.T("配置联网搜索引擎与 API Key", "Configure Web Search Engines & API Keys");
    public static string LauncherManageAllTools => AppLocalization.T("管理全部 AI 工具（Tools）", "Manage All AI Tools");
    public static string LauncherTemplateClipBody(string prefix, string clipPreview) => AppLocalization.IsZh
        ? $"按 `Tab` 补全 `{prefix}` 后继续输入指令，提交时将自动附带当前剪贴板。\n\n{clipPreview}"
        : $"Press `Tab` to complete `{prefix}` and type instructions; clipboard is attached automatically.\n\n{clipPreview}";
    public static string LauncherTemplateRoleBody(string prefix, string sysPrompt) => AppLocalization.IsZh
        ? $"按 `Tab` 补全 `{prefix}` 后直接输入问题，回车即按该角色预设流式回答。\n\n> **角色预设**：{sysPrompt}"
        : $"Press `Tab` to complete `{prefix}` and enter your question to stream with this persona.\n\n> **System Prompt**: {sysPrompt}";
    public static string LauncherManageTemplates => AppLocalization.T("管理自定义快捷模板库", "Manage Custom Prompt Templates");
    public static string LauncherMultilineSub => AppLocalization.T(
        "粘贴多段代码、上传本地文档或添加多模态截图提问",
        "Paste multiline code, upload local files, or attach screenshots");
    public static string LauncherConfigProviders => AppLocalization.T("配置 AI 服务商与 API", "Configure AI Providers & API");
    public static string LauncherTemplatesEntryTitle => AppLocalization.T("管理快捷提示词模板库", "Manage Quick Prompt Templates");
    public static string LauncherTemplatesEntrySub => AppLocalization.T(
        "新增 /pr /sql /commit 等自定义斜杠指令与模型绑定",
        "Add custom slash commands like /pr, /sql, /commit with model bindings");
    public static string LauncherNewSessionSub => AppLocalization.T(
        "指定会话标题、System Prompt 角色与专属模型",
        "Choose a custom title, System Prompt role, and dedicated model");
    public static string LauncherSwitchDefaultModelTitle => AppLocalization.T("切换默认 AI 模型", "Switch Default AI Model");
    public static string LauncherCurrentDefaultSub(string providerName, string model) => AppLocalization.IsZh
        ? $"当前默认：{providerName} · {model}"
        : $"Current default: {providerName} · {model}";
    public static string LauncherSectionCompleteCmd => AppLocalization.T("指令补全（按 Tab 或 Enter）", "Autocomplete (Tab or Enter)");
    public static string LauncherMemCompleteTitle => AppLocalization.T("/mem  长期记忆库 / 快速记入记忆", "/mem  Long-Term Memory / Quick Remember");
    public static string LauncherMemCompleteSub => AppLocalization.T(
        "Enter 直达长期记忆库 · 按 Tab 补全 /mem 后输入正文零延迟入库",
        "Enter to open Memory · Tab to complete /mem and save locally at 0 tokens");
    public static string LauncherTodoCompleteTitle => AppLocalization.T("/todo  AI 待办清单 / 快速新建待办", "/todo  AI Todo List / Quick Add Todo");
    public static string LauncherTodoCompleteSub => AppLocalization.T(
        "Enter 直达待办清单 · 按 Tab 补全 /todo 后输入内容（支持 !高 #标签 @明天 14:00）",
        "Enter to open Todo List · Tab to complete /todo (supports !high #tag @tomorrow 14:00)");
    public static string LauncherUseWebCmd => AppLocalization.T("使用 /web 联网搜索", "Use /web Search");
    public static string LauncherWebCompleteSub(string engineShort) => AppLocalization.IsZh
        ? $"按 Tab 补全 /web 后输入问题 · 当前引擎：{engineShort}（支持与 @服务商 组合）"
        : $"Tab to complete /web then ask · Engine: {engineShort} (combinable with @provider)";
    public static string LauncherConfigWebSearchShort => AppLocalization.T("配置联网搜索引擎", "Configure Web Search Engines");
    public static string LauncherUseTemplate(string cmd) => AppLocalization.IsZh ? $"使用 {cmd}" : $"Use {cmd}";
    public static string LauncherRouteProviderName(string label) => AppLocalization.IsZh ? $"路由至 {label}" : $"Route to {label}";
    public static string LauncherSectionTempProvider => AppLocalization.T("临时指定服务商（按 Tab 或 Enter）", "Override Provider (Tab or Enter)");
    public static string LauncherUseProviderTitle(string token, string label) => AppLocalization.IsZh
        ? $"{token}  使用 {label}"
        : $"{token}  Use {label}";
    public static string LauncherDefaultModelSub(string model) => AppLocalization.IsZh ? $"默认模型：{model}" : $"Default model: {model}";
    public static string LauncherUseModelName(string displayName) => AppLocalization.IsZh ? $"使用模型 {displayName}" : $"Use model {displayName}";
    public static string LauncherSectionTempModel => AppLocalization.T("快捷指定已启用模型（按 Tab 或 Enter）", "Override Enabled Model (Tab or Enter)");
    public static string LauncherAttachClipPrefix => AppLocalization.T("[附剪贴板] ", "[+Clipboard] ");
    public static string LauncherFetchClipWebWithPrompt(string host) => AppLocalization.IsZh
        ? $"抓取剪贴板网页并结合提问（{host}）"
        : $"Fetch clipboard webpage & ask ({host})";
    public static string LauncherAskClipWithSummary(string summary) => AppLocalization.IsZh
        ? $"结合剪贴板提问（{summary}）"
        : $"Ask with clipboard ({summary})";
    public static string LauncherFetchClipWebWithPromptSub => AppLocalization.T(
        "自动抓取链接正文作为背景参考",
        "Fetch webpage content automatically as context");
    public static string LauncherWebAskTitle(string engineShort) => AppLocalization.IsZh
        ? $"联网搜索并提问（{engineShort}）"
        : $"Search Web & Ask ({engineShort})";
    public static string LauncherWebAskSub => AppLocalization.T(
        "显式要求 AI 先联网查证最新公开资料再作答",
        "Explicitly instruct AI to verify latest public info online first");
    public static string LauncherToMultilineEditTitle => AppLocalization.T("转入多行 / 附件表单继续编辑", "Continue in Multiline / Attachment Form");
    public static string LauncherToMultilineEditSub => AppLocalization.T(
        "携带当前问题并支持换行、上传文件或图片",
        "Carry over your prompt to add line breaks, files, or images");
    public static string LauncherWebEngineSuffix(string engineShort) => AppLocalization.IsZh
        ? $" · 联网引擎：{engineShort}"
        : $" · Web: {engineShort}";
    public static string LauncherAttachedSummarySuffix(string summary) => AppLocalization.IsZh
        ? $" · 附带 {summary}"
        : $" · +{summary}";
    public static string LauncherAskClipWebRowTitle(string shortPrompt) => AppLocalization.IsZh
        ? $"结合剪贴板网页提问：{shortPrompt}"
        : $"Ask with clipboard webpage: {shortPrompt}";
    public static string LauncherAskClipWebRowSub(string host, string providerShort, string model) => AppLocalization.IsZh
        ? $"抓取 {host} 正文 · {providerShort} · {model}"
        : $"Fetch {host} · {providerShort} · {model}";
    public static string LauncherTargetUrlMd(string promptText, string url) => AppLocalization.IsZh
        ? $"{promptText}\n\n**目标链接**：`{url}`"
        : $"{promptText}\n\n**Target URL**: `{url}`";
    public static string LauncherAskClipRowTitle(string shortPrompt) => AppLocalization.IsZh
        ? $"结合剪贴板提问：{shortPrompt}"
        : $"Ask with clipboard: {shortPrompt}";
    public static string LauncherAskClipRowSub(string summary, string providerShort, string model) => AppLocalization.IsZh
        ? $"附带 {summary} · {providerShort} · {model}"
        : $"+{summary} · {providerShort} · {model}";
    public static string LauncherEditDraftSub => AppLocalization.T(
        "带入当前草稿，添加多行代码、文件或图片附件",
        "Carry over draft to add multiline code, files, or images");
    public static string LauncherSectionMemory => AppLocalization.T("长期记忆库", "Long-Term Memory");
    public static string LauncherMemSubWithTab(int total, int enabled, int pinned) => AppLocalization.IsZh
        ? $"共 {total} 条记忆 · {enabled} 条已启用 · {pinned} 条常驻 · 按 Tab 补全 /mem 速记"
        : $"{TopMemoriesCounts(total, enabled, pinned)} · Tab to complete /mem";
    public static string LauncherMemEnabledTag(int enabled) => AppLocalization.IsZh ? $"{enabled} 条启用" : $"{enabled} active";
    public static string LauncherMemDetailsTitle => AppLocalization.T("AI 长期记忆库", "AI Long-Term Memory");
    public static string LauncherMemDetailsBody => AppLocalization.T(
        "按 `Enter` 直接进入记忆库管理；或按 `Tab` 补全 `/mem ` 后输入内容回车零延迟入库（不消耗 LLM Token）。",
        "Press `Enter` to manage memories, or `Tab` to complete `/mem ` and save locally at zero token cost.");
    public static string LauncherMemSavedZeroToken(string shortTitle) => AppLocalization.IsZh
        ? $"已记入长期记忆「{shortTitle}」（零 Token 消耗）"
        : $"Saved memory \"{shortTitle}\" (0 tokens)";
    public static string LauncherSectionQuickMem => AppLocalization.T("零延迟记入长期记忆", "Quick Save to Memory");
    public static string LauncherRememberTitle(string shortContent) => AppLocalization.IsZh
        ? $"记住：{shortContent}"
        : $"Remember: {shortContent}";
    public static string LauncherRememberSub => AppLocalization.T(
        "Enter 零 Token 本地落库 · Ctrl+L 打开表单配置分类、关键词与常驻置顶",
        "Enter to save locally (0 tokens) · Ctrl+L to edit category, keywords & pin");
    public static string LauncherLocalQuickNoteTag => AppLocalization.T("本地速记", "Local Save");
    public static string LauncherMemContentDetailsBody(string content) => AppLocalization.IsZh
        ? $"**记忆正文**\n\n{content}\n\n按 `Enter` 立即本地入库；按 `Ctrl+L` 进入表单设置分类或常驻置顶。"
        : $"**Memory Content**\n\n{content}\n\nPress `Enter` to save immediately, or `Ctrl+L` to set category or pin.";
    public static string LauncherEditMemFormAction => AppLocalization.T("转入表单编辑分类与常驻置顶", "Edit Category & Pin in Form");
    public static string LauncherOpenMemManageTitle => AppLocalization.T("打开 AI 长期记忆库管理", "Manage AI Long-Term Memory");
    public static string LauncherOpenMemManageSub => AppLocalization.T(
        "浏览、筛选、置顶或备份全部本地长期记忆",
        "Browse, filter, pin, or back up all local long-term memories");
    public static string LauncherSectionTodo => AppLocalization.T("AI 待办清单", "AI Todo List");
    public static string LauncherTodoSubWithTab(int open, int dueToday, int overdue) => AppLocalization.IsZh
        ? $"待完成 {open} · 今日到期 {dueToday} · 逾期 {overdue} · 按 Tab 补全 /todo 速记"
        : $"{TopTodosCounts(open, dueToday, overdue)} · Tab to complete /todo";
    public static string LauncherTodoOpenTag(int open) => AppLocalization.IsZh ? $"{open} 项待办" : $"{open} open";
    public static string LauncherTodoDetailsBody => AppLocalization.T(
        "按 `Enter` 打开待办清单；或按 `Tab` 补全 `/todo ` 后输入内容（支持 `!高` `!紧急` `#工作` `@明天 14:00`）零延迟速记。",
        "Press `Enter` to open Todo List, or `Tab` to complete `/todo ` (supports `!high`, `!urgent`, `#work`, `@tomorrow 14:00`).");
    public static string LauncherQuickAddTodoName => AppLocalization.T("快速新建待办", "Quick Add Todo");
    public static string LauncherTodoPriorityPreview(string label) => AppLocalization.IsZh ? $"优先级：{label}" : $"Priority: {label}";
    public static string LauncherTodoCategoryPreview(string cat) => AppLocalization.IsZh ? $"分类：#{cat}" : $"Tag: #{cat}";
    public static string LauncherTodoDueRemindPreview(string due) => AppLocalization.IsZh ? $"截止并提醒：{due}" : $"Due & remind: {due}";
    public static string LauncherTodoDuePreview(string due) => AppLocalization.IsZh ? $"截止：{due}" : $"Due: {due}";
    public static string LauncherSectionQuickTodo => AppLocalization.T("零延迟新建待办", "Quick Add Todo");
    public static string LauncherQuickTodoSub(string preview) => AppLocalization.IsZh
        ? $"{preview} · Enter 立即创建 · Ctrl+L 完整表单"
        : $"{preview} · Enter to create · Ctrl+L for full form";
    public static string LauncherTodoParsedDetailsBody(string preview) => AppLocalization.IsZh
        ? $"**解析结果**：{preview}\n\n按 `Enter` 立即本地入库（零 Token）；按 `Ctrl+L` 转入完整表单补充备注与提醒时间。"
        : $"**Parsed**: {preview}\n\nPress `Enter` to save locally (0 tokens), or `Ctrl+L` for notes & reminders.";
    public static string LauncherEditTodoFormAction => AppLocalization.T("转入完整表单补充备注与提醒", "Edit Notes & Reminder in Full Form");
    public static string LauncherOpenTodoManageTitle => AppLocalization.T("打开 AI 待办清单管理", "Manage AI Todo List");
    public static string LauncherOpenTodoManageSub => AppLocalization.T(
        "按逾期 / 今日 / 进行中分组查看并让 AI 拆解待办",
        "View overdue / today / open groups and break down tasks with AI");
    public static string LauncherDetectingOllamaStatus => AppLocalization.T(
        "正在探测本机 Ollama 服务（http://localhost:11434/v1）…",
        "Detecting local Ollama service (http://localhost:11434/v1)…");
    public static string LauncherOllamaConnectedToast(int count, string defaultModel) => AppLocalization.IsZh
        ? $"已接入本地 Ollama（共 {count} 个模型，默认：{defaultModel}）"
        : $"Connected local Ollama ({count} {(count == 1 ? "model" : "models")}, default: {defaultModel})";
    public static string LauncherOllamaNotRunningToast => AppLocalization.T(
        "未检测到运行中的本地 Ollama（请先启动 Ollama 并拉取至少一个模型）",
        "No running local Ollama found (start Ollama and pull at least one model)");
    public static string LauncherOllamaUnreachableToast => AppLocalization.T(
        "未检测到本地 Ollama（http://localhost:11434 未响应）",
        "Local Ollama not detected (http://localhost:11434 did not respond)");
    public static string LauncherPreviewPromptHeading => AppLocalization.T("**提问内容**\n\n", "**Prompt**\n\n");
    public static string LauncherPreviewPresetHeading => AppLocalization.T("\n\n> **角色预设**：", "\n\n> **Preset**: ");
    public static string LauncherRequestConfigKey => AppLocalization.T("请求配置", "Request Config");
    public static string LauncherFilterDefault(string shortTag) => AppLocalization.IsZh ? $"默认 · {shortTag}" : $"Default · {shortTag}";
    public static string LauncherFilterTempSwitch => AppLocalization.T("临时切换服务商", "Override Provider");

    // QuickAskPage
    public static string QuickAskFormName => AppLocalization.T("多行 / 附件提问", "Multiline / Attachment Ask");
    public static string QuickAskSingleModeTag => AppLocalization.T("单行模式", "Single-Line");
    public static string QuickAskMultiModeTag => AppLocalization.T("多行模式", "Multiline");
    public static string QuickAskDefaultBody => AppLocalization.T(
        "适合粘贴多行代码、日志或附加本地文档与图片进行提问。",
        "Ideal for pasting multiline code, logs, or attaching local files and images.");
    public static string QuickAskCurrentModeKey => AppLocalization.T("当前模式", "Mode");
    public static string QuickAskSelectedAttachmentsKey => AppLocalization.T("已选附件", "Attachments");
    public static string QuickAskEmptyToast => AppLocalization.T(
        "请输入问题内容、添加文件/图片或勾选剪贴板后再提问",
        "Enter a question, attach a file/image, or toggle clipboard before sending");
    public static string QuickAskClearedToast => AppLocalization.T(
        "已清空已选附件（提问草稿已保留）",
        "Cleared attachments (draft preserved)");
    public static string QuickAskContextCarryMd(int active, int max, int estTokens) => AppLocalization.IsZh
        ? $"上下文携带 **{active}/{max} 轮**（约 ~{estTokens} tokens）。"
        : $"Context carries **{active}/{max} turns** (~{estTokens} tokens).";
    public static string QuickAskNewFormCmd => AppLocalization.T("发起新的多行/附件提问", "New Multiline / Attachment Ask");
    public static string QuickAskCardPlaceholderSingle => AppLocalization.T("输入问题…", "Enter your question…");
    public static string QuickAskCardPlaceholderMulti => AppLocalization.T("输入多行问题或粘贴代码片段…", "Enter multiline question or paste code…");
    public static string QuickAskCardPromptLabel(string modelCaption) => AppLocalization.IsZh
        ? $"提问内容（{modelCaption}）"
        : $"Prompt ({modelCaption})";

    // SessionHistoryPage
    public static string HistoryPageName => AppLocalization.T("浏览全部历史消息", "Browse All History");
    public static string HistoryPageTitle(string shortTitle) => AppLocalization.IsZh ? $"历史记录 · {shortTitle}" : $"History · {shortTitle}";
    public static string HistoryPlaceholder => AppLocalization.T("在当前会话内按关键词检索历史问答…", "Search turns in this session by keyword…");
    public static string HistoryEmptyTitle => AppLocalization.T("未找到匹配的历史问答轮次", "No matching turns found");
    public static string HistoryEmptySub => AppLocalization.T("尝试更换关键词或清空搜索框查看全部历史", "Try another keyword or clear the search box");
    public static string HistoryTitleLoaded(string baseName, int loaded, int total) => AppLocalization.IsZh
        ? $"历史记录 · {baseName}（已加载 {loaded}/{total} 轮）"
        : $"History · {baseName} ({loaded}/{total} turns)";
    public static string HistoryTitleSearch(string baseName, int loaded, bool more) => AppLocalization.IsZh
        ? $"检索 · {baseName}（命中 {loaded} 轮{(more ? "+" : string.Empty)}）"
        : $"Search · {baseName} ({loaded}{(more ? "+" : string.Empty)} matches)";
    public static string HistoryNoPrompt => AppLocalization.T("（无提问内容）", "(No prompt)");
    public static string HistoryReplyFailed => AppLocalization.T("[回复失败]", "[Reply Failed]");
    public static string HistoryNoReply => AppLocalization.T("（无回复内容）", "(No reply)");
    public static string HistoryPromptHeading => AppLocalization.T("**提问**\n\n", "**Prompt**\n\n");
    public static string HistoryReplySummaryHeading => AppLocalization.T("\n\n---\n\n**回复摘要**\n\n", "\n\n---\n\n**Reply Preview**\n\n");
    public static string HistoryViewFullMd => AppLocalization.T("查看本轮完整 Markdown", "View Full Turn Markdown");
    public static string HistoryCopyTurnReply => AppLocalization.T("复制本轮回复", "Copy Turn Reply");
    public static string HistoryCopyTurnReplyToast(int turnIndex) => AppLocalization.IsZh
        ? $"已复制第 {turnIndex} 轮完整回复"
        : $"Copied full reply from turn {turnIndex}";
    public static string HistoryCopyTurnCode => AppLocalization.T("复制本轮代码块", "Copy Turn Code Block");
    public static string HistoryCopyTurnCodeToast(int turnIndex) => AppLocalization.IsZh
        ? $"已复制第 {turnIndex} 轮代码块"
        : $"Copied code block from turn {turnIndex}";
    public static string HistoryTurnDetailsTitle(int turnIndex) => AppLocalization.IsZh ? $"第 {turnIndex} 轮问答" : $"Turn {turnIndex}";
    public static string HistoryTurnInfoKey => AppLocalization.T("轮次信息", "Turn Info");

    // TurnDetailPage
    public static string TurnDetailName(int turnIndex) => AppLocalization.IsZh ? $"查看第 {turnIndex} 轮完整回答" : $"View Full Turn {turnIndex}";
    public static string TurnDetailTitle(int turnIndex) => AppLocalization.IsZh ? $"第 {turnIndex} 轮完整对话" : $"Turn {turnIndex} Full Conversation";
    public static string TurnDetailMissingMd => AppLocalization.T("该历史轮次已不存在。", "This turn no longer exists.");
    public static string TurnDetailCopyFullReply => AppLocalization.T("复制本轮完整回复", "Copy Full Turn Reply");
    public static string TurnDetailCopyLastCode => AppLocalization.T("复制本轮最后一个代码块", "Copy Last Code Block");
    public static string TurnDetailPickCode(int count) => AppLocalization.IsZh
        ? $"选择本轮代码块复制（共 {count} 段）"
        : $"Pick Code Block ({count})";
    public static string TurnDetailPickImages(int count) => AppLocalization.IsZh
        ? $"查看与操作本轮图片（共 {count} 张）"
        : $"View & Manage Turn Images ({count})";
    public static string TurnDetailExpandReasoning => AppLocalization.T("展开本轮思考过程", "Expand Turn Reasoning");
    public static string TurnDetailCollapseReasoning => AppLocalization.T("收起本轮思考过程", "Collapse Turn Reasoning");
    public static string TurnDetailCopyPrompt => AppLocalization.T("复制本轮提问", "Copy Turn Prompt");
    public static string TurnDetailCopiedPromptToast(int turnIndex) => AppLocalization.IsZh
        ? $"已复制第 {turnIndex} 轮提问内容"
        : $"Copied prompt from turn {turnIndex}";
    public static string TurnDetailBackToLatest => AppLocalization.T("回到该会话最新对话", "Back to Latest Conversation");
    public static string TurnDetailBodyHint(int turnIndex) => AppLocalization.IsZh
        ? $"第 **{turnIndex}** 轮历史问答精读。按 `Ctrl+Shift+C` 复制回复，`Ctrl+Shift+K` 复制代码块。"
        : $"Detailed view of turn **{turnIndex}**. Press `Ctrl+Shift+C` to copy reply or `Ctrl+Shift+K` for code.";
    public static string TurnDetailTurnModelKey => AppLocalization.T("轮次与模型", "Turn & Model");

    // RenameSessionPage
    public static string RenameArchiveName => AppLocalization.T("保存并重命名会话", "Save & Rename Session");
    public static string RenameArchiveTitle => AppLocalization.T("保存/归档临时会话", "Save / Archive Temporary Session");
    public static string RenameDefaultTitle => AppLocalization.T("新对话", "New Chat");
    public static string RenameFieldLabel => AppLocalization.T("会话名称", "Session Title");
    public static string RenameFieldPlaceholder => AppLocalization.T("输入便于检索的简短标题（建议 ≤ 20 字）", "Enter a concise, searchable title");
    public static string RenameEmptyError => AppLocalization.T("会话名称不能为空", "Session title cannot be empty");
    public static string RenameSubmitTitle => AppLocalization.T("保存名称", "Save Title");
    public static string RenameSavedToast(string title) => AppLocalization.IsZh
        ? $"会话已保存为「{title}」"
        : $"Session saved as \"{title}\"";

    // CodeBlockFormContent & CodeBlockPickerPage
    public static string CodeBlockCopiedToast(string langLabel, int lineCount) => AppLocalization.IsZh
        ? $"已复制 {langLabel} 代码块（{lineCount} 行）"
        : $"Copied {langLabel} code block ({CommonLineCount(lineCount)})";
    public static string CodePickerName => AppLocalization.T("选择代码块复制", "Pick Code Block");
    public static string CodePickerTitle(string shortContext, int count) => AppLocalization.IsZh
        ? $"代码块列表 · {shortContext}（共 {count} 段）"
        : $"Code Blocks · {shortContext} ({count})";
    public static string CodePickerPlaceholder => AppLocalization.T(
        "按语言或代码关键词筛选，回车复制并回到原窗口…",
        "Filter by language or code keyword; press Enter to copy…");
    public static string CodePickerEmptyTitle => AppLocalization.T("未找到匹配的代码块", "No matching code blocks");
    public static string CodePickerEmptySub => AppLocalization.T("清空筛选条件或按 Esc 返回对话", "Clear filter or press Esc to return");
    public static string CodePickerSection(int count) => AppLocalization.IsZh
        ? $"共 {count} 段代码（按 Enter 立即复制）"
        : $"{count} code {(count == 1 ? "block" : "blocks")} (Enter to copy)";
    public static string CodePickerDetailsTitle(int index, string lang) => AppLocalization.IsZh
        ? $"代码块 #{index} · {lang}"
        : $"Code Block #{index} · {lang}";
    public static string CodePickerInfoKey => AppLocalization.T("代码信息", "Code Info");
    public static string CodePickerCmdName(int index) => AppLocalization.IsZh ? $"复制代码块 #{index}" : $"Copy Code Block #{index}";
    public static string CodePickerCopiedToast(int index, string lang, int lines) => AppLocalization.IsZh
        ? $"已复制代码块 #{index}（{lang} · {lines} 行）"
        : $"Copied code block #{index} ({lang} · {CommonLineCount(lines)})";

    // ImageGalleryPickerPage
    public static string ImagePickerName => AppLocalization.T("查看与操作图片", "View & Manage Images");
    public static string ImagePickerTitle(string shortContext, int count) => AppLocalization.IsZh
        ? $"图片列表 · {shortContext}（共 {count} 张）"
        : $"Images · {shortContext} ({count})";
    public static string ImagePickerPlaceholder => AppLocalization.T(
        "按标题、文件名、域名或来源筛选；回车打开原图，Ctrl+Enter 复制…",
        "Filter by title, filename, domain, or source; Enter to open, Ctrl+Enter to copy…");
    public static string ImagePickerEmptyTitle => AppLocalization.T("未找到匹配的图片", "No matching images");
    public static string ImagePickerLoadingTag => AppLocalization.T("加载中", "Loading");
    public static string ImagePickerFailedTag => AppLocalization.T("加载失败", "Failed");
    public static string ImagePickerSection(int count) => AppLocalization.IsZh
        ? $"共 {count} 张图片（按 Enter 打开原图）"
        : $"{count} {(count == 1 ? "image" : "images")} (Enter to open)";
    public static string ImagePickerCopyToClipboard => AppLocalization.T("复制图片到剪贴板", "Copy Image to Clipboard");
    public static string ImagePickerCopyToClipboardSub => AppLocalization.T(
        "写入位图与文件格式，可直接 Ctrl+V 粘贴到聊天或文档",
        "Copies bitmap & file data so you can Ctrl+V directly into apps");
    public static string ImagePickerCopyRemoteUrl => AppLocalization.T("复制图片原始链接", "Copy Original Image URL");
    public static string ImagePickerCopyLocalPath => AppLocalization.T("复制本地文件路径", "Copy Local File Path");
    public static string ImagePickerOpenInBrowserShort => AppLocalization.T("浏览器打开原图", "Open in Browser");
    public static string ImagePickerOpenInBrowser => AppLocalization.T("在浏览器中打开原图", "Open Original in Browser");
    public static string ImagePickerRevealInExplorer => AppLocalization.T("在资源管理器中定位文件", "Reveal in File Explorer");
    public static string ImagePickerOpenMermaidCache => AppLocalization.T("打开 Mermaid 缓存目录", "Open Mermaid Cache Folder");
    public static string ImagePickerOpenImageCache => AppLocalization.T("打开图片缓存目录", "Open Image Cache Folder");
    public static string ImagePickerOpenRemoteCache => AppLocalization.T("打开网络图片缓存目录", "Open Remote Image Cache Folder");
    public static string ImagePickerOpenContainingDir => AppLocalization.T("打开图片所在目录", "Open Containing Folder");
    public static string ImagePickerRetryImage => AppLocalization.T("重新加载图片", "Reload Image");
    public static string ImagePickerRetrySub => AppLocalization.T("重新下载远程图片并缓存到本地", "Re-download remote image and cache locally");
    public static string ImagePickerOpenLinkedPageShort => AppLocalization.T("打开关联网页", "Open Linked Page");
    public static string ImagePickerOpenLinkedUrl => AppLocalization.T("在浏览器中打开关联链接", "Open Linked URL in Browser");
    public static string ImagePickerOpenLocalCacheDir => AppLocalization.T("打开本地图片缓存目录", "Open Local Image Cache Folder");
    public static string ImagePickerMissingLocalMd(string path) => AppLocalization.IsZh
        ? $"> *本地图片文件已不存在：`{path}`*"
        : $"> *Local image file no longer exists: `{path}`*";
    public static string ImagePickerInfoKey => AppLocalization.T("图片信息", "Image Info");
    public static string ImagePickerLocalPathKey => AppLocalization.T("本地路径", "Local Path");
    public static string ImagePickerUrlKey => AppLocalization.T("图片链接", "Image URL");
    public static string ImagePickerOriginUrlKey => AppLocalization.T("原始链接", "Source URL");
    public static string ImagePickerFileSizeKey => AppLocalization.T("文件大小", "File Size");
    public static string ImagePickerLinkHrefKey => AppLocalization.T("关联链接", "Linked URL");
    public static string ImagePickerDetailsTitle(int index, string title) => AppLocalization.IsZh
        ? $"图片 #{index} · {title}"
        : $"Image #{index} · {title}";
    public static string ImagePickerLocalAvailable => AppLocalization.T("本地可用", "Cached locally");
    public static string ImagePickerFileMissing => AppLocalization.T("文件已缺失", "File missing");
    public static string ImagePickerLoadingPrefix => AppLocalization.T("加载中 · ", "Loading · ");
    public static string ImagePickerFailedPrefix => AppLocalization.T("加载失败 · ", "Failed · ");
    public static string ImagePickerOpenViewerCmd(string title) => AppLocalization.IsZh ? $"用系统看图器打开：{title}" : $"Open in Image Viewer: {title}";
    public static string ImagePickerOpenBrowserCmd(string title) => AppLocalization.IsZh ? $"在浏览器中打开：{title}" : $"Open in Browser: {title}";
    public static string ImagePickerCopyLocalCmd => AppLocalization.T("复制本地路径", "Copy Local Path");
    public static string ImagePickerCopyUrlCmd => AppLocalization.T("复制图片链接", "Copy Image URL");
}
