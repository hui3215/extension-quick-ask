using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering.CodeBlocks;

public enum CodeBlockStyle
{
    VitePressMac = 0,
    Fluent = 1,
    Legacy = 2,
}

public enum CodeLineEffect
{
    None = 0,
    Highlighted = 1,
    Focused = 2,
    DiffAdd = 3,
    DiffRemove = 4,
    Warning = 5,
    Error = 6,
}

public sealed record CodeBlockFenceInfo(
    string RawInfoString,
    string NormalizedLanguage,
    string DisplayLangBadge,
    string? Title,
    bool? ShowLineNumbersOverride,
    int StartLineNumber,
    IReadOnlySet<int> HighlightedLines,
    bool IsMarkdownImageTab);

public sealed record CodeBlockLineModel(
    int DisplayLineNumber,
    string CleanText,
    CodeLineEffect Effect,
    IReadOnlyList<CodeHighlightToken> Tokens);

public sealed record ParsedCodeBlockDocument(
    CodeBlockFenceInfo Fence,
    string CleanCode,
    bool HasFocusedLines,
    IReadOnlyList<CodeBlockLineModel> Lines,
    string ResolvedLanguageId,
    string LanguageLabel,
    bool IsAutoDetected)
{
    public int LineCount => Lines.Count;

    public bool ResolveShowLineNumbers(bool defaultShowLineNumbers) =>
        Fence.ShowLineNumbersOverride ?? defaultShowLineNumbers;
}

public sealed record CodeGroupTabItem(
    string TabTitle,
    string IconKey,
    bool IsImageTab,
    string? ImageMarkdown,
    string? ImageUrl,
    string? ImageAltText,
    ParsedCodeBlockDocument? CodeBlock);
