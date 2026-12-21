using System.Collections.Generic;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // NewSessionPage
    public static string NewSessionName => AppLocalization.T("新建会话", "New Session");
    public static string NewSessionCreateAnotherCmd => AppLocalization.T("再新建一个会话", "Create Another Session");
    public static string NewSessionFirstPromptLabel => AppLocalization.T(
        "首轮问题（可选，填写后创建并立即流式回答）",
        "First Prompt (optional — creates session and streams immediately)");
    public static string NewSessionFirstPromptPlaceholder => AppLocalization.T(
        "可直接输入第一个问题，或留空先进入空会话…",
        "Enter your first question, or leave blank to open an empty session…");
    public static string NewSessionProviderModelLabel => AppLocalization.T("AI 服务商与模型", "AI Provider & Model");
    public static string NewSessionRolePresetLabel => AppLocalization.T("角色预设", "Role Preset");
    public static string NewSessionCustomTitleLabel => AppLocalization.T("自定义会话标题（可选）", "Custom Session Title (optional)");
    public static string NewSessionCustomTitlePlaceholder => AppLocalization.T("留空将在首轮提问后自动生成", "Auto-generated from first prompt if left blank");
    public static string NewSessionCustomPromptLabel => AppLocalization.T("自定义 System Prompt（填写后覆盖上方预设）", "Custom System Prompt (overrides preset above)");
    public static string NewSessionCustomPromptPlaceholder => AppLocalization.T(
        "例如：请始终用中文简明回答，代码使用 C# 13…",
        "e.g. Always answer concisely in English using C# 13…");
    public static string NewSessionSubmitTitle => AppLocalization.T("创建并进入会话", "Create & Open Session");
    public static string NewSessionAdvancedToggle => AppLocalization.T("高级选项（标题 / System Prompt）", "Advanced Options (Title / System Prompt)");

    public static IReadOnlyList<(string Key, string Title, string Prompt)> GetNewSessionPromptPresets() =>
        AppLocalization.IsZh
            ?
            [
                ("default", "使用全局默认 System Prompt", string.Empty),
                ("coder", "资深软件工程师", "你是一名资深全栈与系统架构工程师。请提供准确、可直接运行的代码示例、清晰的边界条件说明与最佳实践，避免冗余废话。"),
                ("translator", "专业中英互译与润色", "你是一名专业技术与商务翻译专家。自动识别输入语言进行自然地道的中英互译，保留专业术语与原有 Markdown 结构。"),
                ("summarizer", "结构化总结与要点提炼", "请用清晰的分层要点、结论先行的方式总结用户输入的内容，必要时给出对比表格与行动建议。"),
                ("analyst", "严谨分析与方案评审", "请以批判性思维拆解问题，从架构、性能、安全、边界条件与可维护性多个维度给出具体可落地的评估。"),
            ]
            :
            [
                ("default", "Use Global Default System Prompt", string.Empty),
                ("coder", "Senior Software Engineer", "You are a senior full-stack and systems engineer. Provide accurate, directly runnable code examples, edge-case notes, and best practices without fluff."),
                ("translator", "Professional Translator & Editor", "You are a professional technical and business translator. Auto-detect input language and translate naturally between Chinese and English while preserving technical terms and Markdown structure."),
                ("summarizer", "Structured Summarizer", "Summarize user input with clear hierarchical bullet points, leading with conclusions, and add comparison tables or action items where helpful."),
                ("analyst", "Critical Technical Reviewer", "Analyze problems critically across architecture, performance, security, edge cases, and maintainability, giving concrete actionable recommendations."),
            ];

    // SessionsListPage
    public static string SessionsPageName => AppLocalization.T("会话列表与历史", "Sessions & History");
    public static string SessionsPageTitle => AppLocalization.T("AI 会话列表", "AI Chat Sessions");
    public static string SessionsPlaceholder => AppLocalization.T(
        "搜索会话标题、模型或历史消息…（↑/↓ 预览末轮问答 · Ctrl+Shift+C 直接复制）",
        "Search titles, models, or messages… (↑/↓ preview · Ctrl+Shift+C copy reply)");
    public static string SessionsEmptyTitle => AppLocalization.T("暂无匹配的 AI 会话", "No matching AI sessions");
    public static string SessionsEmptySub => AppLocalization.T("按 Enter 发起「快速提问」或清空搜索条件", "Press Enter to start a Quick Ask or clear search");
    public static string SessionsDirectFollowUpSub => AppLocalization.T("打开极速追问台并自动对照本会话上轮回复", "Open Quick Follow-Up with latest reply preview");
    public static string SessionsCopyReplySub => AppLocalization.T("无需进入页面即可拷贝最新一条 AI 回答", "Copy latest AI reply without opening the session");
    public static string SessionsStopBgTitle => AppLocalization.T("停止后台生成", "Stop Background Generation");
    public static string SessionsStopBgSub => AppLocalization.T("保留已生成片段并标记为已暂停", "Keep partial output and mark as paused");
    public static string SessionsStoppedBgToast(string title) => AppLocalization.IsZh
        ? $"已停止「{title}」的后台生成"
        : $"Stopped background generation for \"{title}\"";
    public static string SessionsContinueBgTitle => AppLocalization.T("继续生成（后台）", "Continue Generation (Background)");
    public static string SessionsRetryName => AppLocalization.T("重试", "Retry");
    public static string SessionsRegenLastTurn => AppLocalization.T("重新生成上一轮", "Regenerate Last Turn");
    public static string SessionsBrowseHistoryShort(int turns) => AppLocalization.IsZh
        ? $"分页浏览历史消息（{turns} 轮）"
        : $"Browse History ({FormatTurnsCount(turns)})";
    public static string SessionsRenameArchive => AppLocalization.T("重命名并归档", "Rename & Archive");
    public static string SessionsExportMdName => AppLocalization.T("导出 Markdown", "Export Markdown");
    public static string SessionsExportMdTitle => AppLocalization.T("导出为 Markdown 文件", "Export to Markdown File");
    public static string SessionsExportedToast(string title) => AppLocalization.IsZh
        ? $"已导出「{title}」为 .md 文件（路径已复制）"
        : $"Exported \"{title}\" to .md file (path copied)";
    public static string SessionsOpenFullPage => AppLocalization.T("打开完整会话页", "Open Full Session Page");
    public static string SessionsSectionActive => AppLocalization.T("进行中与待查看", "Active & Unread");
    public static string SessionsSectionPinned => AppLocalization.T("已置顶", "Pinned");
    public static string SessionsSectionToday => AppLocalization.T("今天", "Today");
    public static string SessionsSectionLast7Days => AppLocalization.T("近 7 天", "Last 7 Days");
    public static string SessionsSectionOlder => AppLocalization.T("更早", "Earlier");
    public static string SessionsNoMessagesYet => AppLocalization.T("尚无消息记录", "No messages yet");
    public static string SessionsStatsKey => AppLocalization.T("对话统计", "Stats");
    public static string SessionsTypeKey => AppLocalization.T("会话类型", "Session Type");
    public static string SessionsTempHint => AppLocalization.T("临时快速提问（按 F2 重命名归档）", "Temporary Quick Ask (press F2 to rename & archive)");
    public static string SessionsFilterAll => AppLocalization.T("全部会话", "All Sessions");
    public static string SessionsFilterActive => AppLocalization.T("后台进行中 / 暂停", "Running / Paused");
    public static string SessionsFilterUnread => AppLocalization.T("未读新回复", "Unread Replies");
    public static string SessionsFilterError => AppLocalization.T("请求异常", "Errors");
    public static string SessionsFilterByProvider => AppLocalization.T("按 AI 平台筛选", "Filter by AI Provider");

    // ActiveTasksPage
    public static string ActiveTasksName => AppLocalization.T("后台活动会话", "Active Background Tasks");
    public static string ActiveTasksTitle => AppLocalization.T("后台与活动会话", "Active & Background Tasks");
    public static string ActiveTasksPlaceholder => AppLocalization.T(
        "定位正在生成、未读新回复、已暂停或异常的会话…",
        "Locate streaming, unread, paused, or failed sessions…");
    public static string ActiveTasksEmptyTitle => AppLocalization.T("当前没有后台或待处理会话", "No active or pending tasks");
    public static string ActiveTasksEmptySub => AppLocalization.T(
        "所有 AI 任务均已空闲，按 Enter 发起新的快速提问",
        "All AI tasks are idle — press Enter to start a new Quick Ask");
    public static string ActiveTasksStopAllName => AppLocalization.T("停止全部后台任务", "Stop All Background Tasks");
    public static string ActiveTasksStopAllToast(int count) => AppLocalization.IsZh
        ? $"已向全部 {count} 个后台任务发送停止信号并保留已输出内容"
        : $"Sent stop signal to all {count} background tasks and preserved partial replies";
    public static string ActiveTasksGlobalControl => AppLocalization.T("全局控制", "Global Control");
    public static string ActiveTasksStopAllTitle(int count) => AppLocalization.IsZh
        ? $"停止全部后台任务（{count} 个正在生成）"
        : $"Stop All Background Tasks ({count} running)";
    public static string ActiveTasksStopAllSub => AppLocalization.T(
        "安全中止全部并发流式生成并完整保留已输出片段",
        "Safely abort all concurrent streams and preserve generated output");
    public static string ActiveTasksConcurrentTitle => AppLocalization.T("并发任务控制", "Concurrent Task Control");
    public static string ActiveTasksConcurrentBody(int count) => AppLocalization.IsZh
        ? $"当前共有 **{count}** 个 AI 生成任务正在后台运行。停止后所有已生成片段均会安全持久化，随时可继续生成。"
        : $"**{count}** AI generation {(count == 1 ? "task is" : "tasks are")} running in the background. Stopping preserves all generated output so you can resume anytime.";
    public static string ActiveTasksStopThisName => AppLocalization.T("停止此任务", "Stop This Task");
    public static string ActiveTasksRetryNow => AppLocalization.T("立即重试", "Retry Now");
    public static string ActiveTasksDismissName => AppLocalization.T("忽略提醒", "Dismiss Alert");
    public static string ActiveTasksDismissTitle => AppLocalization.T("关闭此任务提醒（标为空闲）", "Dismiss Attention (Mark Idle)");
    public static string ActiveTasksPendingSub => AppLocalization.T("排队等待首字返回…", "Queued, waiting for first token…");
    public static string ActiveTasksPausedSub(string rel) => AppLocalization.IsZh
        ? $"已暂停并保留片段 · {rel}"
        : $"Paused with partial output · {rel}";
    public static string ActiveTasksStatusKey => AppLocalization.T("任务状态", "Task Status");
    public static string ActiveTasksSectionStreaming => AppLocalization.T("正在生成", "Streaming");
    public static string ActiveTasksSectionUnread => AppLocalization.T("待查看新回复", "Unread Replies");
    public static string ActiveTasksSectionPausedError => AppLocalization.T("已暂停与异常", "Paused & Errors");

    // ClearSessionPickerPage
    public static string ClearPickerPlaceholder => AppLocalization.T(
        "搜索要清理的会话（Enter 清空消息保留配置 · Ctrl+Delete 彻底删除）…",
        "Search session to clear (Enter clears messages · Ctrl+Delete removes permanently)…");
    public static string ClearPickerEmptyTitle => AppLocalization.T("没有可清除的会话", "No sessions to clear");
    public static string ClearPickerEmptySub => AppLocalization.T("当前历史会话为空", "Chat history is currently empty");
    public static string ClearPickerRunningTag => AppLocalization.T("运行中", "Running");
    public static string ClearPickerRunningSub(string rel) => AppLocalization.IsZh
        ? $"正在后台运行（清理前将自动中止）· {rel}"
        : $"Running in background (will stop first) · {rel}";
    public static string ClearPickerHistorySub(int turns, string rel) => AppLocalization.IsZh
        ? $"{turns} 轮对话 · 更新于 {rel}"
        : $"{FormatTurnsCount(turns)} · Updated {rel}";
    public static string ClearPickerSectionRunning => AppLocalization.T("后台运行中", "Running in Background");
    public static string ClearPickerSectionHistory => AppLocalization.T("历史会话", "Session History");
    public static string ClearPickerClearTitle => AppLocalization.T("清空消息记录（保留会话与模型配置）", "Clear Messages (Keep Session & Model)");
    public static string ClearPickerClearSub => AppLocalization.T("便于后续以相同模型和 System Prompt 继续复用", "Reuse the same model and System Prompt later");
    public static string ClearPickerDeleteTitle => AppLocalization.T("彻底删除此会话（移除全部历史）", "Delete Session Permanently (Remove All)");
    public static string ClearPickerDeleteSub => AppLocalization.T("永久删除该会话及所有消息", "Permanently deletes this session and all messages");

    // TokenUsageStatsPage
    public static string TokenChartActivityAlt => AppLocalization.T("Token 活动视图", "Token Activity Chart");
    public static string TokenChartModelTrendAlt => AppLocalization.T("按模型每日用量柱状图", "Daily Usage by Model");
    public static string TokenChartRenderFailed(string altText, string? err) => AppLocalization.IsZh
        ? $"「{altText}」Canvas 绘制异常{(string.IsNullOrWhiteSpace(err) ? string.Empty : $"（{err}）")}，请按 **Ctrl+R** 重试或按 **Ctrl+Shift+C** 复制文本统计报告。"
        : $"Failed to render \"{altText}\"{(string.IsNullOrWhiteSpace(err) ? string.Empty : $" ({err})")}. Press **Ctrl+R** to retry or **Ctrl+Shift+C** to copy the text report.";
    public static string TokenCmdRefresh => AppLocalization.T("刷新统计看板", "Refresh Dashboard");
    public static string TokenCmdCopyReportName => AppLocalization.T("复制 Markdown 统计报告", "Copy Markdown Report");
    public static string TokenCmdCopyReportTitle => AppLocalization.T("复制完整 Markdown 统计报告", "Copy Full Markdown Report");
    public static string TokenCmdCopyReportSub => AppLocalization.T("含活跃度指标、同比趋势与按日期/按模型消耗明细", "Includes activity metrics, comparisons, and daily/model breakdown");
    public static string TokenCmdCopiedReportToast => AppLocalization.T("已复制全插件 Token 统计 Markdown 报告", "Copied Token Usage Markdown report");
    public static string TokenCmdSwitch30d => AppLocalization.T("切换趋势周期：近 30 日", "Switch Window: Last 30 Days");
    public static string TokenCmdSwitch7d => AppLocalization.T("切换趋势周期：近 7 日", "Switch Window: Last 7 Days");
    public static string TokenCmdCycleActivityName => AppLocalization.T("切换活动视图（每日 / 每周 / 累计）", "Cycle Activity View (Daily / Weekly / Cumulative)");
    public static string TokenCmdCycleActivityTitle => AppLocalization.T("切换活动视图（每日 → 每周 → 累计）", "Cycle Activity View (Daily → Weekly → Cumulative)");
    public static string TokenCmdShowAllModelsName => AppLocalization.T("显示全部模型", "Show All Models");
    public static string TokenCmdShowAllModelsTitle => AppLocalization.T("恢复显示全部模型", "Restore All Models");
    public static string TokenCmdExportMdName => AppLocalization.T("导出 Markdown 统计报告", "Export Markdown Report");
    public static string TokenCmdExportMdTitle => AppLocalization.T("导出统计报告为 .md 文件", "Export Report to .md File");
    public static string TokenCmdExportedMdToast(string dir) => AppLocalization.IsZh
        ? $"已导出 Markdown 报告至 {dir}（路径已复制）"
        : $"Exported Markdown report to {dir} (path copied)";
    public static string TokenCmdExportCsvName => AppLocalization.T("导出 CSV 明细账单", "Export CSV Usage Log");
    public static string TokenCmdExportCsvTitle => AppLocalization.T("导出全部原始明细为 .csv 文件", "Export All Raw Records to .csv");
    public static string TokenCmdExportCsvSub => AppLocalization.T("UTF-8 BOM 格式，可直接用 Excel 打开分析", "UTF-8 BOM format, ready to open in Excel");
    public static string TokenCmdExportedCsvToast(string dir) => AppLocalization.IsZh
        ? $"已导出全部 CSV 用量明细至 {dir}（路径已复制）"
        : $"Exported CSV usage log to {dir} (path copied)";
    public static string TokenCmdQuickAsk => AppLocalization.T("发起快速提问", "Start Quick Ask");
    public static string TokenCmdResetName => AppLocalization.T("重置历史统计", "Reset Usage History");
    public static string TokenCmdResetTitle => AppLocalization.T("重置全部历史统计", "Reset All Token Stats");
    public static string TokenCmdResetSub => AppLocalization.T("仅清空用量账本，不影响会话、记忆与待办", "Clears only usage ledger; sessions, memories & todos remain intact");
    public static string TokenCmdResetConfirmTitle => AppLocalization.T("确认清空全部 Token 用量历史统计？", "Clear all Token Usage history?");
    public static string TokenCmdResetConfirmDesc => AppLocalization.T(
        "仅清空独立 Token 账本记录，不会影响您的任何历史会话、长期记忆、待办清单与 API 密钥。",
        "Clears only the Token Usage ledger. Your chat sessions, memories, todos, and API keys are untouched.");
    public static string TokenCmdResetConfirmPrimary => AppLocalization.T("确认清空统计", "Confirm Reset");
    public static string TokenCmdResetSuccessToast => AppLocalization.T("已重置全部历史 Token 用量统计", "Token usage history has been reset");

    // MemoriesListPage & EditMemoryFormPage
    public static string MemoriesPageName => AppLocalization.T("AI 长期记忆库", "AI Long-Term Memory");
    public static string MemoriesPlaceholder => AppLocalization.T(
        "输入检索或回车速记新记忆 · Ctrl+N 表单新建 · Ctrl+P 常驻置顶 · Ctrl+D 启停",
        "Search or press Enter to quick-save · Ctrl+N form · Ctrl+P pin · Ctrl+D toggle");
    public static string MemoriesQuickSaveName => AppLocalization.T("快速记为新记忆", "Quick Save Memory");
    public static string MemoriesSectionQuickSave => AppLocalization.T("快速记入", "Quick Save");
    public static string MemoriesQuickSaveTitle(string shortText) => AppLocalization.IsZh
        ? $"快速记为新记忆：{shortText}"
        : $"Quick Save Memory: {shortText}";
    public static string MemoriesQuickSaveSub => AppLocalization.T(
        "Enter 零延迟入库并清空继续录入 · Ctrl+L 转入完整表单配置分类与置顶",
        "Enter to save instantly & continue · Ctrl+L to set category & pin in form");
    public static string MemoriesQuickTag => AppLocalization.T("速记", "Quick");
    public static string MemoriesZeroFormTitle => AppLocalization.T("零表单快速记忆", "Zero-Form Quick Memory");
    public static string MemoriesZeroFormBody(string text) => AppLocalization.IsZh
        ? $"**拟保存正文**\n\n{text}\n\n按 `Enter` 立即本地入库（零 Token 消耗）；按 `Ctrl+L` 带入草稿至表单设置分类、关键词与常驻置顶。"
        : $"**Content to Save**\n\n{text}\n\nPress `Enter` to save locally (0 tokens), or `Ctrl+L` to set category, keywords, and pin.";
    public static string MemoriesToFormAction => AppLocalization.T("转入完整表单编辑分类与置顶", "Edit Category & Pin in Full Form");
    public static string MemoriesEmptyBodyEnabled => AppLocalization.T(
        "直接在上方搜索框输入任意偏好、项目栈或长期约束并按 `Enter` 即可零延迟入库；也可按 `Enter` 打开完整表单或导入 JSON 备份。",
        "Type any preference, tech stack, or standing rule above and press `Enter` to save instantly, or open the form / import a JSON backup.");
    public static string MemoriesEmptyBodyDisabled => AppLocalization.T(
        "> **[提示]** 全局长期记忆当前已在扩展设置中关闭。您仍可整理记忆库，启用后将自动参与会话上下文召回。",
        "> **[Note]** Long-Term Memory is currently disabled in extension Settings. You can still organize memories here; they will inject once enabled.");
    public static string MemoriesSectionStart => AppLocalization.T("开始使用", "Get Started");
    public static string MemoriesCreateFirstTitle => AppLocalization.T("新建第一条长期记忆", "Create Your First Memory");
    public static string MemoriesCreateFirstSub => AppLocalization.T(
        "也可直接在上方输入框打字回车速记，或在提问页使用 /mem <内容>",
        "Or type above and press Enter, or use /mem <note> in Quick Ask");
    public static string MemoriesLocalEngineTitle => AppLocalization.T("AI 长期记忆库（纯本地 SQLite + FTS5）", "AI Long-Term Memory (Local SQLite + FTS5)");
    public static string MemoriesSectionPinned => AppLocalization.T("常驻必注入（置顶）", "Always-On (Pinned)");
    public static string MemoriesSectionEnabled => AppLocalization.T("按需召回（已启用）", "On-Demand Recall (Enabled)");
    public static string MemoriesAlwaysOnTag => AppLocalization.T("常驻", "Pinned");
    public static string MemoriesHitCount(int count) => AppLocalization.IsZh
        ? $"命中 {count} 次"
        : $"{count} {(count == 1 ? "hit" : "hits")}";
    public static string MemoriesUnpinName => AppLocalization.T("取消常驻置顶", "Unpin Memory");
    public static string MemoriesPinName => AppLocalization.T("设为常驻必注入", "Pin Always-On");
    public static string MemoriesPinTitle => AppLocalization.T("设为常驻置顶（必注入）", "Pin as Always-On");
    public static string MemoriesUnpinnedToast => AppLocalization.T("已取消常驻置顶（转为按需召回）", "Unpinned (switched to on-demand recall)");
    public static string MemoriesPinnedToast => AppLocalization.T("已设为常驻置顶（每次对话优先注入）", "Pinned (injected into every chat)");
    public static string MemoriesDisableName => AppLocalization.T("停用此记忆", "Disable Memory");
    public static string MemoriesEnableName => AppLocalization.T("启用此记忆", "Enable Memory");
    public static string MemoriesDisabledToast => AppLocalization.T("已停用此条记忆", "Memory disabled");
    public static string MemoriesEnabledToast => AppLocalization.T("已启用此条记忆", "Memory enabled");
    public static string MemoriesCopyName => AppLocalization.T("复制记忆内容", "Copy Memory");
    public static string MemoriesCopyTitle => AppLocalization.T("复制记忆正文", "Copy Memory Content");
    public static string MemoriesCopiedToast => AppLocalization.T("已复制记忆内容到剪贴板", "Memory copied to clipboard");
    public static string MemoriesDeleteName => AppLocalization.T("删除此记忆", "Delete Memory");
    public static string MemoriesDeleteTitle => AppLocalization.T("彻底删除此记忆", "Delete Memory Permanently");
    public static string MemoriesDeleteConfirmTitle(string shortTitle) => AppLocalization.IsZh
        ? $"确认删除长期记忆「{shortTitle}」？"
        : $"Delete memory \"{shortTitle}\"?";
    public static string MemoriesDeleteConfirmDesc => AppLocalization.T(
        "删除后将不再参与未来会话的上下文召回，此操作不可撤销。",
        "This memory will no longer be recalled in future chats. This cannot be undone.");
    public static string CommonConfirmDelete => AppLocalization.T("确认删除", "Confirm Delete");
    public static string MemoriesDeletedToast(string shortTitle) => AppLocalization.IsZh
        ? $"已删除记忆「{shortTitle}」"
        : $"Deleted memory \"{shortTitle}\"";
    public static string MemoriesEditAction => AppLocalization.T("编辑记忆详情", "Edit Memory");
    public static string MemoriesNewFormAction => AppLocalization.T("新建长期记忆（表单）", "New Memory (Form)");
    public static string CommonOpenSourceSession(string shortTitle) => AppLocalization.IsZh
        ? $"打开来源会话：{shortTitle}"
        : $"Open Source Session: {shortTitle}";
    public static string MemoriesStatusCategoryKey => AppLocalization.T("状态与分类", "Status & Category");
    public static string MemoriesRecallHitsKey => AppLocalization.T("召回命中", "Recall Hits");
    public static string MemoriesRecallHitsValue(int count, string rel) => AppLocalization.IsZh
        ? $"已命中 {count} 次 · 最近 {rel}"
        : $"{MemoriesHitCount(count)} · Last {rel}";
    public static string MemoriesRecallNever => AppLocalization.T("尚未被对话召回", "Not recalled yet");
    public static string MemoriesKeywordsKey => AppLocalization.T("检索关键词", "Keywords");
    public static string CommonSourceSessionKey => AppLocalization.T("来源会话", "Source Session");
    public static string MemoriesExportName => AppLocalization.T("导出记忆库 JSON 备份", "Export Memories JSON");
    public static string MemoriesExportTitle => AppLocalization.T("导出记忆库为 JSON 备份", "Export Memories to JSON Backup");
    public static string MemoriesExportedToast(string dir) => AppLocalization.IsZh
        ? $"已导出记忆库 JSON 备份至 {dir}（路径已复制）"
        : $"Exported Memories JSON backup to {dir} (path copied)";
    public static string MemoriesImportName => AppLocalization.T("从 JSON 备份导入记忆", "Import Memories JSON");
    public static string MemoriesImportTitle => AppLocalization.T("从 JSON 备份导入记忆（自动去重）", "Import Memories from JSON (Deduplicated)");
    public static string MemoriesImportSub => AppLocalization.T("选择本地 Memories_*.json 文件合并导入", "Pick a local Memories_*.json file to merge");
    public static string MemoriesImportDialogTitle => AppLocalization.T("选择长期记忆 JSON 备份文件", "Select Long-Term Memory JSON Backup");
    public static string MemoriesImportNoneFound => AppLocalization.T("未在所选 JSON 文件中解析到有效记忆条目", "No valid memory entries found in the selected JSON file");
    public static string MemoriesImportDoneToast(int added, int skipped) => AppLocalization.IsZh
        ? $"导入完成：新增 {added} 条记忆，跳过重复 {skipped} 条"
        : $"Import complete: {added} added, {skipped} duplicates skipped";
    public static string MemoriesImportFailedToast(string err) => AppLocalization.IsZh
        ? $"导入记忆失败：{err}"
        : $"Failed to import memories: {err}";
    public static string MemoriesFilterAll => AppLocalization.T("全部记忆", "All Memories");
    public static string MemoriesFilterEnabled => AppLocalization.T("已启用", "Enabled");
    public static string MemoriesFilterPinned => AppLocalization.T("常驻置顶", "Pinned");
    public static string MemoriesFilterByCategory => AppLocalization.T("按分类筛选", "Filter by Category");
    public static string MemoriesFilterOther => AppLocalization.T("其他状态", "Other");
    public static string EditMemoryNewTitle => AppLocalization.T("新建长期记忆", "New Long-Term Memory");
    public static string EditMemoryEditTitle(string shortTitle) => AppLocalization.IsZh ? $"编辑记忆 · {shortTitle}" : $"Edit Memory · {shortTitle}";
    public static string EditMemoryTitleLabel => AppLocalization.T("简短主题（可选，留空自动提炼）", "Short Title (optional, auto-derived if empty)");
    public static string EditMemoryTitlePlaceholder => AppLocalization.T("例如：主力技术栈 / 回复风格偏好", "e.g. Primary Tech Stack / Reply Style");
    public static string EditMemoryContentLabel => AppLocalization.T("记忆正文（精炼事实、偏好或约束）", "Memory Content (facts, preferences, or standing rules)");
    public static string EditMemoryContentPlaceholder => AppLocalization.T(
        "例如：我主要使用 C#、.NET 10 与 PowerToys CmdPal，请直接给出可运行代码…",
        "e.g. I primarily work with C#, .NET 10, and PowerToys CmdPal; prefer concise runnable code…");
    public static string EditMemoryContentRequired => AppLocalization.T("记忆正文不能为空", "Memory content cannot be empty");
    public static string EditMemoryCategoryLabel => AppLocalization.T("分类", "Category");
    public static string EditMemoryKeywordsLabel => AppLocalization.T("检索关键词（可选，逗号分隔）", "Search Keywords (optional, comma-separated)");
    public static string EditMemoryKeywordsPlaceholder => AppLocalization.T("例如：csharp, dotnet, fluent, sqlite", "e.g. csharp, dotnet, fluent, sqlite");
    public static string EditMemoryPinnedToggle => AppLocalization.T(
        "常驻必注入（置顶，所有开启记忆的会话均优先携带）",
        "Always-On Pin (injected into every session with Memory enabled)");
    public static string EditMemoryEnabledToggle => AppLocalization.T("启用此条记忆", "Enable this memory");
    public static string EditMemorySubmit => AppLocalization.T("保存记忆", "Save Memory");
    public static string EditMemorySavedToast(string shortTitle) => AppLocalization.IsZh
        ? $"已保存长期记忆「{shortTitle}」"
        : $"Saved memory \"{shortTitle}\"";

    // TodoListPage & EditTodoFormPage
    public static string TodoPageName => AppLocalization.T("AI 待办清单", "AI Todo List");
    public static string TodoPlaceholder => AppLocalization.T(
        "输入快速新建（支持 !高 #工作 @明天 14:00）· Enter 勾选完成 · Ctrl+Enter AI 拆解",
        "Type to quick-add (!high #work @tomorrow 14:00) · Enter toggle done · Ctrl+Enter AI breakdown");
    public static string TodoPreviewTitleLabel => AppLocalization.T("**标题**：", "**Title**: ");
    public static string TodoPreviewPriorityLabel => AppLocalization.T("**优先级**：", "**Priority**: ");
    public static string TodoPreviewCategoryPrefix => AppLocalization.T(" · **分类**：`#", " · **Tag**: `#");
    public static string TodoPreviewDueLabel => AppLocalization.T("\n\n**截止**：", "\n\n**Due**: ");
    public static string TodoPreviewRemindHint => AppLocalization.T("（同时开启本地到期提醒）", " (local reminder enabled)");
    public static string TodoPreviewFooterHint => AppLocalization.T(
        "\n\n> 按 `Enter` 立即落库并清空继续录入下一条；按 `Ctrl+L` 带入草稿至完整表单补充备注。",
        "\n\n> Press `Enter` to save & continue adding; press `Ctrl+L` for full form with notes.");
    public static string TodoSectionQuickCreate => AppLocalization.T("快速新建", "Quick Add");
    public static string TodoQuickCreateTitle(string shortTitle) => AppLocalization.IsZh
        ? $"快速新建待办：{shortTitle}"
        : $"Quick Add Todo: {shortTitle}";
    public static string TodoQuickCreateSub => AppLocalization.T(
        "Enter 立即创建并继续录入 · 支持 !高 !紧急 #标签 @今天 @明天 14:00 · Ctrl+L 完整表单",
        "Enter to add & continue · Supports !high !urgent #tag @today @tomorrow 14:00 · Ctrl+L full form");
    public static string TodoQuickPreviewDetailsTitle => AppLocalization.T("自然速记实时预览", "Live Quick-Capture Preview");
    public static string TodoFilterOpen => AppLocalization.T("未完成", "Open");
    public static string TodoFilterTodayOverdue => AppLocalization.T("今日与逾期", "Today & Overdue");
    public static string TodoFilterHigh => AppLocalization.T("高优先级", "High Priority");
    public static string TodoFilterInProgress => AppLocalization.T("进行中", "In Progress");
    public static string TodoFilterCompleted => AppLocalization.T("已完成", "Completed");
    public static string TodoFilterAll => AppLocalization.T("全部待办", "All Todos");
    public static string TodoFilterAllShort => AppLocalization.T("全部", "All");
    public static string TodoEmptyViewTitle(string filterLabel) => AppLocalization.IsZh
        ? $"「{filterLabel}」视图暂无待办事项"
        : $"No todos in \"{filterLabel}\"";
    public static string TodoEmptyViewSub => AppLocalization.T(
        "直接在上方搜索框输入并回车速记（如：写周报 !高 #工作 @明天 14:00），或按 Enter 打开新建表单",
        "Type above to quick-add (e.g. Ship release !high #work @tomorrow 14:00), or press Enter for form");
    public static string TodoEmptyDetailsTitle => AppLocalization.T("AI 赋能待办清单（纯键盘流）", "AI-Powered Todo List (Keyboard First)");
    public static string TodoEmptyDetailsBody => AppLocalization.T(
        "- **零表单速记**：直接打字支持 `!高` / `!紧急` / `!p1`、`#工作`、`@明天 14:00`\n- **AI 拆解**：选中待办按 `Ctrl+Enter` 让 AI 生成分步执行方案\n- **对话提取**：任意 AI 会话中按 `Ctrl+Shift+L` 一键提取行动项",
        "- **Quick Capture**: Type naturally with `!high` / `!urgent` / `!p1`, `#work`, `@tomorrow 14:00`\n- **AI Breakdown**: Press `Ctrl+Enter` on any todo for a step-by-step AI plan\n- **Extract from Chat**: Press `Ctrl+Shift+L` inside any chat to extract action items");
    public static string TodoToggleRestoreName => AppLocalization.T("恢复为未完成", "Mark Open");
    public static string TodoToggleDoneName => AppLocalization.T("勾选完成", "Mark Completed");
    public static string TodoRestoredToast(string shortTitle) => AppLocalization.IsZh ? $"已恢复待办「{shortTitle}」" : $"Reopened \"{shortTitle}\"";
    public static string TodoCompletedToast(string shortTitle) => AppLocalization.IsZh ? $"已完成「{shortTitle}」" : $"Completed \"{shortTitle}\"";
    public static string TodoCyclePriorityName(string nextLabel) => AppLocalization.IsZh ? $"切换优先级为{nextLabel}" : $"Set Priority: {nextLabel}";
    public static string TodoPriorityChangedToast(string nextLabel) => AppLocalization.IsZh ? $"优先级已切换为：{nextLabel}" : $"Priority set to: {nextLabel}";
    public static string TodoCyclePriorityTitle(string nextLabel) => AppLocalization.IsZh ? $"轮换优先级（→ {nextLabel}）" : $"Cycle Priority (→ {nextLabel})";
    public static string TodoUnmarkInProgressName => AppLocalization.T("取消进行中标记", "Remove In-Progress");
    public static string TodoMarkInProgressName => AppLocalization.T("标记为进行中", "Mark In Progress");
    public static string TodoBackToPendingTitle => AppLocalization.T("切回待办状态", "Move Back to Pending");
    public static string TodoBackToPendingToast => AppLocalization.T("已恢复为待办状态", "Moved back to Pending");
    public static string TodoMarkedInProgressToast => AppLocalization.T("已标记为进行中", "Marked as In Progress");
    public static string TodoCopySingleName => AppLocalization.T("复制此待办为 Markdown", "Copy Todo as Markdown");
    public static string TodoCopySingleTitle => AppLocalization.T("复制此待办（Markdown）", "Copy Todo (Markdown)");
    public static string TodoCopiedSingleToast => AppLocalization.T("已复制待办条目为 Markdown Checklist", "Copied todo as Markdown checklist");
    public static string TodoCopyFilteredName(int count) => AppLocalization.IsZh ? $"复制当前筛选清单（{count} 条）" : $"Copy Filtered List ({count})";
    public static string TodoCopyFilteredTitle(int count) => AppLocalization.IsZh ? $"复制当前筛选清单（共 {count} 条）" : $"Copy Filtered List ({count})";
    public static string TodoCopiedFilteredToast(int count) => AppLocalization.IsZh
        ? $"已复制 {count} 条待办为 Markdown Checklist"
        : $"Copied {count} {(count == 1 ? "todo" : "todos")} as Markdown checklist";
    public static string TodoDeleteName => AppLocalization.T("删除待办", "Delete Todo");
    public static string TodoDeleteTitle => AppLocalization.T("彻底删除此待办", "Delete Todo Permanently");
    public static string TodoDeleteConfirmTitle(string shortTitle) => AppLocalization.IsZh ? $"确认删除待办「{shortTitle}」？" : $"Delete todo \"{shortTitle}\"?";
    public static string CommonIrreversible => AppLocalization.T("此操作不可撤销。", "This cannot be undone.");
    public static string TodoDeletedToast(string shortTitle) => AppLocalization.IsZh ? $"已删除待办「{shortTitle}」" : $"Deleted todo \"{shortTitle}\"";
    public static string TodoAiBreakdownTitle => AppLocalization.T("让 AI 拆解 / 协助完成此待办", "AI Breakdown & Action Plan");
    public static string TodoAiBreakdownSub => AppLocalization.T(
        "携带标题、备注与长期记忆开启新 AI 对话生成执行步骤",
        "Start a new AI chat with title, notes & memory to generate concrete steps");
    public static string TodoEditAction => AppLocalization.T("编辑待办详情、备注与提醒", "Edit Todo, Notes & Reminder");
    public static string TodoNewFormAction => AppLocalization.T("新建待办事项（表单）", "New Todo (Form)");
    public static string TodoAiDailyPlanTitle(int openCount) => AppLocalization.IsZh
        ? $"让 AI 规划今日待办优先级（{openCount} 项未完成）"
        : $"AI Daily Priority Plan ({openCount} open)";
    public static string TodoAiDailyPlanSub => AppLocalization.T(
        "按紧急度、截止时间与依赖生成今日 Top 3 聚焦计划",
        "Rank open todos by urgency and deadlines into a focused Top-3 plan");
    public static string TodoClearCompletedName => AppLocalization.T("一键清理已完成项", "Clear Completed Todos");
    public static string TodoClearCompletedTitle(int count) => AppLocalization.IsZh
        ? $"一键清理已完成项（{count} 条）"
        : $"Clear Completed Todos ({count})";
    public static string TodoClearCompletedConfirmTitle(int count) => AppLocalization.IsZh
        ? $"确认清理全部 {count} 条已完成待办？"
        : $"Clear all {count} completed {(count == 1 ? "todo" : "todos")}?";
    public static string TodoClearCompletedConfirmDesc => AppLocalization.T(
        "仅删除状态为已完成的待办记录，未完成与进行中任务不受影响。",
        "Deletes only completed todos; open and in-progress items remain untouched.");
    public static string TodoClearCompletedConfirmPrimary(int count) => AppLocalization.IsZh ? $"确认清理 ({count})" : $"Confirm Clear ({count})";
    public static string TodoClearedCompletedToast(int count) => AppLocalization.IsZh
        ? $"已清理 {count} 条已完成待办"
        : $"Cleared {count} completed {(count == 1 ? "todo" : "todos")}";
    public static string TodoNoNotesHint => AppLocalization.T(
        "*暂无补充备注。按 `Ctrl+Enter` 让 AI 拆解此待办并生成可执行步骤，或按 `Ctrl+E` 编辑备注。*",
        "*No notes yet. Press `Ctrl+Enter` for an AI step-by-step breakdown, or `Ctrl+E` to add notes.*");
    public static string TodoStatusPriorityKey => AppLocalization.T("状态与优先级", "Status & Priority");
    public static string TodoDueTimeKey => AppLocalization.T("截止时间", "Due");
    public static string TodoReminderKey => AppLocalization.T("桌面提醒", "Reminder");
    public static string TodoRemindedSuffix => AppLocalization.T(" · 已提醒", " · Reminded");
    public static string TodoRemindPendingSuffix => AppLocalization.T(" · 待提醒", " · Scheduled");
    public static string TodoCompletedAtKey => AppLocalization.T("完成时间", "Completed");
    public static string TodoCreatedAtKey => AppLocalization.T("创建时间", "Created");
    public static string TodoSectionOverdue => AppLocalization.T("已逾期", "Overdue");
    public static string TodoSectionDueToday => AppLocalization.T("今日到期", "Due Today");
    public static string TodoSectionPending => AppLocalization.T("待办", "To Do");
    public static string TodoPriorityShortUrgent => AppLocalization.T("紧急", "Urgent");
    public static string TodoPriorityShortHigh => AppLocalization.T("高优", "High");
    public static string TodoPriorityShortMedium => AppLocalization.T("中优", "Medium");
    public static string TodoPriorityShortLow => AppLocalization.T("低优", "Low");

    public static string EditTodoNewName => AppLocalization.T("新建待办事项", "New Todo");
    public static string EditTodoNewTitle => AppLocalization.T("新建待办事项 · Todo", "New Todo");
    public static string EditTodoEditTitle(string shortTitle) => AppLocalization.IsZh ? $"编辑待办 · {shortTitle}" : $"Edit Todo · {shortTitle}";
    public static string EditTodoTitleLabel => AppLocalization.T("待办标题", "Title");
    public static string EditTodoTitlePlaceholder => AppLocalization.T("例如：修复登录接口超时问题", "e.g. Fix login API timeout");
    public static string EditTodoTitleRequired => AppLocalization.T("待办标题不能为空", "Todo title cannot be empty");
    public static string EditTodoNotesLabel => AppLocalization.T("备注 / AI 拆解步骤（支持 Markdown，可选）", "Notes / AI Breakdown (Markdown supported, optional)");
    public static string EditTodoNotesPlaceholder => AppLocalization.T("输入补充背景、链接或分步 Checklist…", "Add context, links, or a checklist…");
    public static string EditTodoPriorityLabel => AppLocalization.T("优先级", "Priority");
    public static string EditTodoStatusLabel => AppLocalization.T("状态", "Status");
    public static string EditTodoCategoryLabel => AppLocalization.T("分类标签（可选，不带 #）", "Tag / Category (optional, without #)");
    public static string EditTodoCategoryPlaceholder => AppLocalization.T("例如：工作 / 学习 / 项目名", "e.g. work / study / project");
    public static string EditTodoDueLabel => AppLocalization.T("截止时间（可选）", "Due Date (optional)");
    public static string EditTodoDuePlaceholder => AppLocalization.T(
        "支持 今天 / 明天 14:00 / 2026-12-20 / 12-20 18:00",
        "e.g. today / tomorrow 14:00 / 2026-12-20 / 12-20 18:00");
    public static string EditTodoRemindLabel => AppLocalization.T("本地桌面提醒时间（可选）", "Desktop Reminder Time (optional)");
    public static string EditTodoRemindPlaceholder => AppLocalization.T(
        "留空则不单独提醒，支持 明天 09:30 / 2026-12-20 14:00",
        "Leave blank for no alert; e.g. tomorrow 09:30 / 2026-12-20 14:00");
    public static string EditTodoSubmit => AppLocalization.T("保存待办", "Save Todo");
    public static string EditTodoInvalidDue(string? raw) => AppLocalization.IsZh
        ? $"截止时间格式无法识别：{raw}（示例：明天 14:00 或 2026-12-20）"
        : $"Unrecognized due date format: {raw} (e.g. tomorrow 14:00 or 2026-12-20)";
    public static string EditTodoInvalidRemind(string? raw) => AppLocalization.IsZh
        ? $"提醒时间格式无法识别：{raw}（示例：明天 09:30 或 2026-12-20 14:00）"
        : $"Unrecognized reminder format: {raw} (e.g. tomorrow 09:30 or 2026-12-20 14:00)";
    public static string EditTodoSavedToast(string shortTitle) => AppLocalization.IsZh
        ? $"已保存待办「{shortTitle}」"
        : $"Saved todo \"{shortTitle}\"";
}
