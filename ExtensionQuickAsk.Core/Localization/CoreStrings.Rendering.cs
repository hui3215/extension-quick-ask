using System.Globalization;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    // Fluent CodeBlockCardBuilder & FluentCardBuilder
    public static string CodeBlockExpandAll(int hiddenLines, int totalLines) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"展开其余 {hiddenLines} 行（共 {totalLines} 行）")
        : string.Create(CultureInfo.InvariantCulture, $"Show remaining {hiddenLines} lines ({totalLines} total)");

    public static string CodeBlockCollapseAction => AppLocalization.T("收起代码", "Collapse");

    public static string CodeBlockOpenImageAction => AppLocalization.T("查看原图", "Open Image");

    public static string CodeBlockImageTabUnavailable(string altText) => AppLocalization.IsZh
        ? $"图片标签：{altText}（等待加载或本地图片不可用）"
        : $"Image tab: {altText} (loading or local image unavailable)";

    public static string CodeBlockCopyTooltip => AppLocalization.T("复制代码块内容", "Copy code block");

    public static string CodeBlockLineCountSuffix(int lines) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{lines} 行")
        : (lines == 1 ? "1 line" : string.Create(CultureInfo.InvariantCulture, $"{lines} lines"));

    public static string CodeBlockLanguageOnly(string langLabel, bool isAutoDetected) => isAutoDetected
        ? (AppLocalization.IsZh ? $"{langLabel} (自动)" : $"{langLabel} (Auto)")
        : langLabel;

    // SafeLinkPolicy
    public static string LinkBlockedSchemeReason(string scheme) => AppLocalization.IsZh
        ? $"已拦截不允许的协议：{scheme}"
        : $"Blocked disallowed URI scheme: {scheme}";

    public static string LinkBlockedRelativeReason => AppLocalization.T(
        "已拦截相对路径链接",
        "Blocked relative link target");

    public static string LinkBlockedMalformedReason => AppLocalization.T(
        "已拦截格式无效或含非法字符的链接",
        "Blocked malformed link or invalid characters");

    public static string LinkBlockedTooLongReason(int maxLength) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"已拦截超长链接（超过 {maxLength} 字符）")
        : string.Create(CultureInfo.InvariantCulture, $"Blocked oversized link (exceeds {maxLength} chars)");

    // RenderCorpusRepository categories & titles
    public static string RenderCorpusCategoryProse => AppLocalization.T("正文与版式", "Prose & Layout");
    public static string RenderCorpusCategoryLists => AppLocalization.T("列表与任务", "Lists & Tasks");
    public static string RenderCorpusCategoryTables => AppLocalization.T("表格排版", "Tables");
    public static string RenderCorpusCategoryCode => AppLocalization.T("代码块与高亮", "Code Blocks");
    public static string RenderCorpusCategoryMath => AppLocalization.T("数学公式", "Math Formulas");
    public static string RenderCorpusCategorySecurity => AppLocalization.T("链接安全", "Link Security");
    public static string RenderCorpusCategoryMermaid => AppLocalization.T("Mermaid 图表", "Mermaid Diagrams");
    public static string RenderCorpusCategoryMermaidLenient => AppLocalization.T("Mermaid 宽松修复", "Mermaid Lenient");
    public static string RenderCorpusCategoryMermaidConfig => AppLocalization.T("Mermaid 配置白名单", "Mermaid Config Whitelist");
    public static string RenderCorpusCategoryInteractive => AppLocalization.T("思考与引用", "Reasoning & Citations");
    public static string RenderCorpusCategoryCustom => AppLocalization.T("自定义样本", "Custom Samples");

    public static string RenderCorpusSampleTitle(string sampleId) => sampleId switch
    {
        "01-prose-chatgpt-layout" => AppLocalization.T("01 · ChatGPT 版式与中文正文", "01 · ChatGPT Prose & CJK Layout"),
        "02-lists-and-tasks" => AppLocalization.T("02 · 多级列表与任务清单", "02 · Nested Lists & Task Lists"),
        "03-tables" => AppLocalization.T("03 · 横线表格与超宽降级", "03 · Horizontal Tables & Wide Fallback"),
        "04-code-blocks" => AppLocalization.T("04 · Fluent 代码块与语法配色", "04 · Fluent Code Cards & Syntax Colors"),
        "05-math-formulas" => AppLocalization.T("05 · 公式分隔符与 Unicode / LaTeX", "05 · Math Delimiters & Unicode / LaTeX"),
        "06-links-security" => AppLocalization.T("06 · 安全链接白名单与协议拦截", "06 · Safe Link Whitelist & Protocol Blocking"),
        "07-mermaid-core-diagrams" => AppLocalization.T("07 · Mermaid 核心图族 + ZenUML", "07 · Mermaid Core Families + ZenUML"),
        "08-mermaid-lenient-broken" => AppLocalization.T("08 · Mermaid 宽松模式报错样本", "08 · Mermaid Lenient Repair Samples"),
        "09-mermaid-config-whitelist" => AppLocalization.T("09 · Mermaid 配置指令白名单", "09 · Mermaid Config Directive Whitelist"),
        "10-reasoning-and-citations" => AppLocalization.T("10 · 思考过程与联网引用来源", "10 · Reasoning Trace & Web Citations"),
        "11-vitepress-code-blocks" => AppLocalization.T("11 · VitePress Mac 原生代码块与代码组", "11 · VitePress Mac Native Code Blocks & Groups"),
        _ => sampleId,
    };

    public static string RenderCorpusSampleDesc(string sampleId) => sampleId switch
    {
        "01-prose-chatgpt-layout" => AppLocalization.T("标题、段间距、中英文软换行、HTML 标签降级与嵌套引用", "Headings, spacing, CJK/Latin soft breaks, HTML downgrade & nested quotes"),
        "02-lists-and-tasks" => AppLocalization.T("三级嵌套列表、多位数序号、任务复选框与列表内代码块", "3-level nested lists, multi-digit ordered lists, tasks & fenced code"),
        "03-tables" => AppLocalization.T("左中右对齐、单元格内换行与 9 列超宽表边界", "Column alignments, inline cell breaks & 9-column wide table threshold"),
        "04-code-blocks" => AppLocalization.T("C#/TS/Diff/自动检测/纯文本/36行长代码折叠与模板隔离", "C#/TS/Diff/auto-detect/plaintext/36-line collapse & template isolation"),
        "05-math-formulas" => AppLocalization.T("\\( \\) 与 \\[ \\] 统一、行内 Unicode 转换与块级复杂公式", "\\( \\) / \\[ \\] normalization, inline Unicode math & block LaTeX"),
        "06-links-security" => AppLocalization.T("校验 http/https/mailto，拦截 javascript/file/data/编码绕过", "Validates http/https/mailto; blocks javascript/file/data/encoded bypasses"),
        "07-mermaid-core-diagrams" => AppLocalization.T("flowchart、sequence、class、state、ER、pie、gitGraph、zenuml", "flowchart, sequence, class, state, ER, pie, gitGraph & zenuml"),
        "08-mermaid-lenient-broken" => AppLocalization.T("覆盖 L1–L11 高频 LLM 语法错误样本", "LLM-common syntax errors covering lenient repair rules L1–L11"),
        "09-mermaid-config-whitelist" => AppLocalization.T("frontmatter YAML 与 %%{init}%% 白名单过滤验证", "Frontmatter YAML & %%{init}%% whitelist filtering validation"),
        "10-reasoning-and-citations" => AppLocalization.T("深度思考文本与 [1]/[1][2]/【3】/[^2] 引用标注", "Reasoning trace and [1]/[1][2]/【3】/[^2] citation markers"),
        "11-vitepress-code-blocks" => AppLocalization.T("纯原生 Adaptive Card Mac 红黄绿三点、默认行号/:no-line-numbers、直接划选、行高亮/聚焦淡化/Diff/警告错误、标题栏与多标签代码组", "Pure-native Adaptive Card Mac traffic lights, line numbers/:no-line-numbers, direct text selection, highlight/focus/diff/warning/error, titled headers & tabbed code groups"),
        _ => AppLocalization.T("来自本地自定义目录的 Markdown 样本", "Custom Markdown sample loaded from local folder"),
    };

    // CmdPal M0 Capability Probes
    public static string ProbeHeaderTitle => AppLocalization.T("M0 · Command Palette 宿主能力实测", "M0 · Command Palette Host Capability Probes");
    public static string ProbeSurfaceTitle => AppLocalization.T("探针 1 · 卡片表面层级对比（default vs emphasis）", "Probe 1 · Card Surface Comparison (default vs emphasis)");
    public static string ProbeEscapingTitle => AppLocalization.T("探针 2 · TextBlock 与 RichTextBlock Markdown 转义", "Probe 2 · TextBlock vs RichTextBlock Markdown Escaping");
    public static string ProbeColorsTitle => AppLocalization.T("探针 3 · 7 种语义色 × isSubtle × highlight（行内代码与代码高亮）", "Probe 3 · All 7 Semantic Colors × isSubtle × highlight");
    public static string ProbeInteractiveTitle => AppLocalization.T("探针 4 · ToggleVisibility / Container.selectAction / Submit 原地刷新", "Probe 4 · ToggleVisibility / Container.selectAction / In-Place Submit Refresh");
    public static string ProbeLayoutTitle => AppLocalization.T("探针 5 · 引用块 4px 竖线与 ChatGPT 横线表格 vs Table 1.5", "Probe 5 · Blockquote 4px Bar & Borderless Table vs Table 1.5");
    public static string ProbeMediaTitle => AppLocalization.T("探针 6 · Action.Submit iconUrl 与卡片内 file:// 本地图片", "Probe 6 · Action.Submit iconUrl & Local file:// Image in Adaptive Card");
    public static string ProbeCodeFeaturesTitle => AppLocalization.T("探针 7 · 代码卡片双列行号对齐与长代码折叠", "Probe 7 · Code Card Line Numbers Alignment & Long-Code Collapse");
    public static string ProbeSubmitCounterLabel(int count) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"原地刷新测试（已点击 {count} 次）")
        : string.Create(CultureInfo.InvariantCulture, $"In-place refresh test (clicked {count}x)");
    public static string ProbeToggleDetailsLabel => AppLocalization.T("切换折叠区域 (ToggleVisibility)", "Toggle Hidden Region (ToggleVisibility)");
    public static string ProbeToggleHiddenBody => AppLocalization.T("该区域通过 Adaptive Card 原生 Action.ToggleVisibility 展开，无需回调扩展进程。", "Expanded natively via Action.ToggleVisibility without round-tripping to the extension.");
    public static string ProbeContainerClickLabel => AppLocalization.T("点击整行容器测试 Container.selectAction", "Click entire container row to test Container.selectAction");

    // M2 Fluent Reasoning Panel (Spec 12.3)
    public static string ReasoningPanelThinkingTitle(double elapsedSec) => elapsedSec >= 0.5
        ? (AppLocalization.IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"思考中…  {elapsedSec:F0} 秒")
            : string.Create(CultureInfo.InvariantCulture, $"Thinking…  {elapsedSec:F0}s"))
        : AppLocalization.T("思考中…", "Thinking…");

    public static string ReasoningPanelDoneTitle(double elapsedSec) => elapsedSec >= 0.5
        ? (AppLocalization.IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"已思考 {elapsedSec:F0} 秒")
            : string.Create(CultureInfo.InvariantCulture, $"Thought for {elapsedSec:F0}s"))
        : AppLocalization.T("思考过程", "Reasoning");

    public static string ReasoningPanelCharCount(int chars) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{chars:N0} 字")
        : string.Create(CultureInfo.InvariantCulture, $"{chars:N0} chars");

    public static string ReasoningPanelExpandAction => AppLocalization.T("展开", "Expand");
    public static string ReasoningPanelCollapseAction => AppLocalization.T("收起", "Collapse");
    public static string ReasoningPanelCopyAllAction => AppLocalization.T("复制全部思考内容", "Copy Full Reasoning");
    public static string ReasoningPanelTruncatedNotice(int shownChars, int totalChars) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"…（内容较长，仅展示末尾 {shownChars:N0} / {totalChars:N0} 字，点击下方按钮可复制完整内容）")
        : string.Create(CultureInfo.InvariantCulture, $"… (showing last {shownChars:N0} of {totalChars:N0} chars; use Copy button below for full text)");

    // M2 Citation Sources (Spec 12.4)
    public static string CitationSourcesHeading(int count) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"来源 · {count}")
        : string.Create(CultureInfo.InvariantCulture, $"Sources · {count}");

    public static string CitationSourcesMoreButton(int hiddenCount) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"更多 {hiddenCount} 个")
        : string.Create(CultureInfo.InvariantCulture, $"+{hiddenCount} more");

    public static string CitationFallbackMarkdownHeading(int count) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"**参考来源（{count}）**")
        : string.Create(CultureInfo.InvariantCulture, $"**Sources ({count})**");

    // M5–M8 Native Mermaid Engine (Spec §5 & §12.1)
    public static string MermaidLenientAutoRepairedNotice(int editCount, string lineList) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"已自动修复 {editCount} 处语法问题（行 {lineList}）")
        : string.Create(CultureInfo.InvariantCulture, $"Auto-repaired {editCount} syntax issue(s) (lines {lineList})");

    public static string MermaidRenderErrorTitle => AppLocalization.T(
        "Mermaid 图表渲染失败",
        "Mermaid Diagram Render Failed");

    public static string MermaidTextTooLarge(int actualChars, int maxChars) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"图表文本过长（{actualChars:N0} 字符，上限 {maxChars:N0}）")
        : string.Create(CultureInfo.InvariantCulture, $"Diagram source exceeds limit ({actualChars:N0} / {maxChars:N0} chars)");

    public static string MermaidUnsupportedOrInvalidHeader => AppLocalization.T(
        "无法识别的 Mermaid 图表类型或首行声明无效。",
        "Unrecognized Mermaid diagram type or invalid header declaration.");

    // Inline Follow-Up Composer
    public static string ComposerPlaceholder => AppLocalization.T(
        "继续追问…",
        "Ask a follow-up…");
    public static string ComposerSendTitle => AppLocalization.T("发送", "Send");
    public static string ComposerSendTooltip => AppLocalization.T("发送追问（Enter）", "Send follow-up (Enter)");
    public static string ComposerThinkingTitle => AppLocalization.T("思考", "Think");
    public static string ComposerThinkingLabelForLocale(bool isZh) => isZh ? "思考" : "Think";
    public static string ComposerThinkingOnTooltip => AppLocalization.T(
        "深度思考：已开启（点击关闭）",
        "Deep thinking: On (click to turn off)");
    public static string ComposerThinkingOffTooltip => AppLocalization.T(
        "深度思考：已关闭（点击开启）",
        "Deep thinking: Off (click to turn on)");
    public static string ComposerThinkingAlwaysOnTooltip => AppLocalization.T(
        "当前模型默认始终开启深度思考",
        "Deep thinking is always enabled on this model");

    // Layout-safe PlainTextContent live streaming strings
    public static string StreamingWaitingPlainText => AppLocalization.T(
        "⏳ 正在连接模型，等待首字输出…",
        "⏳ Connecting to model, waiting for first token…");

    public static string StreamingReasoningCollapsedPlainText => AppLocalization.T(
        "💭 思考过程已收起（生成完成后可展开查看）",
        "💭 Reasoning collapsed (expandable once finished)");
}
