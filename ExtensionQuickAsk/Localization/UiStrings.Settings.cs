using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // GlobalSettingsManager
    public static string SettingLanguageLabel => AppLocalization.T("界面语言 / Language", "Language / 界面语言");
    public static string SettingLanguageDesc => AppLocalization.T(
        "切换扩展的界面语言、内置指令模板、AI 工具说明与系统提示词；修改后立即生效，无需重启 Command Palette",
        "Switch extension UI language, built-in prompt templates, AI tool descriptions, and default system prompts. Takes effect immediately without restarting Command Palette.");
    public static string SettingLanguageAuto => AppLocalization.T("跟随系统（自动） / Auto", "Auto (Follow System)");
    public static string SettingLanguageZh => "简体中文 (zh-CN)";
    public static string SettingLanguageEn => "English (en-US)";

    public static string SettingDefaultProviderLabel => AppLocalization.T("默认 AI 服务商", "Default AI Provider");
    public static string SettingDefaultProviderDesc => AppLocalization.T(
        "快速提问和新建会话默认使用的平台（支持内置与已启用的自定义服务商；API Key 请在「模型与 API 配置」中安全配置）",
        "Default platform for Quick Ask and new sessions (supports built-in and enabled custom providers; configure API keys securely in 'AI Models & API Config')");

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

    public static string SettingProxyLabel => AppLocalization.T("HTTP 代理地址（可选）", "HTTP Proxy URL (Optional)");
    public static string SettingProxyDesc => AppLocalization.T(
        "如需通过代理访问海外 AI 服务，填写例如 http://127.0.0.1:7890；留空则使用系统网络",
        "Optional proxy URL (e.g. http://127.0.0.1:7890) for routing AI requests; leave empty to use system network");

    public static string SettingMaxContextTurnsLabel => AppLocalization.T("上下文携带最大轮数", "Max Context Turns");
    public static string SettingMaxContextTurnsDesc => AppLocalization.T(
        "发送给模型时仅携带最近 K 轮有效对话，控制 Token 消耗（默认 10 轮）",
        "Send only the most recent K turns to the model to control token usage (default 10)");

    public static string SettingMaxRenderedTurnsLabel => AppLocalization.T("对话页默认渲染最近轮数", "Max Rendered Turns");
    public static string SettingMaxRenderedTurnsDesc => AppLocalization.T(
        "打开长会话时仅渲染最近 N 轮 Markdown 保证毫秒级响应，更多历史通过分页查看（默认 8 轮）",
        "Render only the most recent N turns on open for fast responsiveness; browse older turns in History (default 8)");

    public static string SettingStreamThrottleLabel => AppLocalization.T("流式刷新节流间隔（毫秒）", "Streaming Refresh Interval (ms)");
    public static string SettingStreamThrottleDesc => AppLocalization.T(
        "合并高频 SSE Token 刷新以防止界面抖动（推荐 80 ~ 150，默认 100）",
        "Coalesce frequent SSE token updates to prevent UI flicker (recommended 80–150, default 100)");

    public static string SettingNotifModeLabel => AppLocalization.T("后台桌面通知策略", "Background Desktop Notifications");
    public static string SettingNotifModeDesc => AppLocalization.T(
        "关闭命令面板后，控制后台任务完成或异常时是否弹出 Windows 桌面通知（选择静音即关闭所有后台通知）",
        "Control Windows toast notifications when background tasks finish or fail while Command Palette is closed");
    public static string SettingNotifAll => AppLocalization.T("完成与异常均通知", "Notify on completion & errors");
    public static string SettingNotifErrorsOnly => AppLocalization.T("仅请求异常时通知", "Errors only");
    public static string SettingNotifMuted => AppLocalization.T("静音/关闭所有后台通知", "Muted (disable all)");

    public static string SettingSilentNotifLabel => AppLocalization.T("桌面通知静音弹出", "Silent Desktop Notifications");
    public static string SettingSilentNotifDesc => AppLocalization.T(
        "仅显示视觉通知卡片，不播放 Windows 提示音",
        "Show visual toast cards without playing the Windows notification sound");

    public static string SettingHideAfterCopyLabel => AppLocalization.T("复制回复/代码块后自动隐藏面板", "Auto-Hide Palette After Copy");
    public static string SettingHideAfterCopyDesc => AppLocalization.T(
        "按 Ctrl+Shift+C / Ctrl+Shift+K 复制后自动隐藏面板回到原窗口，同时保留当前会话现场",
        "Hide Command Palette after copying with Ctrl+Shift+C / Ctrl+Shift+K while preserving the active session");

    public static string SettingCollapseReasoningLabel => AppLocalization.T("推理模型回复完成后自动折叠思考链", "Auto-Collapse Reasoning When Done");
    public static string SettingCollapseReasoningDesc => AppLocalization.T(
        "正文开始输出或完成后自动将思考过程折叠为单行摘要，按 Ctrl+Shift+T 可随时展开/收起",
        "Collapse reasoning traces into a single-line summary once content streams or finishes (toggle anytime with Ctrl+Shift+T)");

    public static string SettingAutoScrollLabel => AppLocalization.T("流式回复时自动滚动到底部", "Auto-Scroll During Streaming");
    public static string SettingAutoScrollDesc => AppLocalization.T(
        "AI 流式输出时自动跟随最新内容；若手动向上滚动阅读前文则自动暂停跟随，滚回底部或发起新追问后恢复",
        "Follow new content automatically during streaming; pauses if you scroll up manually and resumes at the bottom or on next turn");

    public static string SettingMermaidModeLabel => AppLocalization.T("Mermaid 图表渲染隐私策略", "Mermaid Diagram Rendering Privacy");
    public static string SettingMermaidModeDesc => AppLocalization.T(
        "默认仅使用本地离线渲染，绝不将图表源码外发；若选择在线模式，图表源码将发送给第三方公网服务，且不受 Fluent 主题、宽松模式与配置白名单控制",
        "Defaults to offline local rendering so diagram source never leaves your PC. Online modes send diagram source to third-party servers and do not apply Fluent theming, lenient repair, or config whitelisting.");
    public static string SettingMermaidLocalOnly => AppLocalization.T("仅本地离线渲染（推荐 · 零外发）", "Local Offline Only (Recommended · Private)");
    public static string SettingMermaidLocalFallback => AppLocalization.T("本地优先，失败时允许在线回退（外发第三方）", "Local First, Online Fallback (Sends to 3rd Party)");
    public static string SettingMermaidOnlineOnly => AppLocalization.T("仅在线渲染（kroki.io / mermaid.ink · 外发第三方）", "Online Only (kroki.io / mermaid.ink · 3rd Party)");
    public static string SettingMermaidOff => AppLocalization.T("关闭图表渲染（仅保留源码块）", "Off (Keep Code Blocks Only)");

    public static string SettingRemoteImagesLabel => AppLocalization.T("允许自动加载 AI 输出中的远程图片", "Auto-Load Remote Images in Responses");
    public static string SettingRemoteImagesDesc => AppLocalization.T(
        "开启后自动拉取并本地缓存 Markdown 中的 http(s):// 图片；关闭后不再向第三方图片服务器发起外网请求",
        "Automatically fetch and cache remote http(s):// Markdown images locally; disable to block outbound image requests");

    public static string SettingMemoryEnableLabel => AppLocalization.T("启用 AI 长期记忆（Memory）", "Enable Long-Term Memory");
    public static string SettingMemoryEnableDesc => AppLocalization.T(
        "在对话中自动召回常驻与相关的本地长期记忆并按预算注入上下文（零额外网络请求）",
        "Automatically recall pinned and relevant local long-term memories into chat context (zero extra network requests)");

    public static string SettingMemoryMaxItemsLabel => AppLocalization.T("单次对话最大注入记忆条数", "Max Injected Memories per Turn");
    public static string SettingMemoryMaxItemsDesc => AppLocalization.T(
        "控制每次请求最多注入的长期记忆条目数（1 ~ 30，默认 8）",
        "Maximum number of long-term memories injected per request (1–30, default 8)");

    public static string SettingMemoryMaxCharsLabel => AppLocalization.T("单次对话最大注入记忆字符数", "Max Injected Memory Characters");
    public static string SettingMemoryMaxCharsDesc => AppLocalization.T(
        "控制每次注入记忆的字符预算上限，防止挤占上下文窗口（200 ~ 6000，默认 1200）",
        "Character budget cap for injected memories to preserve context window (200–6000, default 1200)");

    public static string SettingTodoRemindersLabel => AppLocalization.T("启用待办事项（Todo）到期桌面提醒", "Enable Todo Due Reminders");
    public static string SettingTodoRemindersDesc => AppLocalization.T(
        "后台每分钟扫描设定了提醒时间的未完成待办，到期时弹出 Windows 原生通知（遵守静音策略）",
        "Scan open todos with reminders every minute and show Windows toast alerts when due (respects mute policy)");

    public static string SettingTodoToolsLabel => AppLocalization.T("在 AI 对话中启用 Todo 工具调用（Function Calling）", "Enable Todo Function Calling in Chat");
    public static string SettingTodoToolsDesc => AppLocalization.T(
        "全局允许 AI 调用本地待办工具（单个工具的独立开关与默认参数可在「模型与 API 配置 → AI 工具管理」中细调）",
        "Allow AI to invoke local Todo tools during chat (configure individual tools in 'AI Models & API Config → AI Tools')");

    public static string SettingWebSearchToolsLabel => AppLocalization.T("在 AI 对话中启用联网搜索工具（web_search / fetch_webpage）", "Enable Web Search Tools in Chat");
    public static string SettingWebSearchToolsDesc => AppLocalization.T(
        "全局允许 AI 联网检索并精读网页正文（单个工具开关、搜索引擎与抓取参数可在「模型与 API 配置 → AI 工具管理」中细调）",
        "Allow AI to search the web and read webpages (configure individual tools & search engines in 'AI Models & API Config → AI Tools')");

    public static string SettingWebSearchEngineLabel => AppLocalization.T("默认联网搜索引擎", "Default Web Search Engine");
    public static string SettingWebSearchEngineDesc => AppLocalization.T(
        "默认免 Key 开箱即用；Tavily / Brave / Serper / 博查 / SearXNG 请在「模型与 API 配置 → 联网搜索引擎配置」中安全设置密钥或地址",
        "Keyless engines work out of the box; configure API keys or URLs for Tavily / Brave / Serper / Bocha / SearXNG in 'AI Models & API Config → Web Search Engine Config'");

    public static string SettingWebSearchEngineChoice(string engineId) => engineId switch
    {
        Core.Models.WebSearchEngineIds.Auto => AppLocalization.T("自动（免 Key · Bing RSS 优先，DuckDuckGo 回退）", "Auto (No Key · Bing RSS first, DuckDuckGo fallback)"),
        Core.Models.WebSearchEngineIds.Bing => AppLocalization.T("Bing RSS（免 Key）", "Bing RSS (No Key)"),
        Core.Models.WebSearchEngineIds.DuckDuckGo => AppLocalization.T("DuckDuckGo HTML（免 Key）", "DuckDuckGo HTML (No Key)"),
        Core.Models.WebSearchEngineIds.Tavily => AppLocalization.T("Tavily Search API（需配 Key）", "Tavily Search API (API Key required)"),
        Core.Models.WebSearchEngineIds.Brave => AppLocalization.T("Brave Search API（需配 Key）", "Brave Search API (API Key required)"),
        Core.Models.WebSearchEngineIds.Serper => AppLocalization.T("Serper / Google Search API（需配 Key）", "Serper / Google Search API (API Key required)"),
        Core.Models.WebSearchEngineIds.Bocha => AppLocalization.T("博查 Bocha AI Search（中文友好 · 需配 Key）", "Bocha AI Search (Chinese-friendly · API Key required)"),
        Core.Models.WebSearchEngineIds.SearXng => AppLocalization.T("自建 SearXNG 实例（需配 URL）", "Self-Hosted SearXNG (Instance URL required)"),
        _ => engineId,
    };

    public static string SettingWebSearchMaxResultsLabel => AppLocalization.T("单次联网搜索默认返回条数", "Default Web Search Max Results");
    public static string SettingWebSearchMaxResultsDesc => AppLocalization.T(
        "控制 web_search 工具默认返回给模型的搜索结果数量（1 ~ 10，默认 5）",
        "Number of search results returned by web_search by default (1–10, default 5)");

    public static string SettingShowEstimatedCostLabel => AppLocalization.T("在 Token 统计页显示参考费用估算", "Show Estimated Cost in Token Stats");
    public static string SettingShowEstimatedCostDesc => AppLocalization.T(
        "基于本地模型单价表在统计看板与报告中展示参考 USD 费用（本地纯计算，不产生外部请求）",
        "Display reference USD cost estimates from the local pricing table (computed locally, no network requests)");

    // Rendering module feature flags (Spec 12.6)
    public static string SettingRenderAdaptiveProseLabel => AppLocalization.T(
        "[渲染] 新版正文渲染（ChatGPT 版式 + 归一化）",
        "[Rendering] New Prose Renderer (ChatGPT Layout + Normalization)");
    public static string SettingRenderAdaptiveProseDesc => AppLocalization.T(
        "启用 Markdown 归一化（统一 \\( \\)/\\[ \\] 公式、HTML 标签降级、中文软换行拼接、行内公式 Unicode 转换）及新版正文排版；关闭则使用原有 MarkdownContent 渲染",
        "Enable Markdown normalization (\\( \\)/\\[ \\] math delimiters, HTML tag downgrade, CJK soft line joins, inline Unicode math) and new prose layout; disable to revert to legacy MarkdownContent.");

    public static string SettingRenderFluentCodeCardLabel => AppLocalization.T(
        "[渲染] Fluent 风格代码卡片",
        "[Rendering] Fluent Design Code Cards");
    public static string SettingRenderFluentCodeCardDesc => AppLocalization.T(
        "使用 Fluent Caption 顶栏、Visual Studio 2022 语义配色（去粗体）与长代码折叠展开；关闭则恢复原有代码卡片样式",
        "Use Fluent Caption header, Visual Studio 2022 semantic colors (non-bold keywords), and long-code collapse expander; disable for legacy code cards.");

    public static string SettingCodeBlockStyleLabel => AppLocalization.T(
        "[渲染] 代码块视觉风格",
        "[Rendering] Code Block Visual Style");
    public static string SettingCodeBlockStyleDesc => AppLocalization.T(
        "选择代码块呈现方式：VitePress Mac 风格（纯原生组件，红黄绿三点、行号竖线、代码组标签、高亮/聚焦/Diff 色带，直接鼠标划选）、Fluent 2 卡片或经典卡片",
        "Choose how code blocks render: VitePress Mac Style (pure-native elements with Mac traffic lights, line-number divider, code-group tabs, highlight/focus/diff bands & direct text selection), Fluent 2 Card, or Legacy Card.");
    public static string SettingCodeBlockStyleVitePress => AppLocalization.T(
        "VitePress Mac 风格（推荐 · 纯原生可选文本）",
        "VitePress Mac Style (Recommended · Pure Native)");
    public static string SettingCodeBlockStyleFluent => AppLocalization.T(
        "Fluent 2 卡片（原生文本卡片）",
        "Fluent 2 Card (Native Text Card)");
    public static string SettingCodeBlockStyleLegacy => AppLocalization.T(
        "经典卡片（Legacy）",
        "Legacy Card");

    public static string SettingShowCodeLineNumbersLabel => AppLocalization.T(
        "[渲染] 代码块默认显示行号",
        "[Rendering] Show Code Line Numbers by Default");
    public static string SettingShowCodeLineNumbersDesc => AppLocalization.T(
        "与 VitePress 一致默认显示行号与右侧竖线；单个代码块仍可通过 :no-line-numbers 或 :line-numbers[=起始行] 覆盖",
        "Matches VitePress defaults by showing line numbers and vertical divider; individual blocks can still override via :no-line-numbers or :line-numbers[=start].");

    public static string SettingRenderFluentReasoningLabel => AppLocalization.T(
        "[渲染] Fluent 折叠思考面板",
        "[Rendering] Fluent Collapsible Reasoning Panel");
    public static string SettingRenderFluentReasoningDesc => AppLocalization.T(
        "将推理模型的思考过程渲染为 Fluent Expander 风格卡片；关闭则恢复原有引用块摘要样式",
        "Render reasoning traces as a Fluent Expander card; disable to revert to the legacy blockquote summary.");

    public static string SettingRenderCitationPillsLabel => AppLocalization.T(
        "[渲染] 联网引用来源标签按钮",
        "[Rendering] Web Citation Source Pills");
    public static string SettingRenderCitationPillsDesc => AppLocalization.T(
        "将正文中的 [1] 引用标注转换为内联域名标签，并在文末显示来源按钮栏；关闭则使用普通 Markdown 来源列表",
        "Turn inline [1] references into domain pills and display a source action bar below replies; disable for a plain Markdown list.");

    public static string SettingRenderNativeMermaidLabel => AppLocalization.T(
        "[渲染] 原生 Direct2D Mermaid 引擎",
        "[Rendering] Native Direct2D Mermaid Engine");
    public static string SettingRenderNativeMermaidDesc => AppLocalization.T(
        "使用 100% 原生 Direct2D + DirectWrite Fluent 引擎离屏绘制全部 35 种 Mermaid 图表（零 WebView）；关闭则仅保留源码块或在线模式",
        "Render all 35 official Mermaid diagram types natively via Direct2D + DirectWrite with Fluent theming (zero WebView); disable to keep raw code blocks or online mode.");

    public static string SettingRenderMermaidLenientLabel => AppLocalization.T(
        "[渲染] Mermaid 宽松模式（自动修复常见语法错误）",
        "[Rendering] Mermaid Lenient Mode (Auto-Repair Syntax)");
    public static string SettingRenderMermaidLenientDesc => AppLocalization.T(
        "默认开启：仅在严格解析失败时介入，自动修复大模型常见的未加引号括号、全角符号、缺少 end 等错误；合法源码输出与官方完全一致",
        "Enabled by default: intervenes only when strict parsing fails to fix common LLM syntax errors (unquoted parens, fullwidth punctuation, missing end). Valid diagrams remain byte-identical.");

    public static string SettingRenderNativeMathLabel => AppLocalization.T(
        "[渲染] 原生块级数学公式渲染",
        "[Rendering] Native Block Math Rendering");
    public static string SettingRenderNativeMathDesc => AppLocalization.T(
        "使用 CSharpMath + Direct2D 在本地离屏排版 $$ 块级数学公式为高清 PNG；关闭则按原文显示公式源码",
        "Typeset $$ block math formulas locally into crisp HiDPI PNGs via CSharpMath + Direct2D; disable to show raw formula source.");

    // Developer Options (Spec 12.7)
    public static string SettingDevShowRenderDebuggerLabel => AppLocalization.T(
        "[开发者选项] 显示渲染调试台",
        "[Developer Options] Show Render Debugger");
    public static string SettingDevShowRenderDebuggerDesc => AppLocalization.T(
        "在顶层命令中显示「渲染调试台 · AI Chat」，用于逐项查看测试用例集、新旧对照、剪贴板实测与 Command Palette 能力探针（Debug 构建始终显示）",
        "Show 'Render Debugger · AI Chat' in top-level commands to inspect corpus fixtures, new-vs-legacy comparisons, clipboard rendering, and CmdPal capability probes (always visible in Debug builds).");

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
