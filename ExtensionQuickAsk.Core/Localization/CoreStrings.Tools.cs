using System.Globalization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    // Tool groups
    public static string ToolGroupDisplayName(string? groupId) => groupId?.Trim().ToLowerInvariant() switch
    {
        AiToolGroupIds.Web => AppLocalization.T("联网与网页工具", "Web & Webpage Tools"),
        AiToolGroupIds.Todo => AppLocalization.T("Todo 待办工具", "Todo Tools"),
        _ => AppLocalization.T("其他工具", "Other Tools"),
    };

    // Tool option labels
    public static string WebSearchTimeRangeLabel(string? range) => range?.Trim().ToLowerInvariant() switch
    {
        "day" => AppLocalization.T("最近一天", "Past day"),
        "week" => AppLocalization.T("最近一周", "Past week"),
        "month" => AppLocalization.T("最近一月", "Past month"),
        "year" => AppLocalization.T("最近一年", "Past year"),
        _ => AppLocalization.T("不限时间", "Any time"),
    };

    public static string TodoFilterLabel(string? filter) => filter?.Trim().ToLowerInvariant() switch
    {
        "today_overdue" => AppLocalization.T("今日与逾期", "Today & Overdue"),
        "high" => AppLocalization.T("高优先级", "High Priority"),
        "in_progress" => AppLocalization.T("进行中", "In Progress"),
        "completed" => AppLocalization.T("已完成", "Completed"),
        "all" => AppLocalization.T("全部待办", "All Todos"),
        _ => AppLocalization.T("未完成", "Open"),
    };

    // Web Search Engine Metadata
    public static string WebSearchEngineDisplayName(string engineId) => engineId switch
    {
        WebSearchEngineIds.Auto => AppLocalization.T("自动（免 Key · Bing RSS 优先，DuckDuckGo 回退）", "Auto (No Key · Bing RSS first, DuckDuckGo fallback)"),
        WebSearchEngineIds.Bing => AppLocalization.T("Bing RSS（免 Key）", "Bing RSS (No Key)"),
        WebSearchEngineIds.DuckDuckGo => AppLocalization.T("DuckDuckGo HTML（免 Key）", "DuckDuckGo HTML (No Key)"),
        WebSearchEngineIds.Tavily => "Tavily Search API",
        WebSearchEngineIds.Brave => "Brave Search API",
        WebSearchEngineIds.Serper => "Serper (Google Search API)",
        WebSearchEngineIds.Bocha => AppLocalization.T("博查 Bocha AI Search", "Bocha AI Search"),
        WebSearchEngineIds.SearXng => AppLocalization.T("自建 SearXNG 实例", "Self-Hosted SearXNG"),
        _ => AppLocalization.T("自动（免 Key · Bing RSS 优先，DuckDuckGo 回退）", "Auto (No Key · Bing RSS first, DuckDuckGo fallback)"),
    };

    public static string WebSearchEngineShortName(string engineId) => engineId switch
    {
        WebSearchEngineIds.Auto => AppLocalization.T("自动 (Bing/DDG)", "Auto (Bing/DDG)"),
        WebSearchEngineIds.Bing => "Bing RSS",
        WebSearchEngineIds.DuckDuckGo => "DuckDuckGo",
        WebSearchEngineIds.Tavily => "Tavily",
        WebSearchEngineIds.Brave => "Brave",
        WebSearchEngineIds.Serper => "Serper",
        WebSearchEngineIds.Bocha => AppLocalization.T("博查 Bocha", "Bocha"),
        WebSearchEngineIds.SearXng => "SearXNG",
        _ => AppLocalization.T("自动 (Bing/DDG)", "Auto (Bing/DDG)"),
    };

    public static string WebSearchEngineSubtitle(string engineId) => engineId switch
    {
        WebSearchEngineIds.Auto => AppLocalization.T(
            "零配置开箱即用 · 优先 Bing RSS，失败或空结果时自动回退 DuckDuckGo",
            "Zero-config out of the box · Tries Bing RSS first, falls back to DuckDuckGo"),
        WebSearchEngineIds.Bing => AppLocalization.T(
            "结构化 XML 搜索源 · 国内外直连较稳，无需密钥",
            "Structured XML search feed · Fast & reliable with no API key required"),
        WebSearchEngineIds.DuckDuckGo => AppLocalization.T(
            "注重隐私的免密钥搜索源（海外访问或配合代理效果更佳）",
            "Privacy-focused keyless search feed with freshness filters"),
        WebSearchEngineIds.Tavily => AppLocalization.T(
            "专为 LLM 打造的 AI 搜索 API · 每月 1000 次免费额度，含答案摘要",
            "LLM-optimized AI search API · 1,000 free monthly credits with answer summaries"),
        WebSearchEngineIds.Brave => AppLocalization.T(
            "独立索引的高速 REST JSON 搜索接口，支持时效过滤",
            "Independent-index fast REST JSON search API with freshness filtering"),
        WebSearchEngineIds.Serper => AppLocalization.T(
            "高速直出 Google 搜索结果与 Knowledge Graph / Answer Box",
            "Fast Google Search JSON API with Knowledge Graph and Answer Box"),
        WebSearchEngineIds.Bocha => AppLocalization.T(
            "中文与国内资讯检索表现优异 · 国内直连无需代理",
            "Chinese-optimized AI search API with rich snippets and source metadata"),
        WebSearchEngineIds.SearXng => AppLocalization.T(
            "开源自托管元搜索引擎 JSON API · 需填写实例 URL（密钥可选）",
            "Open-source self-hosted metasearch JSON API · Requires instance URL (optional key)"),
        _ => string.Empty,
    };

    public static string WebSearchEngineDescription(string engineId) => engineId switch
    {
        WebSearchEngineIds.Auto => AppLocalization.T(
            "推荐默认模式，无需申请任何 API Key。自动复用全局 HTTP 代理设置；优先查询 Bing RSS，若网络异常或无命中自动回退至 DuckDuckGo HTML。",
            "Recommended default with no API key required. Automatically reuses global HTTP proxy settings; queries Bing RSS first and falls back to DuckDuckGo HTML if unavailable or empty."),
        WebSearchEngineIds.Bing => AppLocalization.T(
            "通过 Bing 官方 RSS 输出获取标题、链接、摘要与发布时间，无需 API Key，支持自定义端点地址（如反代镜像）。",
            "Fetches titles, URLs, snippets, and publish dates from Bing's official RSS feed. Requires no API key and supports custom endpoint mirrors."),
        WebSearchEngineIds.DuckDuckGo => AppLocalization.T(
            "通过 DuckDuckGo 轻量 HTML 端点获取搜索结果，无需 API Key，支持按天/周/月/年筛选时效。",
            "Fetches search results via DuckDuckGo's lightweight HTML endpoint with no API key required and day/week/month/year freshness filters."),
        WebSearchEngineIds.Tavily => AppLocalization.T(
            "面向 AI Agent 优化的高质量搜索接口，直接返回清洗后的正文片段与综合摘要，并支持按时间范围检索。API Key 通过 DPAPI 加密保存。",
            "High-signal search API built for AI agents, returning cleaned snippets, synthesized answers, and time-range filtering. API keys are encrypted locally with DPAPI."),
        WebSearchEngineIds.Brave => AppLocalization.T(
            "Brave 官方 Web Search API，具备独立网页索引与清晰的 freshness 时间过滤（天/周/月/年），延迟低且稳定。",
            "Official Brave Web Search API with an independent index, crisp freshness filtering (day/week/month/year), and low latency."),
        WebSearchEngineIds.Serper => AppLocalization.T(
            "低延迟 Google 搜索 JSON API，返回自然搜索结果及 Google 答案框/知识图谱摘要，注册即赠免费查询额度。",
            "Low-latency Google Search JSON API returning organic results plus Answer Box and Knowledge Graph data, with free starter credits."),
        WebSearchEngineIds.Bocha => AppLocalization.T(
            "专为 AI 场景优化的中文友好搜索 API，国内直连低延迟，返回完整网页摘要与站点来源，支持按时效筛选。",
            "AI-oriented search API with strong Chinese web coverage, returning full snippets, site sources, and freshness filters."),
        WebSearchEngineIds.SearXng => AppLocalization.T(
            "连接您本地或私有部署的 SearXNG 实例（需在实例 settings.yml 中启用 json 输出格式），数据完全可控；若实例开启了鉴权，可填写可选 Bearer Key。",
            "Connect to your local or private SearXNG instance (enable `json` output format in settings.yml) for full data control, with optional Bearer token authentication."),
        _ => string.Empty,
    };

    // AiToolRegistry metadata & config summaries
    public static string ToolDisplayName(string toolId) => toolId switch
    {
        WebSearchAiToolExecutor.WebSearchToolName => AppLocalization.T("联网搜索 · web_search", "Web Search · web_search"),
        WebSearchAiToolExecutor.FetchWebPageToolName => AppLocalization.T("网页正文读取 · fetch_webpage", "Fetch Webpage · fetch_webpage"),
        TodoAiToolExecutor.CreateTodoToolName => AppLocalization.T("创建待办 · create_todo", "Create Todo · create_todo"),
        TodoAiToolExecutor.SearchTodosToolName => AppLocalization.T("检索待办 · search_todos", "Search Todos · search_todos"),
        TodoAiToolExecutor.CompleteTodoToolName => AppLocalization.T("完成待办 · complete_todo", "Complete Todo · complete_todo"),
        TodoAiToolExecutor.UpdateTodoToolName => AppLocalization.T("修改待办 · update_todo", "Update Todo · update_todo"),
        _ => toolId,
    };

    public static string ToolShortName(string toolId) => toolId switch
    {
        WebSearchAiToolExecutor.WebSearchToolName => AppLocalization.T("联网搜索", "Web Search"),
        WebSearchAiToolExecutor.FetchWebPageToolName => AppLocalization.T("网页读取", "Fetch Webpage"),
        TodoAiToolExecutor.CreateTodoToolName => AppLocalization.T("创建待办", "Create Todo"),
        TodoAiToolExecutor.SearchTodosToolName => AppLocalization.T("检索待办", "Search Todos"),
        TodoAiToolExecutor.CompleteTodoToolName => AppLocalization.T("完成待办", "Complete Todo"),
        TodoAiToolExecutor.UpdateTodoToolName => AppLocalization.T("修改待办", "Update Todo"),
        _ => toolId,
    };

    public static string ToolSubtitle(string toolId) => toolId switch
    {
        WebSearchAiToolExecutor.WebSearchToolName => AppLocalization.T("检索互联网实时资讯、最新技术文档与公开事实", "Search live web info, latest docs, and public facts"),
        WebSearchAiToolExecutor.FetchWebPageToolName => AppLocalization.T("抓取并提取指定 http/https 网页的纯文本正文", "Fetch and extract clean text from an http/https webpage"),
        TodoAiToolExecutor.CreateTodoToolName => AppLocalization.T("在对话中直接创建本地待办事项与到期提醒", "Create local todos and desktop reminders directly during chat"),
        TodoAiToolExecutor.SearchTodosToolName => AppLocalization.T("查询、筛选与统计本地待办清单（只读）", "Query, filter, and summarize your local todo list (read-only)"),
        TodoAiToolExecutor.CompleteTodoToolName => AppLocalization.T("将指定待办标记为已完成或重新打开", "Mark a todo as completed or reopen it"),
        TodoAiToolExecutor.UpdateTodoToolName => AppLocalization.T("修改已有待办的标题、备注、优先级、状态与时间", "Update title, notes, priority, status, or dates of an existing todo"),
        _ => string.Empty,
    };

    public static string ToolDescription(string toolId) => toolId switch
    {
        WebSearchAiToolExecutor.WebSearchToolName => AppLocalization.T(
            "当问题涉及实时动态、最新框架版本、新闻事件或需要外部事实核查时，由 AI 自动发起互联网搜索，并返回标题、URL 与摘要列表。支持免 Key（Auto / Bing RSS / DuckDuckGo）及 Tavily / Brave / Serper / 博查 / 自建 SearXNG。",
            "Automatically searches the web when questions involve live updates, latest framework releases, news, or fact-checking, returning titles, URLs, and snippets. Supports keyless engines (Auto / Bing RSS / DuckDuckGo) and Tavily / Brave / Serper / Bocha / self-hosted SearXNG."),
        WebSearchAiToolExecutor.FetchWebPageToolName => AppLocalization.T(
            "适合在 web_search 返回候选链接后精读关键文档或文章正文，或读取用户贴出的具体链接。默认开启内网/本机 SSRF 安全拦截并限制单次提取字符上限。",
            "Ideal for reading full documentation or articles after web_search returns candidate URLs, or inspecting links shared by the user. Enforces private-network SSRF protection and character caps by default."),
        TodoAiToolExecutor.CreateTodoToolName => AppLocalization.T(
            "允许 AI 在自然对话中识别用户的任务安排，直接向本地 SQLite 待办清单写入新任务（支持标题、备注、优先级、分类、截止时间与桌面提醒）。",
            "Lets the AI recognize tasks in conversation and save them directly to your local SQLite todo list (title, notes, priority, category, due date, and desktop reminder)."),
        TodoAiToolExecutor.SearchTodosToolName => AppLocalization.T(
            "允许 AI 按关键词、状态、优先级或今日/逾期视图查询你的本地待办事项及汇总计数，不会修改任何待办数据。",
            "Lets the AI query your local todos and summary counts by keyword, status, priority, or today/overdue view without modifying any data."),
        TodoAiToolExecutor.CompleteTodoToolName => AppLocalization.T(
            "允许 AI 根据 todo_id 或标题关键词将本地待办勾选完成（或恢复未完成）。可在配置中关闭关键词模糊匹配以要求必须通过精确 todo_id 操作。",
            "Lets the AI mark local todos completed (or reopen them) by todo_id or title keyword. Disable fuzzy keyword matching in settings to require exact todo_id."),
        TodoAiToolExecutor.UpdateTodoToolName => AppLocalization.T(
            "允许 AI 更新本地已有待办的任意字段（标题、备注、优先级、状态、分类、截止/提醒时间）。可在配置中关闭模糊匹配以提高防误改安全性。",
            "Lets the AI update fields on an existing local todo (title, notes, priority, status, category, due/reminder time). Disable fuzzy matching for stricter edit safety."),
        _ => string.Empty,
    };

    public static string ToolSummaryWebSearch(string engine, int maxResults, string timeRange) => AppLocalization.IsZh
        ? $"引擎：{engine} · 返回 {maxResults} 条 · 时效：{timeRange}"
        : $"Engine: {engine} · Max {maxResults} · Range: {timeRange}";

    public static string ToolSummaryFetchWebPage(int maxChars, int timeoutSec, bool blockPrivate) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"上限 {maxChars:N0} 字 · 超时 {timeoutSec}s · {(blockPrivate ? "内网拦截已开启" : "内网拦截已关闭")}")
        : string.Create(CultureInfo.InvariantCulture, $"Max {maxChars:N0} chars · Timeout {timeoutSec}s · {(blockPrivate ? "SSRF guard on" : "SSRF guard off")}");

    public static string ToolSummaryCreateTodo(string priority, string? category, bool autoRemind)
    {
        var catPart = string.IsNullOrWhiteSpace(category)
            ? string.Empty
            : (AppLocalization.IsZh ? $" · 默认 #{category}" : $" · Default #{category}");
        var remPart = AppLocalization.IsZh
            ? (autoRemind ? " · 自动设提醒" : " · 不自动设提醒")
            : (autoRemind ? " · Auto-remind on" : " · Auto-remind off");
        return AppLocalization.IsZh
            ? $"默认优先级：{priority}{catPart}{remPart}"
            : $"Default priority: {priority}{catPart}{remPart}";
    }

    public static string ToolSummarySearchTodos(string filter, int limit) => AppLocalization.IsZh
        ? $"默认视图：{filter} · 上限 {limit} 条"
        : $"Default view: {filter} · Limit {limit}";

    public static string ToolSummaryTodoMatch(bool allowFuzzy) => allowFuzzy
        ? AppLocalization.T("支持 todo_id 与标题关键词模糊匹配", "Allows both todo_id and fuzzy title keyword matching")
        : AppLocalization.T("严格模式：仅允许通过精确 todo_id 操作", "Strict mode: exact todo_id required");

    // TodoAiToolExecutor schemas, hints & execution messages
    public static string TodoCreateToolDescription => AppLocalization.T(
        "创建一条新的本地待办事项（Todo）。当用户希望记录任务、添加待办、设置日程提醒时调用。",
        "Create a new local todo item. Call when the user wants to track a task, add a todo, or set a reminder.");
    public static string TodoCreateToolSchema => AppLocalization.T(
        """
        {
          "type": "object",
          "properties": {
            "title": { "type": "string", "description": "待办标题，简洁清晰（必填）" },
            "notes": { "type": "string", "description": "可选补充备注或 Markdown 步骤" },
            "priority": { "type": "string", "enum": ["low", "medium", "high", "urgent"], "description": "优先级，默认 medium" },
            "category": { "type": "string", "description": "可选分类标签（不含 #，例如 工作、学习、生活）" },
            "due": { "type": "string", "description": "可选截止日期时间，支持 yyyy-MM-dd、yyyy-MM-dd HH:mm、今天、明天 14:00 等" },
            "remind_at": { "type": "string", "description": "可选本地桌面提醒时间（yyyy-MM-dd HH:mm）；若 due 已带具体时刻且此处留空，会自动开启提醒" }
          },
          "required": ["title"]
        }
        """,
        """
        {
          "type": "object",
          "properties": {
            "title": { "type": "string", "description": "Concise, clear todo title (required)" },
            "notes": { "type": "string", "description": "Optional notes or Markdown checklist steps" },
            "priority": { "type": "string", "enum": ["low", "medium", "high", "urgent"], "description": "Priority level, defaults to medium" },
            "category": { "type": "string", "description": "Optional category tag without # (e.g. Work, Study, Personal)" },
            "due": { "type": "string", "description": "Optional due date/time, e.g. yyyy-MM-dd, yyyy-MM-dd HH:mm, today, tomorrow 14:00" },
            "remind_at": { "type": "string", "description": "Optional local desktop reminder time (yyyy-MM-dd HH:mm); auto-set if due includes a time" }
          },
          "required": ["title"]
        }
        """);

    public static string TodoCompleteToolDescription => AppLocalization.T(
        "将指定待办标记为已完成（或恢复为未完成）。可通过 todo_id 精确指定，或通过 query 按标题关键词匹配。",
        "Mark a todo item as completed (or reopen it). Specify exact todo_id or match by title keyword via query.");
    public static string TodoCompleteToolSchema => AppLocalization.T(
        """
        {
          "type": "object",
          "properties": {
            "todo_id": { "type": "string", "description": "待办事项 ID（优先使用，可先调用 search_todos 获取）" },
            "query": { "type": "string", "description": "当未知 todo_id 时，用于匹配待办标题的关键词" },
            "completed": { "type": "boolean", "description": "true 标记已完成（默认），false 恢复为未完成" }
          }
        }
        """,
        """
        {
          "type": "object",
          "properties": {
            "todo_id": { "type": "string", "description": "Todo item ID (preferred; call search_todos first if unknown)" },
            "query": { "type": "string", "description": "Title keyword to match when todo_id is unknown" },
            "completed": { "type": "boolean", "description": "true to mark completed (default), false to reopen" }
          }
        }
        """);

    public static string TodoSearchToolDescription => AppLocalization.T(
        "检索和列出本地待办事项（Todo）及统计汇总。支持按关键词与状态/优先级/今日逾期筛选。",
        "Search and list local todos with summary counts. Supports keyword search and status/priority/due filters.");
    public static string TodoSearchToolSchema => AppLocalization.T(
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "可选搜索关键词（匹配标题、备注与分类）" },
            "filter": { "type": "string", "enum": ["open", "today_overdue", "high", "in_progress", "completed", "all"], "description": "筛选视图，默认 open（所有未完成）" },
            "limit": { "type": "integer", "description": "最多返回条数（1~50，默认 20）" }
          }
        }
        """,
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Optional keyword matching title, notes, and category" },
            "filter": { "type": "string", "enum": ["open", "today_overdue", "high", "in_progress", "completed", "all"], "description": "Filter view, defaults to open" },
            "limit": { "type": "integer", "description": "Maximum results to return (1–50, default 20)" }
          }
        }
        """);

    public static string TodoUpdateToolDescription => AppLocalization.T(
        "修改已有待办事项的标题、备注、优先级、状态、分类、截止时间或提醒时间。",
        "Update an existing todo's title, notes, priority, status, category, due date, or reminder time.");
    public static string TodoUpdateToolSchema => AppLocalization.T(
        """
        {
          "type": "object",
          "properties": {
            "todo_id": { "type": "string", "description": "待办事项 ID（优先使用）" },
            "query": { "type": "string", "description": "未知 ID 时用于匹配待办标题的关键词" },
            "title": { "type": "string", "description": "新标题" },
            "notes": { "type": "string", "description": "新备注" },
            "priority": { "type": "string", "enum": ["low", "medium", "high", "urgent"], "description": "新优先级" },
            "status": { "type": "string", "enum": ["pending", "in_progress", "completed"], "description": "新状态" },
            "category": { "type": "string", "description": "新分类标签（不含 #）" },
            "due": { "type": "string", "description": "新截止时间（yyyy-MM-dd 或 yyyy-MM-dd HH:mm，传空字符串清除）" },
            "remind_at": { "type": "string", "description": "新提醒时间（yyyy-MM-dd HH:mm，传空字符串清除）" }
          }
        }
        """,
        """
        {
          "type": "object",
          "properties": {
            "todo_id": { "type": "string", "description": "Todo item ID (preferred)" },
            "query": { "type": "string", "description": "Title keyword to match when todo_id is unknown" },
            "title": { "type": "string", "description": "New title" },
            "notes": { "type": "string", "description": "New notes" },
            "priority": { "type": "string", "enum": ["low", "medium", "high", "urgent"], "description": "New priority" },
            "status": { "type": "string", "enum": ["pending", "in_progress", "completed"], "description": "New status" },
            "category": { "type": "string", "description": "New category tag (without #)" },
            "due": { "type": "string", "description": "New due date/time (yyyy-MM-dd or yyyy-MM-dd HH:mm; empty string to clear)" },
            "remind_at": { "type": "string", "description": "New reminder time (yyyy-MM-dd HH:mm; empty string to clear)" }
          }
        }
        """);

    public static string TodoToolSystemHint(DateTimeOffset now, string names)
    {
        var weekday = FormatWeekday(now.DayOfWeek);
        return AppLocalization.IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"【内置 Todo 待办工具（当前本地时间：{now:yyyy-MM-dd HH:mm} {weekday}）】\n当用户请求对应的待办操作时，请直接调用当前可用的 Todo 工具（{names}）执行真实操作，并基于工具返回的准确结果简洁回复用户；普通问答无需调用工具。")
            : string.Create(CultureInfo.InvariantCulture, $"[Built-in Todo Tools (Local time: {now:yyyy-MM-dd HH:mm} {weekday})]\nWhen the user asks to manage tasks or todos, directly invoke the enabled Todo tools ({names}) and reply concisely based on their real results. Do not call tools for ordinary Q&A.");
    }

    public static string TodoToolTag => AppLocalization.T("Todo 工具", "Todo Tool");
    public static string TodoToolUnknownJson(string? name) => AppLocalization.IsZh ? $"未知工具：{name}" : $"Unknown tool: {name}";
    public static string TodoToolUnknownNote(string? name) => AppLocalization.IsZh
        ? $"> **Todo 工具** · 忽略未知工具 `{name}`"
        : $"> **Todo Tool** · Ignored unknown tool `{name}`";
    public static string TodoToolMissingTitleJson => AppLocalization.T("缺少必填参数 title（待办标题不能为空）。", "Missing required parameter 'title' (todo title cannot be empty).");
    public static string TodoToolMissingTitleNote => AppLocalization.T("> **Todo 工具** · 创建失败：缺少待办标题", "> **Todo Tool** · Failed to create: missing title");
    public static string TodoToolReminderSetBadge(string badge) => AppLocalization.IsZh ? $"{badge} · 已设提醒" : $"{badge} · Reminder set";
    public static string TodoToolCreatedNote(string title, string meta) => AppLocalization.IsZh
        ? $"> **Todo 工具** · 已创建待办：**{title}**（{meta}）"
        : $"> **Todo Tool** · Created todo: **{title}** ({meta})";
    public static string TodoToolStatusVerb(bool completed) => completed
        ? AppLocalization.T("已完成待办", "Completed todo")
        : AppLocalization.T("已恢复待办为未完成", "Reopened todo");
    public static string TodoToolCompletedNote(bool completed, string title) => AppLocalization.IsZh
        ? $"> **Todo 工具** · {TodoToolStatusVerb(completed)}：**{title}**"
        : $"> **Todo Tool** · {TodoToolStatusVerb(completed)}: **{title}**";
    public static string TodoToolSearchScope(string? query, string filter) => !string.IsNullOrWhiteSpace(query)
        ? (AppLocalization.IsZh ? $"关键词「{query}」" : $"query \"{query}\"")
        : TodoFilterLabel(filter);
    public static string TodoToolSearchedNote(string scope, int matched, int open, int dueToday, int overdue) => AppLocalization.IsZh
        ? $"> **Todo 工具** · 已检索待办（{scope}）：命中 {matched} 条（全局未完成 {open} · 今日到期 {dueToday} · 逾期 {overdue}）"
        : $"> **Todo Tool** · Searched todos ({scope}): {matched} matched ({open} open · {dueToday} due today · {overdue} overdue)";
    public static string TodoToolUpdatedNote(string title, string statusLabel, string priorityLabel) => AppLocalization.IsZh
        ? $"> **Todo 工具** · 已更新待办：**{title}**（{statusLabel} · {priorityLabel}）"
        : $"> **Todo Tool** · Updated todo: **{title}** ({statusLabel} · {priorityLabel})";
    public static string TodoToolNotFoundByIdJson(string id) => AppLocalization.IsZh ? $"未找到 ID 为 {id} 的待办事项。" : $"No todo found with ID '{id}'.";
    public static string TodoToolNotFoundByIdHint(string id) => AppLocalization.IsZh ? $"未找到待办 `{id}`" : $"Todo `{id}` not found";
    public static string TodoToolStrictModeJson => AppLocalization.T(
        "当前工具已开启严格匹配模式：请先调用 search_todos 获取准确 todo_id 后再执行此操作。",
        "Strict match mode is enabled: call search_todos first to obtain the exact todo_id before modifying.");
    public static string TodoToolStrictModeHint => AppLocalization.T("严格模式要求提供精确 todo_id", "Strict mode requires exact todo_id");
    public static string TodoToolMissingLocatorJson => AppLocalization.T("请提供 todo_id 或用于匹配待办标题的 query 参数。", "Provide either todo_id or a query keyword to locate the todo.");
    public static string TodoToolMissingLocatorHint => AppLocalization.T("缺少待办标识参数", "Missing todo_id or query");
    public static string TodoToolNotFoundByQueryJson(string query) => AppLocalization.IsZh ? $"未找到包含「{query}」的待办事项。" : $"No todo matching \"{query}\" was found.";
    public static string TodoToolNotFoundByQueryHint(string query) => AppLocalization.IsZh ? $"未找到匹配「{query}」的待办" : $"No todo matching \"{query}\"";
    public static string TodoToolAmbiguousJson(int count, string query) => AppLocalization.IsZh
        ? $"匹配到 {count} 条包含「{query}」的待办，请向用户确认或使用具体 todo_id 重新调用。"
        : $"Found {count} todos matching \"{query}\". Confirm with the user or retry with an exact todo_id.";
    public static string TodoToolAmbiguousHint(string query, int count) => AppLocalization.IsZh
        ? $"「{query}」命中 {count} 条候选待办，等待进一步确认"
        : $"\"{query}\" matched {count} candidates; confirmation needed";

    // WebSearchAiToolExecutor schemas, hints & execution messages
    public static string WebSearchToolDescription => AppLocalization.T(
        "通过互联网搜索引擎检索实时资讯、最新技术文档、新闻事件、版本发布或待核实的公开事实。返回标题、URL 与摘要列表。",
        "Search the live web for current events, latest technical docs, releases, or verifiable public facts. Returns titles, URLs, and snippets.");
    public static string WebSearchToolSchema => AppLocalization.T(
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "精准简洁的搜索关键词（建议使用中英文核心词或官方术语，必填）" },
            "max_results": { "type": "integer", "description": "返回结果条数（1~10，可选，默认使用全局设置）" },
            "time_range": { "type": "string", "enum": ["any", "day", "week", "month", "year"], "description": "可选时间范围筛选，查询近期或最新动态时使用" }
          },
          "required": ["query"]
        }
        """,
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Concise, focused search query (required)" },
            "max_results": { "type": "integer", "description": "Number of results to return (1–10, optional; defaults to global setting)" },
            "time_range": { "type": "string", "enum": ["any", "day", "week", "month", "year"], "description": "Optional freshness filter for recent updates" }
          },
          "required": ["query"]
        }
        """);

    public static string FetchWebPageToolDescription => AppLocalization.T(
        "抓取并提取指定 http/https 网页的纯文本正文内容。适合在 web_search 返回结果后需要深入了解某篇文档或文章细节，或用户提供了具体链接时调用。",
        "Fetch and extract readable plain text from a specific http/https webpage. Ideal after web_search returns candidate links or when the user shares a URL.");
    public static string FetchWebPageToolSchema => AppLocalization.T(
        """
        {
          "type": "object",
          "properties": {
            "url": { "type": "string", "description": "目标网页的完整 http:// 或 https:// 链接（必填）" },
            "max_chars": { "type": "integer", "description": "最多提取正文字符数（1000~15000，默认 8000）" }
          },
          "required": ["url"]
        }
        """,
        """
        {
          "type": "object",
          "properties": {
            "url": { "type": "string", "description": "Full http:// or https:// URL of the target webpage (required)" },
            "max_chars": { "type": "integer", "description": "Maximum characters to extract (1000–15000, default 8000)" }
          },
          "required": ["url"]
        }
        """);

    public static string WebSearchToolSystemHint(DateTimeOffset now, bool forceWebSearch, bool hasSearch, bool hasFetch)
    {
        var weekday = FormatWeekday(now.DayOfWeek);
        if (AppLocalization.IsZh)
        {
            string directive;
            if (hasSearch && hasFetch)
            {
                directive = forceWebSearch
                    ? "用户已显式要求本轮联网查证（/web）。请优先调用 `web_search` 检索最新公开资料；若摘要不足以得出准确结论，可继续调用 `fetch_webpage` 精读关键网页正文。最终回复必须基于检索事实，并在正文中以 Markdown 链接 `[标题](URL)` 标注参考来源。"
                    : "当用户询问实时动态、最新软件/框架版本、近期新闻、价格天气、具体官方 API 文档或需要核实的外部公开事实时，请主动调用 `web_search` 检索；如需深入阅读某条结果的正文，可继续调用 `fetch_webpage`。基于检索内容作答时请以 Markdown 链接 `[标题](URL)` 标注参考来源；对于通用概念、算法推演或纯代码重构等已知问题无需调用联网工具。";
            }
            else if (hasSearch)
            {
                directive = forceWebSearch
                    ? "用户已显式要求本轮联网查证（/web）。请优先调用 `web_search` 检索最新公开资料，并基于检索事实作答，在正文中以 Markdown 链接 `[标题](URL)` 标注参考来源。"
                    : "当用户询问实时动态、最新软件/框架版本、近期新闻、价格天气或需要核实的外部公开事实时，请主动调用 `web_search` 检索，并基于检索内容以 Markdown 链接 `[标题](URL)` 标注参考来源；已知通用问题无需调用工具。";
            }
            else
            {
                directive = "当用户提供具体 http/https 链接并希望阅读、总结或分析该网页内容时，请调用 `fetch_webpage` 提取网页正文后作答，并标注来源链接。";
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"【内置联网搜索工具（当前本地时间：{now:yyyy-MM-dd HH:mm} {weekday}）】\n{directive}\n若用户需要查看图片且检索/网页提取结果包含真实图片直链（例如 `[页面图片直链]`），请务必用 `![简短描述](图片直链URL)` 直接展示图片，而非仅输出普通文本链接。");
        }

        string enDirective;
        if (hasSearch && hasFetch)
        {
            enDirective = forceWebSearch
                ? "The user explicitly requested live web verification (/web) for this turn. Call `web_search` first to gather up-to-date public sources, and call `fetch_webpage` when snippets are insufficient. Ground your answer in retrieved facts and cite sources inline as Markdown links `[Title](URL)`."
                : "Call `web_search` proactively when the user asks about live updates, latest software/framework versions, recent news, prices/weather, official API docs, or verifiable public facts; call `fetch_webpage` to read key pages in full. Cite sources inline as `[Title](URL)`. Skip web tools for timeless concepts or pure refactoring.";
        }
        else if (hasSearch)
        {
            enDirective = forceWebSearch
                ? "The user explicitly requested live web verification (/web). Call `web_search` first, ground your reply in retrieved facts, and cite sources inline as `[Title](URL)`."
                : "Call `web_search` proactively for live updates, recent news, versions, or verifiable public facts, citing sources inline as `[Title](URL)`. Skip web tools for general timeless questions.";
        }
        else
        {
            enDirective = "When the user provides a specific http/https URL to read, summarize, or analyze, call `fetch_webpage` to extract the page text and cite the source link.";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"[Built-in Web Search Tools (Local time: {now:yyyy-MM-dd HH:mm} {weekday})]\n{enDirective}\nWhen the user wants to view images and search/page results include real direct image URLs (such as `[Page Image URLs]`), render them directly with `![short alt](direct-image-url)` instead of plain links.");
    }

    public static string WebSearchRunningQuery(string shortQuery) => AppLocalization.IsZh
        ? $"正在联网搜索「{shortQuery}」…"
        : $"Searching the web for \"{shortQuery}\"…";
    public static string WebSearchRunningGeneric => AppLocalization.T("正在执行联网搜索…", "Searching the web…");
    public static string WebFetchRunningHost(string host) => AppLocalization.IsZh
        ? $"正在读取网页 {host}…"
        : $"Reading webpage {host}…";
    public static string WebFetchRunningGeneric => AppLocalization.T("正在读取网页正文…", "Reading webpage…");
    public static string ToolRunningGeneric(string? name) => AppLocalization.IsZh
        ? $"正在执行工具 {name}…"
        : $"Running tool {name}…";

    public static string WebToolUnknownJson(string? name) => AppLocalization.IsZh ? $"未知联网工具：{name}" : $"Unknown web tool: {name}";
    public static string WebToolUnknownNote(string? name) => AppLocalization.IsZh
        ? $"> **联网工具** · 忽略未知工具 `{name}`"
        : $"> **Web Tool** · Ignored unknown tool `{name}`";
    public static string WebSearchMissingQueryJson => AppLocalization.T("缺少必填参数 query（搜索关键词不能为空）。", "Missing required parameter 'query' (search query cannot be empty).");
    public static string WebSearchMissingQueryNote => AppLocalization.T("> **联网搜索** · 调用失败：缺少搜索关键词", "> **Web Search** · Failed: missing search query");
    public static string WebSearchGenericFailure => AppLocalization.T("联网搜索失败。", "Web search failed.");
    public static string WebSearchFailedNote(string engine, string query, string? error) => AppLocalization.IsZh
        ? $"> **联网搜索**（{engine}）· 「{query}」失败：{error}"
        : $"> **Web Search** ({engine}) · \"{query}\" failed: {error}";
    public static string WebSearchSuccessNote(string engine, string query, int count, string elapsedSuffix) => AppLocalization.IsZh
        ? (count > 0
            ? $"> **联网搜索**（{engine}）· 「{query}」命中 {count} 条结果{elapsedSuffix}"
            : $"> **联网搜索**（{engine}）· 「{query}」未检索到相关结果{elapsedSuffix}")
        : (count > 0
            ? $"> **Web Search** ({engine}) · \"{query}\" returned {count} {(count == 1 ? "result" : "results")}{elapsedSuffix}"
            : $"> **Web Search** ({engine}) · No results for \"{query}\"{elapsedSuffix}");

    public static string WebFetchInvalidUrlJson => AppLocalization.T("参数 url 无效，请提供完整的 http:// 或 https:// 网页链接。", "Invalid 'url' parameter; provide a full http:// or https:// URL.");
    public static string WebFetchInvalidUrlNote(string? rawUrl) => AppLocalization.IsZh
        ? $"> **网页读取** · 无效链接 `{rawUrl}`"
        : $"> **Fetch Webpage** · Invalid URL `{rawUrl}`";
    public static string WebFetchGenericFailure => AppLocalization.T("网页正文抓取失败。", "Failed to fetch webpage content.");
    public static string WebFetchFailedNote(string host, string? error) => AppLocalization.IsZh
        ? $"> **网页读取** · 抓取 `{host}` 失败：{error}"
        : $"> **Fetch Webpage** · Failed to fetch `{host}`: {error}";
    public static string WebFetchSuccessNote(string safeTitle, string url, int charCount) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"> **网页读取** · 已提取 [{safeTitle}]({url})（{charCount:N0} 字）")
        : string.Create(CultureInfo.InvariantCulture, $"> **Fetch Webpage** · Extracted [{safeTitle}]({url}) ({charCount:N0} chars)");

    // Multi-round tool budget wrap-up & synthesis recovery prompts
    public static string ToolRoundLimitFinalSystemHint => AppLocalization.T(
        "【工具调用轮次已达上限】当前轮次已禁止继续调用任何工具。请立即基于前面已收集到的搜索、网页与工具结果，直接整理并输出完整、清晰的最终回答（若有部分网页抓取失败或超时，简要说明即可）。严禁再发起工具调用，严禁输出任何原始工具调用标记（如 DSML/XML 标签）。",
        "[Tool Call Limit Reached] Further tool calls are disabled for this turn. Immediately synthesize a complete, clear final answer directly from the search, webpage, and tool results already gathered above (briefly noting any pages that failed or timed out). Do NOT invoke any more tools or output raw tool-call markup (such as DSML/XML tags).");

    public static string ToolRoundLimitToolResultNotice(int maxRounds) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"已达到本轮最大工具调用轮次上限（{maxRounds}/{maxRounds}），后续禁止再调用任何工具。请直接基于以上已收集的资料输出最终回答。")
        : string.Create(CultureInfo.InvariantCulture, $"Maximum tool-call rounds reached ({maxRounds}/{maxRounds}). No further tool calls are permitted. Deliver your final answer directly based on the gathered results above.");

    public static string ToolSynthesisRecoveryUserSuffix(string toolDossier) => AppLocalization.IsZh
        ? $"【本轮已收集的工具与联网检索资料】\n以下是前序步骤已完成的搜索、网页正文提取与工具执行结果（部分失败或超时项已如实保留）。请直接基于这些资料完整回答上述问题，并用 Markdown 链接标注参考来源；本轮不要调用任何工具，也不要输出任何工具调用标记。\n\n{toolDossier}"
        : $"[Collected Tool & Web Research Results]\nBelow are the search results, extracted webpage contents, and tool outputs gathered in earlier steps (including any failed or timed-out items). Answer the user's question directly and thoroughly using these results, citing sources as Markdown links. Do NOT invoke any tools or emit any tool-call markup.\n\n{toolDossier}";

    public static string ToolSynthesisDossierCallHeader(int index, string toolName, string argsPreview) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"### 工具结果 {index}：`{toolName}`（参数：{argsPreview}）")
        : string.Create(CultureInfo.InvariantCulture, $"### Tool Result {index}: `{toolName}` (args: {argsPreview})");

    public static string ToolSynthesisDossierTruncated => AppLocalization.T("[已截断]", "[Truncated]");
}
