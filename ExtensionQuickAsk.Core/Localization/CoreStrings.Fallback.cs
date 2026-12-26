namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    public static string FallbackActionOpenMemoriesTitle => AppLocalization.T("打开 AI 长期记忆库 · Memory", "Open AI Long-Term Memory");

    public static string FallbackActionSaveMemoryLabel => AppLocalization.T("记入长期记忆", "Save to Memory");

    public static string FallbackActionSaveMemoryClassicTitle(string shortContent) => AppLocalization.IsZh
        ? $"记入长期记忆：{shortContent}"
        : $"Save to Memory: {shortContent}";

    public static string FallbackActionOpenTodosTitle => AppLocalization.T("打开 AI 待办清单 · Todo", "Open AI Todo List");

    public static string FallbackActionNewTodoLabel => AppLocalization.T("新建待办", "New Todo");

    public static string FallbackActionNewTodoClassicTitle(string shortTitle) => AppLocalization.IsZh
        ? $"新建待办：{shortTitle}"
        : $"New Todo: {shortTitle}";

    public static string FallbackPrefixActionTitle(string singleLineQuery, string actionLabel) =>
        $"{singleLineQuery} — {actionLabel}";

    public static string FallbackAskLabel => AppLocalization.T("向 AI 提问", "Ask AI");

    public static string FallbackClipboardTag => AppLocalization.T("剪贴板", "Clipboard");

    public static string FallbackClipboardPrefix => AppLocalization.T("[剪贴板] ", "[Clipboard] ");

    public static string FallbackAnalyzeClipboard => AppLocalization.T("分析当前剪贴板内容", "Analyze current clipboard content");

    public static string FallbackAskPrefixTitle(string singleLineQuery, string? tagLabel) =>
        string.IsNullOrWhiteSpace(tagLabel)
            ? $"{singleLineQuery} — {FallbackAskLabel}"
            : $"{singleLineQuery} — [{tagLabel}] {FallbackAskLabel}";

    public static string FallbackAskWordBoundaryTitle(string prefix, string queryText) => AppLocalization.IsZh
        ? $"向 AI 提问：{prefix}{queryText}"
        : $"Ask AI: {prefix}{queryText}";

    public static string FallbackAskDefaultSubtitle(string providerShort, string model, string webHint) => AppLocalization.IsZh
        ? $"{providerShort} · {model}{webHint} · Enter 立即回答 · Ctrl+Enter 附带剪贴板"
        : $"{providerShort} · {model}{webHint} · Enter to ask · Ctrl+Enter with clipboard";

    public static string FallbackAskDemotedSubtitle(string providerShort, string model, string webHint) => AppLocalization.IsZh
        ? $"{providerShort} · {model}{webHint} · 选中回车可向 AI 提问"
        : $"{providerShort} · {model}{webHint} · Select to ask AI";
}
