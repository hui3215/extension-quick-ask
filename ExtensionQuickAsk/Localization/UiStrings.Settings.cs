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
        "默认仅使用本地离线 WebView2 渲染，绝不将图表源码发送到任何第三方公网服务器",
        "Defaults to offline local WebView2 rendering so diagram source is never sent to third-party servers");
    public static string SettingMermaidLocalOnly => AppLocalization.T("仅本地离线渲染（推荐 · 零外发）", "Local Offline Only (Recommended · Private)");
    public static string SettingMermaidLocalFallback => AppLocalization.T("本地优先，失败时允许在线回退", "Local First, Online Fallback");
    public static string SettingMermaidOnlineOnly => AppLocalization.T("仅在线渲染（kroki.io / mermaid.ink）", "Online Only (kroki.io / mermaid.ink)");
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

    public static string ProviderCustomSuffix(string name) => AppLocalization.IsZh
        ? $"{name}（自定义）"
        : $"{name} (Custom)";

    public static string ProviderSelectedSuffix(string name) => AppLocalization.IsZh
        ? $"{name}（当前已选）"
        : $"{name} (Selected)";
}
