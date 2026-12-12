using ExtensionQuickAsk.Core.Services.SyntaxHighlighting;

namespace ExtensionQuickAsk.Core.Services;

public enum CodeTokenKind
{
    Plain = 0,
    Keyword = 1,
    BuiltIn = 2,
    TypeName = 3,
    StringLiteral = 4,
    EscapeSequence = 5,
    Number = 6,
    Function = 7,
    Attribute = 8,
    Subst = 9,
    Comment = 10,
    DocTag = 11,
    Addition = 12,
    Deletion = 13,
}

public readonly record struct CodeHighlightToken(string Text, CodeTokenKind Kind);

public sealed record CodeHighlightResult(
    IReadOnlyList<CodeHighlightToken> Tokens,
    string ResolvedLanguageId,
    string LanguageLabel,
    bool IsAutoDetected);

public static class CodeSyntaxHighlighter
{
    public static string FormatLanguageLabel(string? language) =>
        SyntaxLanguageRegistry.FormatDisplayLabel(language, SyntaxLanguageRegistry.Resolve(language));

    public static IReadOnlyList<string> GetSupportedLanguageIds() =>
        SyntaxLanguageRegistry.GetRegisteredLanguageIds();

    public static IReadOnlyList<CodeHighlightToken> Tokenize(string? code, string? language) =>
        Highlight(code, language).Tokens;

    public static CodeHighlightResult Highlight(string? code, string? language)
    {
        if (string.IsNullOrEmpty(code))
        {
            var emptyLabel = FormatLanguageLabel(language);
            return new CodeHighlightResult([], string.Empty, emptyLabel, IsAutoDetected: false);
        }

        // Normalize CRLF -> LF and expand tabs to 4 ASCII spaces so WinUI RichTextBlock renders
        // consistent indentation while keeping mouse drag-selected text clean and runnable.
        var normalized = code
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\t", "    ", StringComparison.Ordinal);

        if (SyntaxLanguageRegistry.IsExplicitPlain(language))
        {
            return new CodeHighlightResult(
                [new CodeHighlightToken(normalized, CodeTokenKind.Plain)],
                ResolvedLanguageId: "plaintext",
                LanguageLabel: FormatLanguageLabel(language),
                IsAutoDetected: false);
        }

        var resolved = SyntaxLanguageRegistry.Resolve(language);
        var isAutoDetected = false;

        if (resolved is null && string.IsNullOrWhiteSpace(language))
        {
            resolved = SyntaxLanguageRegistry.DetectLanguage(normalized);
            isAutoDetected = resolved is not null;
        }

        if (resolved is null)
        {
            return new CodeHighlightResult(
                [new CodeHighlightToken(normalized, CodeTokenKind.Plain)],
                ResolvedLanguageId: "plaintext",
                LanguageLabel: FormatLanguageLabel(language),
                IsAutoDetected: false);
        }

        var run = SyntaxEngine.Highlight(normalized, resolved, SyntaxLanguageRegistry.Resolve, scoreOnly: false);
        var displayLabel = SyntaxLanguageRegistry.FormatDisplayLabel(isAutoDetected ? null : language, resolved);
        return new CodeHighlightResult(run.Tokens, resolved.Id, displayLabel, isAutoDetected);
    }
}
