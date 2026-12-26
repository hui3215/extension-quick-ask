using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // GlobalSettingsManager
    public static string SettingLanguageLabel => AppLocalization.T("界面语言 / Language", "Language / 界面语言");
    public static string SettingLanguageDesc => AppLocalization.T(
        "切换扩展的界面语言、内置指令模板、AI 工具说明与系统提示词；修改后立即生效，无需重启 Command Palette",
        "Switch extension UI language, built-in prompt templates, AI tool descriptions, and default system prompts. Takes effect immediately.");
    public static string SettingLanguageAuto => AppLocalization.T("跟随系统（自动） / Auto", "Auto (Follow System)");
    public static string SettingLanguageZh => "简体中文 (zh-CN)";
    public static string SettingLanguageEn => "English (en-US)";

    public static string SettingFallbackRankingModeLabel => AppLocalization.T("全局结果中的 AI 提问排序", "AI Ask Ranking in Global Results");
    public static string SettingFallbackRankingModeDesc => AppLocalization.T(
        "自动识别自然语言提问、显式指令（/tr /web /todo @模型 ?）与系统操作（应用/命令行/路径/网址/计算）动态调整排序。提示：首次使用请在 Command Palette「设置 → 扩展 → AI Chat → 回退命令 → 向 AI 快速提问」开启「包含在全局结果中」",
        "Automatically distinguishes AI questions and explicit directives (/tr /web /todo @model ?) from apps, CLI commands, paths, URLs, and math to adjust ranking in Command Palette Results. Tip: enable 'Include in global results' once under Command Palette Settings → Extensions → AI Chat → Fallbacks → Quick Ask AI.");
    public static string SettingFallbackRankingSmart => AppLocalization.T("智能意图排序（推荐 · 问 AI 置顶，非 AI 沉底）", "Smart Intent Ranking (Recommended · Boost AI, Demote Non-AI)");
    public static string SettingFallbackRankingSmartHide => AppLocalization.T("智能意图排序（问 AI 置顶，非 AI 直接隐藏）", "Smart Intent Ranking (Boost AI, Hide Non-AI Inputs)");
    public static string SettingFallbackRankingAlwaysTop => AppLocalization.T("始终优先置顶（所有输入均排在 WinGet / 运行 / 网页搜索前）", "Always Prioritize (Rank Above WinGet / Run / Web Search)");
    public static string SettingFallbackRankingClassic => AppLocalization.T("经典固定样式（向 AI 提问：{输入}，不做意图升降权）", "Classic Fixed Format (Ask AI: {query}, No Intent Reordering)");

    public static string SettingHideAfterCopyLabel => AppLocalization.T("复制回复/代码块后自动隐藏面板", "Auto-Hide Palette After Copy");
    public static string SettingHideAfterCopyDesc => AppLocalization.T(
        "按 Ctrl+Shift+C / Ctrl+Shift+K 复制后自动隐藏面板回到原窗口，同时保留当前会话现场",
        "Hide Command Palette after copying with Ctrl+Shift+C / Ctrl+Shift+K while preserving the active session");

    public static string SettingNotifModeLabel => AppLocalization.T("后台桌面通知策略", "Background Desktop Notifications");
    public static string SettingNotifModeDesc => AppLocalization.T(
        "关闭命令面板后，控制后台 AI 生成完成或异常时是否弹出 Windows 桌面通知及提示音",
        "Control Windows toast notifications and sound when background tasks finish or fail while Command Palette is closed");
    public static string SettingNotifAll => AppLocalization.T("完成与异常均通知（有声）", "Notify on completion & errors (with sound)");
    public static string SettingNotifAllSilent => AppLocalization.T("完成与异常均通知（静音）", "Notify on completion & errors (silent)");
    public static string SettingNotifErrorsOnly => AppLocalization.T("仅请求异常时通知", "Errors only");
    public static string SettingNotifMuted => AppLocalization.T("关闭所有后台通知", "Off (disable all)");

    public static string SettingDefaultProviderLabel => AppLocalization.T("默认 AI 服务商", "Default AI Provider");
    public static string SettingDefaultProviderDesc => AppLocalization.T(
        "快速提问和新建会话默认使用的平台（API Key 与具体模型请在「AI 模型与 API 配置」中设置）",
        "Default platform for Quick Ask and new sessions (configure API keys and models in 'AI Models & API Config')");

    public static string SettingDefaultSystemPromptLabel => AppLocalization.T("默认 System Prompt", "Default System Prompt");
    public static string SettingDefaultSystemPromptDesc => AppLocalization.T(
        "新会话未单独指定系统提示词时自动使用",
        "Used automatically when a new session does not specify a custom system prompt");
    public static string SettingDefaultSystemPromptPlaceholder => AppLocalization.T(
        "输入全局系统提示词…",
        "Enter global system prompt…");

    public static string SettingTemperatureLabel => AppLocalization.T("默认 Temperature (0.0 ~ 2.0)", "Default Temperature (0.0 – 2.0)");
    public static string SettingTemperatureDesc => AppLocalization.T(
        "控制回复随机性，值越低越确定、越高越发散（默认 0.7）",
        "Controls response randomness: lower is more deterministic, higher is more creative (default 0.7)");

    public static string SettingTimeoutLabel => AppLocalization.T("请求超时时间（秒）", "Request Timeout (seconds)");
    public static string SettingTimeoutDesc => AppLocalization.T(
        "单次对话流式请求的超时上限（10 ~ 600 秒，默认 120）",
        "Timeout limit for a single streaming request (10–600 seconds, default 120)");

    public static string SettingMaxContextTurnsLabel => AppLocalization.T("上下文携带最大轮数", "Max Context Turns");
    public static string SettingMaxContextTurnsDesc => AppLocalization.T(
        "发送给模型时仅携带最近 K 轮有效对话，控制 Token 消耗（默认 10 轮）",
        "Send only the most recent K turns to the model to control token usage (default 10)");

    public static string SettingProxyLabel => AppLocalization.T("HTTP 代理地址（可选）", "HTTP Proxy URL (Optional)");
    public static string SettingProxyDesc => AppLocalization.T(
        "如需通过代理访问海外 AI 服务，填写例如 http://127.0.0.1:7890；留空则使用系统网络",
        "Optional proxy URL (e.g. http://127.0.0.1:7890) for routing AI requests; leave empty to use system network");

    public static string SettingCollapseReasoningLabel => AppLocalization.T("推理模型回复完成后自动折叠思考链", "Auto-Collapse Reasoning When Done");
    public static string SettingCollapseReasoningDesc => AppLocalization.T(
        "正文开始输出或完成后自动折叠思考过程，按 Ctrl+Shift+T 可随时展开/收起",
        "Collapse reasoning traces once content streams or finishes (toggle anytime with Ctrl+Shift+T)");

    public static string SettingCodeBlockStyleLabel => AppLocalization.T("代码块视觉风格", "Code Block Style");
    public static string SettingCodeBlockStyleDesc => AppLocalization.T(
        "选择回复中代码块的卡片样式：VitePress Mac 风格（红黄绿三点、代码组标签、高亮/Diff 色带）或 Fluent 2 卡片",
        "Choose how code blocks render in replies: VitePress Mac Style (traffic lights, code-group tabs, highlight/diff bands) or Fluent 2 Card");
    public static string SettingCodeBlockStyleVitePress => AppLocalization.T("VitePress Mac 风格（推荐）", "VitePress Mac Style (Recommended)");
    public static string SettingCodeBlockStyleFluent => AppLocalization.T("Fluent 2 卡片", "Fluent 2 Card");

    public static string SettingShowCodeLineNumbersLabel => AppLocalization.T("代码块默认显示行号", "Show Code Line Numbers");
    public static string SettingShowCodeLineNumbersDesc => AppLocalization.T(
        "在代码块左侧默认显示行号与竖线分隔（单个代码块仍可通过 :no-line-numbers 覆盖）",
        "Show line numbers and vertical divider by default (individual blocks can override via :no-line-numbers)");

    public static string SettingMemoryEnableLabel => AppLocalization.T("启用 AI 长期记忆（Memory）", "Enable Long-Term Memory");
    public static string SettingMemoryEnableDesc => AppLocalization.T(
        "对话中自动召回常驻与相关的本地长期记忆并注入上下文（纯本地检索，零额外网络请求）",
        "Automatically recall pinned and relevant local long-term memories into chat context (local-only, zero extra network requests)");

    public static string SettingTodoRemindersLabel => AppLocalization.T("启用待办事项（Todo）到期桌面提醒", "Enable Todo Due Reminders");
    public static string SettingTodoRemindersDesc => AppLocalization.T(
        "后台扫描设定了提醒时间的未完成待办，到期时弹出 Windows 原生通知（工具开关请在「AI 工具管理」中配置）",
        "Scan open todos with reminders and show Windows toast alerts when due (configure AI tools in 'AI Tools Management')");

    public static string SettingRemoteImagesLabel => AppLocalization.T("允许自动加载 AI 输出中的远程图片", "Auto-Load Remote Images");
    public static string SettingRemoteImagesDesc => AppLocalization.T(
        "开启后自动拉取并本地缓存 Markdown 中的 http(s):// 图片；关闭后拦截所有第三方图片外网请求",
        "Automatically fetch and cache remote http(s):// Markdown images locally; disable to block outbound image requests");

    public static string SettingMermaidModeLabel => AppLocalization.T("Mermaid 图表渲染隐私策略", "Mermaid Diagram Privacy");
    public static string SettingMermaidModeDesc => AppLocalization.T(
        "默认仅本地离线渲染，绝不外发图表源码；选择在线模式时图表源码将发送至第三方渲染服务",
        "Defaults to offline local rendering so diagram source never leaves your PC; online modes send source to third-party servers");
    public static string SettingMermaidLocalOnly => AppLocalization.T("仅本地离线渲染（推荐 · 零外发）", "Local Offline Only (Recommended · Private)");
    public static string SettingMermaidLocalFallback => AppLocalization.T("本地优先，失败时允许在线回退（外发第三方）", "Local First, Online Fallback (Sends to 3rd Party)");
    public static string SettingMermaidOnlineOnly => AppLocalization.T("仅在线渲染（kroki.io / mermaid.ink · 外发第三方）", "Online Only (kroki.io / mermaid.ink · 3rd Party)");
    public static string SettingMermaidOff => AppLocalization.T("关闭图表渲染（仅保留源码块）", "Off (Keep Code Blocks Only)");

    public static string ProviderCustomSuffix(string name) => AppLocalization.IsZh
        ? $"{name}（自定义）"
        : $"{name} (Custom)";

    public static string ProviderSelectedSuffix(string name) => AppLocalization.IsZh
        ? $"{name}（当前已选）"
        : $"{name} (Selected)";

    // Settings Page Maintenance Card (Logs Export + Backup & Restore)
    public static string SettingsPageTitle => AppLocalization.T("AI Chat 全局设置", "AI Chat Global Settings");
    public static string SettingsPageName => AppLocalization.T("设置", "Settings");

    public static string MaintCardTitle => AppLocalization.T("日志诊断与数据备份", "Diagnostics, Logs & Backup");
    public static string MaintCardSummary(int sessions, int memories, int todos, int logFiles, string logSize) => AppLocalization.IsZh
        ? $"当前数据：{sessions} 个会话 · {memories} 条记忆 · {todos} 条待办 · 现有日志 {logFiles} 个文件（{logSize}）"
        : $"Local data: {sessions} sessions · {memories} memories · {todos} todos · {logFiles} log files ({logSize})";

    public static string MaintIncludeKeysToggle => AppLocalization.T(
        "备份包含 API Key（设密码支持跨设备迁移；不设密码仅同机同账号免密还原）",
        "Include API keys in backup (set a passphrase for cross-device migration; leave blank for same-PC DPAPI restore)");
    public static string MaintPassphraseLabel => AppLocalization.T(
        "备份加密密码（可选，留空则不加密密钥或仅用本机 DPAPI）",
        "Backup Passphrase (Optional — required for cross-device encrypted API keys)");
    public static string MaintPassphrasePlaceholder => AppLocalization.T(
        "输入密码以 AES-256-GCM 加密 API Key（留空则跳过）",
        "Enter passphrase to encrypt API keys with AES-256-GCM (optional)");

    public static string MaintBtnExportLogs => AppLocalization.T("一键导出全部日志", "Export All Logs");
    public static string MaintBtnCreateBackup => AppLocalization.T("创建完整备份", "Create Full Backup");
    public static string MaintBtnPickRestore => AppLocalization.T("从备份还原…", "Restore from Backup…");
    public static string MaintBtnOpenLogFolder => AppLocalization.T("打开日志目录", "Open Log Folder");
    public static string MaintBtnOpenExportFolder => AppLocalization.T("打开导出目录", "Open Export Folder");
    public static string MaintBtnConfirmRestore => AppLocalization.T("确认还原（覆盖现有数据）", "Confirm Restore (Overwrite Local Data)");
    public static string MaintBtnCancelRestore => AppLocalization.T("取消", "Cancel");

    public static string MaintBusyExportingLogs => AppLocalization.T("正在收集并脱敏导出全部日志…", "Collecting and redacting all extension logs…");
    public static string MaintBusyCreatingBackup => AppLocalization.T("正在创建一致性数据备份包…", "Creating consistent full backup archive…");
    public static string MaintBusyPickingBackup => AppLocalization.T("请在文件选择框中选取 .zip 备份包…", "Select a .zip backup archive in the file dialog…");
    public static string MaintBusyRestoring => AppLocalization.T("正在校验备份、创建回滚保护并还原数据…", "Verifying backup, saving rollback snapshot, and restoring…");
    public static string MaintBusyOperationInProgress => AppLocalization.T("当前有维护任务正在执行，请稍候…", "Another maintenance operation is already in progress…");

    public static string MaintExportLogsSuccess(int logFiles, int diagFiles, string fileName, string fullPath) => AppLocalization.IsZh
        ? $"✅ 已导出 {logFiles} 个日志文件与 {diagFiles} 项诊断摘要至 {fileName}（不含 API Key 与聊天正文；路径已复制并在资源管理器中定位）：\n{fullPath}"
        : $"✅ Exported {logFiles} log files and {diagFiles} diagnostic summaries to {fileName} (no API keys or chat content; path copied & revealed in Explorer):\n{fullPath}";
    public static string MaintExportLogsSuccessToast(string fileName) => AppLocalization.IsZh
        ? $"已一键导出日志：{fileName}（路径已复制）"
        : $"Exported all logs: {fileName} (path copied)";
    public static string MaintExportLogsFailed(string err) => AppLocalization.IsZh
        ? $"❌ 日志导出失败：{err}"
        : $"❌ Failed to export logs: {err}";

    public static string MaintBackupSuccess(string fileName, string sizeText, string secretModeLabel, int sessions, int attachments, string fullPath) => AppLocalization.IsZh
        ? $"✅ 备份已创建：{fileName}（{sizeText} · {sessions} 个会话 · {attachments} 个附件 · 密钥策略：{secretModeLabel}；路径已复制并在资源管理器中定位）：\n{fullPath}"
        : $"✅ Backup created: {fileName} ({sizeText} · {sessions} sessions · {attachments} attachments · Keys: {secretModeLabel}; path copied & revealed in Explorer):\n{fullPath}";
    public static string MaintBackupSuccessToast(string fileName) => AppLocalization.IsZh
        ? $"完整备份已保存：{fileName}（路径已复制）"
        : $"Full backup saved: {fileName} (path copied)";
    public static string MaintBackupFailed(string err) => AppLocalization.IsZh
        ? $"❌ 创建备份失败：{err}"
        : $"❌ Backup failed: {err}";

    public static string MaintSecretModeLabel(string secretMode) => secretMode switch
    {
        Core.Models.BackupSecretModes.AesGcmPassphrase => AppLocalization.T("AES-256-GCM 密码加密（支持跨设备）", "AES-256-GCM passphrase encrypted (portable)"),
        Core.Models.BackupSecretModes.DpapiSameUser => AppLocalization.T("本机 DPAPI（仅同设备同账号免密）", "Same-PC Windows DPAPI"),
        _ => AppLocalization.T("不含 API Key", "API keys excluded"),
    };

    public static string MaintRestoreConfirmHeading(string fileName) => AppLocalization.IsZh
        ? $"确认还原备份包：{fileName}"
        : $"Confirm Restore: {fileName}";
    public static string MaintRestoreFactTime => AppLocalization.T("备份时间", "Created");
    public static string MaintRestoreFactVersion => AppLocalization.T("备份版本", "App Version");
    public static string MaintRestoreFactSize => AppLocalization.T("文件大小", "Archive Size");
    public static string MaintRestoreFactContents => AppLocalization.T("包含内容", "Contents");
    public static string MaintRestoreFactSecrets => AppLocalization.T("密钥模式", "API Keys");
    public static string MaintRestoreContentsValue(int sessions, int messages, int providers, int memories, int todos, int templates, int attachments) => AppLocalization.IsZh
        ? $"{sessions} 会话 / {messages} 消息 · {providers} 服务商 · {memories} 记忆 · {todos} 待办 · {templates} 模板 · {attachments} 附件"
        : $"{sessions} sessions / {messages} msgs · {providers} providers · {memories} memories · {todos} todos · {templates} templates · {attachments} attachments";
    public static string MaintRestoreOverwriteNotice => AppLocalization.T(
        "⚠️ 还原将全量覆盖当前的全局设置、对话记录、服务商配置、记忆、待办与附件。系统会自动停止运行中的任务并创建临时回滚备份，还原后立即热生效无需重启。",
        "⚠️ Restore overwrites current global settings, chats, providers, memories, todos, and attachments. Active tasks will be stopped and an automatic rollback snapshot is taken first; changes take effect immediately without restarting.");
    public static string MaintRestoreNoKeysNotice => AppLocalization.T(
        "ℹ️ 此备份不包含 API Key，还原后请在「模型与 API 配置」中重新填写密钥。",
        "ℹ️ This backup does not contain API keys. Re-enter keys in 'AI Models & API Config' after restoring.");
    public static string MaintRestorePassphraseLabel => AppLocalization.T(
        "请输入该备份的解密密码",
        "Enter Backup Decryption Passphrase");
    public static string MaintRestorePassphrasePlaceholder => AppLocalization.T(
        "输入创建此备份时设置的加密密码…",
        "Enter the passphrase used when creating this backup…");
    public static string MaintRestoreCanceled => AppLocalization.T("已取消还原操作，现有数据未做任何改动。", "Restore canceled. No local data was changed.");
    public static string MaintRestoreInspectFailed(string err) => AppLocalization.IsZh
        ? $"❌ 无法读取备份包：{err}"
        : $"❌ Invalid backup archive: {err}";
    public static string MaintRestoreFailed(string err) => AppLocalization.IsZh
        ? $"❌ 还原失败（已自动回滚保持原数据）：{err}"
        : $"❌ Restore failed (original data preserved): {err}";
    public static string MaintRestoreSuccess(int sessions, int memories, int todos, int restoredSecrets, int remappedAttachments, string? warningDetail)
    {
        var baseMsg = AppLocalization.IsZh
            ? $"✅ 还原成功并已热生效！已恢复 {sessions} 个会话、{memories} 条记忆、{todos} 条待办（还原密钥 {restoredSecrets} 个，重映射附件 {remappedAttachments} 个）。"
            : $"✅ Restored and reloaded live! Recovered {sessions} sessions, {memories} memories, {todos} todos ({restoredSecrets} API keys restored, {remappedAttachments} attachment paths remapped).";
        return string.IsNullOrWhiteSpace(warningDetail) ? baseMsg : $"{baseMsg}\n⚠️ {warningDetail}";
    }

    public static string MaintRestoreSuccessToast => AppLocalization.T(
        "备份已还原并立即生效（无需重启）",
        "Backup restored and reloaded live");
    public static string MaintRestoreUnreadableKeysWarning(string items) => AppLocalization.IsZh
        ? $"以下密钥来自其他设备/系统账号的本机 DPAPI，无法解密并已清空，请重新填写：{items}"
        : $"These API keys were encrypted with another PC/user's DPAPI and were cleared (please re-enter): {items}";
}
