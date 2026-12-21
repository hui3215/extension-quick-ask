using System.Globalization;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    public const string DefaultSystemPromptZh =
        "你是一个高效、准确、表达简洁的 AI 助手。请优先使用清晰的 Markdown 结构化回复，需要展示图片时直接使用标准 Markdown 图片语法输出。";

    public const string DefaultSystemPromptEn =
        "You are an accurate, efficient, and concise AI assistant. Prefer clear structured Markdown responses, and output images using standard Markdown image syntax when displaying visuals.";

    public static string DefaultSystemPrompt => AppLocalization.T(DefaultSystemPromptZh, DefaultSystemPromptEn);

    public static bool IsBuiltInDefaultSystemPrompt(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return string.Equals(trimmed, DefaultSystemPromptZh, StringComparison.Ordinal) ||
               string.Equals(trimmed, DefaultSystemPromptEn, StringComparison.Ordinal);
    }

    // Built-in slash prompt templates (both zh-CN & en-US defaults tracked for smart projection)
    public sealed record BuiltInTemplateLocaleSpec(
        string Id,
        string Command,
        string TitleZh,
        string TitleEn,
        string SubtitleZh,
        string SubtitleEn,
        string SystemPromptZh,
        string SystemPromptEn,
        bool AttachClipboard,
        int SortOrder)
    {
        public string Title => AppLocalization.T(TitleZh, TitleEn);

        public string Subtitle => AppLocalization.T(SubtitleZh, SubtitleEn);

        public string SystemPrompt => AppLocalization.T(SystemPromptZh, SystemPromptEn);
    }

    public static readonly IReadOnlyList<BuiltInTemplateLocaleSpec> BuiltInTemplates =
    [
        new(
            Id: "builtin.tr",
            Command: "/tr",
            TitleZh: "中英互译与润色",
            TitleEn: "Translate & Polish",
            SubtitleZh: "自然地道翻译，保留术语与原有 Markdown 结构",
            SubtitleEn: "Natural, idiomatic translation preserving technical terms and Markdown structure",
            SystemPromptZh: "你是一名专业技术与商务翻译专家。自动识别输入语言进行自然地道的中英互译，保留专业术语与原有 Markdown 结构，只输出高质量译文与必要注解。",
            SystemPromptEn: "You are a professional technical and business translator. Automatically detect the input language and produce a natural, idiomatic translation (into English by default, or into the target language requested by the user), preserving technical terminology and original Markdown structure. Output only the polished translation and essential notes.",
            AttachClipboard: false,
            SortOrder: 10),
        new(
            Id: "builtin.fix",
            Command: "/fix",
            TitleZh: "排查报错与修复代码",
            TitleEn: "Debug & Fix Code",
            SubtitleZh: "定位根因并给出最小化、可直接运行的修复代码",
            SubtitleEn: "Identify the root cause and provide minimal, runnable fix code",
            SystemPromptZh: "你是一名资深全栈与系统排障工程师。请直接定位错误根因，给出简洁解释与可直接运行的修复代码，避免冗余客套。",
            SystemPromptEn: "You are a senior full-stack and systems troubleshooting engineer. Identify the root cause directly, give a concise explanation, and provide minimal, ready-to-run fix code without unnecessary filler.",
            AttachClipboard: false,
            SortOrder: 20),
        new(
            Id: "builtin.sum",
            Command: "/sum",
            TitleZh: "结构化要点总结",
            TitleEn: "Structured Summary",
            SubtitleZh: "结论先行，分层要点提炼核心信息与行动项",
            SubtitleEn: "Bottom-line-up-front summary with key takeaways and action items",
            SystemPromptZh: "请用结论先行、清晰分层要点的方式提炼核心信息，必要时补充对比表格与下一步行动建议。",
            SystemPromptEn: "Summarize the content bottom-line-up-front using clear hierarchical bullet points. Include comparison tables and concrete next-step action items when helpful.",
            AttachClipboard: false,
            SortOrder: 30),
        new(
            Id: "builtin.code",
            Command: "/code",
            TitleZh: "编写高质量代码",
            TitleEn: "Write Quality Code",
            SubtitleZh: "提供可直接运行的精简实现与边界说明",
            SubtitleEn: "Provide clean, runnable implementations with edge-case notes",
            SystemPromptZh: "你是一名资深软件架构师。请提供准确、可直接运行的代码实现、关键边界条件说明与最佳实践，保持精炼。",
            SystemPromptEn: "You are a senior software architect. Provide accurate, ready-to-run code implementations along with key edge cases and best practices, keeping the response concise.",
            AttachClipboard: false,
            SortOrder: 40),
        new(
            Id: "builtin.explain",
            Command: "/explain",
            TitleZh: "清晰拆解原理",
            TitleEn: "Explain Clearly",
            SubtitleZh: "由浅入深解释概念、机制与常见误区",
            SubtitleEn: "Explain concepts, underlying mechanisms, and common pitfalls step by step",
            SystemPromptZh: "请由浅入深、结构清晰地解释核心原理与底层机制，结合简短示例说明常见误区。",
            SystemPromptEn: "Explain the core concepts and underlying mechanisms clearly from first principles to details, using brief examples to highlight common pitfalls.",
            AttachClipboard: false,
            SortOrder: 50),
        new(
            Id: "builtin.clip",
            Command: "/clip",
            TitleZh: "结合剪贴板内容提问",
            TitleEn: "Ask with Clipboard",
            SubtitleZh: "自动附加当前剪贴板文本或截图一起分析",
            SubtitleEn: "Automatically attach current clipboard text or screenshots for analysis",
            SystemPromptZh: string.Empty,
            SystemPromptEn: string.Empty,
            AttachClipboard: true,
            SortOrder: 60),
    ];

    public static BuiltInTemplateLocaleSpec? FindBuiltInTemplateSpec(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        foreach (var spec in BuiltInTemplates)
        {
            if (string.Equals(spec.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return spec;
            }
        }

        return null;
    }

    // ContextWindowBuilder & ChatTaskManager system prompts
    public const string OmittedImagePlaceholderZh = "[历史图片已省略以节省上下文]";
    public const string OmittedImagePlaceholderEn = "[Earlier image omitted to save context]";

    public static string OmittedImagePlaceholder => AppLocalization.T(OmittedImagePlaceholderZh, OmittedImagePlaceholderEn);

    public static string ContextHistorySummaryHeader => AppLocalization.T(
        "【历史对话前情摘要（供延续上下文参考）】",
        "[Previous Conversation Summary (for context continuity)]");

    public static string BuildContinuationUserPrompt(string tailSnippet) => AppLocalization.IsZh
        ? $"请从你刚才中断的位置紧接着继续输出剩余内容，不要重复已经输出过的文字，也不要加开场白。中断处末尾片段：\n```\n{tailSnippet}\n```"
        : $"Continue seamlessly from the exact point where you stopped. Do not repeat text already generated and do not add any preamble. Ending snippet where output stopped:\n```\n{tailSnippet}\n```";

    public static string MemoryInjectionBlockHeader => AppLocalization.T(
        "【用户长期记忆（仅在相关时自然参考，勿生硬复述；用户当前明确指令优先级高于历史记忆）】",
        "[User Long-Term Memory (reference naturally only when relevant; do not repeat verbatim; the user's explicit current instructions override stored memories)]");

    public static string ImageOutputSystemHint => AppLocalization.T(
        "【图片渲染】支持正文直接渲染图片：展示真实图片直链时直接输出 `![简短描述](图片直链URL)`（支持 http/https、`data:image`、本地路径或 `<img src=\"...\" width=\"像素\" />`），勿用普通链接替代、勿编造地址，勿额外用 ```markdown 包裹。",
        "[Images] Render real URLs inline via `![alt](url)` (http/https, `data:image`, path, or `<img width=\"px\"/>`). Never fake URLs or wrap in ```markdown.");

    public static string ContextSummarySystemPrompt => AppLocalization.T(
        "你是一名精准的对话上下文压缩助手。请将对话提炼为 200~300 字的结构化中文摘要，必须保留关键结论、已确认约束、代码/接口名与未解决待办，不要添加任何客套话。",
        "You are a precise conversation context compression assistant. Distill the conversation into a structured English summary of ~150–250 words, preserving key conclusions, confirmed constraints, code/API identifiers, and unresolved action items without filler.");

    public static string ContextSummaryUserPrompt(string transcript) => AppLocalization.IsZh
        ? $"请压缩以下对话历史：\n\n{transcript}"
        : $"Compress the following conversation history:\n\n{transcript}";

    public static string MemoryExtractSystemPrompt => AppLocalization.T(
        """
        你是一名精准的长期记忆提炼助手。请从用户对话中提炼值得跨会话长期记住的稳定信息（如个人偏好、背景、项目与技术栈、长期约束或关键事实）。
        严格要求：
        1. 只输出合法的 JSON 数组，不要输出任何额外说明或代码块以外的文字。
        2. 每个元素包含字段：title（8~20字简短主题）、content（20~120字精炼事实/偏好）、category（仅限 preference / profile / project / rule / fact 之一）、keywords（逗号分隔的2~5个中英文检索关键词）。
        3. 忽略一次性琐碎问答；若无值得长期记住的信息，返回空数组 []。最多提炼 5 条。
        """,
        """
        You are a precise long-term memory extraction assistant. Extract durable information from the conversation worth remembering across future sessions (personal preferences, background, projects & tech stack, standing constraints, or key facts).
        Strict requirements:
        1. Output ONLY a valid JSON array with no extra explanation outside the JSON.
        2. Each element must include: title (concise 3–10 word topic), content (concise 1–2 sentence fact/preference), category (one of: preference / profile / project / rule / fact), keywords (2–5 comma-separated search keywords).
        3. Ignore one-off trivia. Return [] if nothing is worth remembering long-term. Maximum 5 items.
        """);

    public static string MemoryExtractUserPrompt(string transcript) => AppLocalization.IsZh
        ? $"请从以下对话中提炼长期记忆：\n\n{transcript}"
        : $"Extract long-term memories from the following conversation:\n\n{transcript}";

    public static string TodoExtractSystemPrompt(string todayText) => AppLocalization.IsZh
        ? $"""
          你是一名精准的行动项与待办（Todo）提取助手。今天日期是 {todayText}。
          请从对话中提取具体、可执行的下一步待办事项。
          严格要求：
          1. 只输出合法的 JSON 数组，不要输出任何额外解释。
          2. 每个元素包含字段：title（清晰动宾短语，不超过60字）、notes（可选简短上下文说明）、priority（low / medium / high / urgent 之一）、category（可选短标签如 工作/学习/代码，不带#）、due（可选截止日期 yyyy-MM-dd 或 yyyy-MM-dd HH:mm，无明确时间则留空字符串）。
          3. 若无明确可执行行动项，返回空数组 []。最多提取 8 条。
          """
        : $"""
          You are a precise action-item and Todo extraction assistant. Today's date is {todayText}.
          Extract concrete, actionable next-step todos from the conversation.
          Strict requirements:
          1. Output ONLY a valid JSON array with no extra explanation.
          2. Each element must include: title (clear verb-object phrase, <= 80 chars), notes (optional brief context), priority (one of: low / medium / high / urgent), category (optional short tag without #, e.g. Work/Study/Code), due (optional deadline yyyy-MM-dd or yyyy-MM-dd HH:mm, or empty string if unspecified).
          3. Return [] if there are no concrete actionable items. Maximum 8 items.
          """;

    public static string TodoExtractUserPrompt(string transcript) => AppLocalization.IsZh
        ? $"请从以下对话中提取 Todo 待办事项：\n\n{transcript}"
        : $"Extract Todo action items from the following conversation:\n\n{transcript}";

    public static string TodoBreakdownPromptIntro => AppLocalization.T(
        "请帮我拆解以下待办任务，并给出可直接执行的分步清单（使用 `- [ ]` Markdown Checklist 格式）、预估耗时与关键风险提示：",
        "Please break down the following task into an actionable step-by-step checklist (using `- [ ]` Markdown checklist syntax), including estimated effort and key risks:");

    public static string TodoDailyPlanHeader(string nowText) => AppLocalization.IsZh
        ? $"当前时间：{nowText}。"
        : $"Current time: {nowText}.";

    public static string TodoDailyPlanIntro => AppLocalization.T(
        "请基于以下未完成待办，结合紧急程度、截止日期与执行依赖，为我规划今天的执行优先级与推荐时间块安排（结论先行，给出清晰的 Top 3 聚焦任务和可执行顺序）：",
        "Based on the open tasks below, factor in priority, deadlines, and dependencies to plan today's execution order and recommended time blocks (lead with a clear Top 3 focus list and actionable sequence):");

    public static string TranscriptUserLabel => AppLocalization.T("用户", "User");
    public static string TranscriptAssistantLabel => AppLocalization.T("助手", "Assistant");
    public static string TranscriptSummaryLabel => AppLocalization.T("前情摘要", "Summary");
    public static string PromptAnalyzeAttachmentDefault => AppLocalization.T("请分析以下附件内容：", "Please analyze the attached content:");
    public static string PromptAttachedImagesPrefix => AppLocalization.T("[已附带图片]", "[Attached Images]");
    public static string PromptAttachedFilePrefix => AppLocalization.T("附件文件", "Attached File");
    public static string ListSeparator => AppLocalization.T("、", ", ");

    public static string FormatWeekday(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Monday => AppLocalization.T("周一", "Mon"),
        DayOfWeek.Tuesday => AppLocalization.T("周二", "Tue"),
        DayOfWeek.Wednesday => AppLocalization.T("周三", "Wed"),
        DayOfWeek.Thursday => AppLocalization.T("周四", "Thu"),
        DayOfWeek.Friday => AppLocalization.T("周五", "Fri"),
        DayOfWeek.Saturday => AppLocalization.T("周六", "Sat"),
        _ => AppLocalization.T("周日", "Sun"),
    };

    public static string FormatMonthShort(int month) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{month}月")
        : month switch
        {
            1 => "Jan",
            2 => "Feb",
            3 => "Mar",
            4 => "Apr",
            5 => "May",
            6 => "Jun",
            7 => "Jul",
            8 => "Aug",
            9 => "Sep",
            10 => "Oct",
            11 => "Nov",
            12 => "Dec",
            _ => string.Create(CultureInfo.InvariantCulture, $"M{month}"),
        };

    public static string FormatMonthDay(int month, int day) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{month}月{day}日")
        : string.Create(CultureInfo.InvariantCulture, $"{FormatMonthShort(month)} {day}");
}
