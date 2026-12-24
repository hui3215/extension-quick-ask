using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Rendering;

namespace ExtensionQuickAsk.Core.Services;

public sealed record FluentCodeCardOptions(
    bool UseFluentDesign = false,
    string ContainerStyle = "emphasis",
    int CollapseThresholdLines = 0,
    bool ShowLineNumbers = false,
    string? CopyIconUrl = null)
{
    public static FluentCodeCardOptions Legacy { get; } = new(UseFluentDesign: false);

    public static FluentCodeCardOptions FluentDefault { get; } = new(
        UseFluentDesign: true,
        ContainerStyle: "emphasis",
        CollapseThresholdLines: 24,
        ShowLineNumbers: false,
        CopyIconUrl: null);
}

public sealed record AdaptiveCodeCardPayload(
    string TemplateJson,
    string DataJson,
    string LanguageLabel,
    int LineCount,
    int TokenCount,
    bool IsFluentDesign = false,
    bool IsCollapsible = false);

public static class CodeBlockCardBuilder
{
    public static AdaptiveCodeCardPayload Build(
        string code,
        string? language,
        int lineCount,
        FluentCodeCardOptions? options = null)
    {
        var opts = options ?? FluentCodeCardOptions.Legacy;
        return opts.UseFluentDesign
            ? BuildFluent(code, language, lineCount, opts)
            : BuildLegacy(code, language, lineCount);
    }

    private static AdaptiveCodeCardPayload BuildLegacy(string code, string? language, int lineCount)
    {
        var highlighted = CodeSyntaxHighlighter.Highlight(code, language);
        var tokens = highlighted.Tokens;
        var langLabel = highlighted.LanguageLabel;
        var effectiveLines = lineCount > 0 ? lineCount : (string.IsNullOrEmpty(code) ? 0 : code.Count(static c => c == '\n') + 1);
        var headerText = CoreStrings.CodeBlockHeader(langLabel, highlighted.IsAutoDetected, effectiveLines);

        var templateBuffer = new ArrayBufferWriter<byte>(Math.Max(512, tokens.Count * 96));
        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, code.Length + (tokens.Count * 16)));

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);

            // Legacy emphasis card with rounded corners and subtle card stroke border
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true);

            // Header bar: Language + line count on left, Copy submit button on right
            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteStartArray("columns");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "TextBlock");
            tw.WriteString("text", "${header}");
            tw.WriteString("size", "small");
            tw.WriteString("weight", "bolder");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteString("fontType", "monospace");
            tw.WriteBoolean("wrap", false);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "ActionSet");
            tw.WriteStartArray("actions");
            FluentCardBuilder.WriteSubmitAction(tw, CoreStrings.CodeBlockCopyButton, "copy");
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray(); // columns
            tw.WriteEndObject(); // ColumnSet

            // Syntax-highlighted monospace RichTextBlock (native WinUI selection enabled)
            WriteCodeRichTextBlock(tw, tokens, startIndex: 0, count: tokens.Count, separator: true, spacing: "small", useFluentPalette: false);

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        // All code text lives strictly in DataJson so `${...}` inside JS/Bash/PowerShell/C#
        // is never re-evaluated by AdaptiveCards.Templating.
        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("header", headerText);
            for (var i = 0; i < tokens.Count; i++)
            {
                dw.WriteString(string.Create(CultureInfo.InvariantCulture, $"t{i}"), tokens[i].Text);
            }

            dw.WriteEndObject();
        }

        return new AdaptiveCodeCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan),
            LanguageLabel: langLabel,
            LineCount: effectiveLines,
            TokenCount: tokens.Count,
            IsFluentDesign: false,
            IsCollapsible: false);
    }

    private static AdaptiveCodeCardPayload BuildFluent(
        string code,
        string? language,
        int lineCount,
        FluentCodeCardOptions options)
    {
        var highlighted = CodeSyntaxHighlighter.Highlight(code, language);
        var langLabel = highlighted.LanguageLabel;
        var effectiveLines = lineCount > 0 ? lineCount : (string.IsNullOrEmpty(code) ? 0 : code.Count(static c => c == '\n') + 1);
        var langCaption = CoreStrings.CodeBlockLanguageOnly(langLabel, highlighted.IsAutoDetected);
        var lineSuffix = CoreStrings.CodeBlockLineCountSuffix(effectiveLines);
        var headerCompat = CoreStrings.CodeBlockHeader(langLabel, highlighted.IsAutoDetected, effectiveLines);

        var shouldCollapse = options.CollapseThresholdLines > 0 && effectiveLines > options.CollapseThresholdLines;
        IReadOnlyList<CodeHighlightToken> headTokens;
        List<CodeHighlightToken> tailTokens;
        if (shouldCollapse)
        {
            (headTokens, tailTokens) = SplitTokensAtLine(highlighted.Tokens, options.CollapseThresholdLines);
            if (tailTokens.Count == 0)
            {
                shouldCollapse = false;
            }
        }
        else
        {
            headTokens = highlighted.Tokens;
            tailTokens = [];
        }

        var totalTokens = headTokens.Count + tailTokens.Count;
        var templateBuffer = new ArrayBufferWriter<byte>(Math.Max(768, totalTokens * 96));
        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(320, code.Length + (totalTokens * 16)));

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);

            var cardStyle = string.IsNullOrWhiteSpace(options.ContainerStyle) ? "emphasis" : options.ContainerStyle;
            FluentCardBuilder.WriteFluentContainerStart(
                tw,
                style: cardStyle,
                roundedCorners: true,
                showBorder: true,
                bleed: false);

            // Fluent 2 Caption header: regular weight, non-monospace sans, subtle secondary color, icon-ready Copy button
            FluentCardBuilder.WriteFluentCaptionHeader(
                tw,
                primaryExpr: "${lang}",
                secondaryExpr: "${lines}",
                writeActions: w => FluentCardBuilder.WriteSubmitAction(
                    w,
                    title: CoreStrings.CodeBlockCopyButton,
                    actionName: "copy",
                    tooltip: CoreStrings.CodeBlockCopyTooltip,
                    iconUrl: options.CopyIconUrl));

            if (options.ShowLineNumbers && effectiveLines > 0)
            {
                WriteCodeWithLineNumbers(
                    tw,
                    headTokens,
                    tokenStartIndex: 0,
                    lineNumbersExpr: "${lnHead}",
                    separator: true,
                    spacing: "small");
            }
            else
            {
                WriteCodeRichTextBlock(
                    tw,
                    headTokens,
                    startIndex: 0,
                    count: headTokens.Count,
                    separator: true,
                    spacing: "small",
                    useFluentPalette: true);
            }

            if (shouldCollapse)
            {
                // Hidden tail container toggled natively via Action.ToggleVisibility (Fluent Expander pattern)
                FluentCardBuilder.WriteFluentContainerStart(
                    tw,
                    style: string.Empty,
                    roundedCorners: false,
                    showBorder: false,
                    id: "code_tail",
                    isVisible: false,
                    spacing: "none");

                if (options.ShowLineNumbers)
                {
                    WriteCodeWithLineNumbers(
                        tw,
                        tailTokens,
                        tokenStartIndex: headTokens.Count,
                        lineNumbersExpr: "${lnTail}",
                        separator: false,
                        spacing: "none");
                }
                else
                {
                    WriteCodeRichTextBlock(
                        tw,
                        tailTokens,
                        startIndex: headTokens.Count,
                        count: tailTokens.Count,
                        separator: false,
                        spacing: "none",
                        useFluentPalette: true);
                }

                FluentCardBuilder.WriteFluentContainerEnd(tw);

                var hiddenLineCount = Math.Max(1, effectiveLines - options.CollapseThresholdLines);
                tw.WriteStartObject();
                tw.WriteString("type", "ActionSet");
                tw.WriteString("spacing", "small");
                tw.WriteStartArray("actions");
                FluentCardBuilder.WriteToggleVisibilityAction(
                    tw,
                    CoreStrings.CodeBlockExpandAll(hiddenLineCount, effectiveLines),
                    "code_tail");
                tw.WriteEndArray();
                tw.WriteEndObject();
            }

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        // All code text stays strictly inside DataJson to prevent AdaptiveCards templating injection
        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("header", headerCompat);
            dw.WriteString("lang", langCaption);
            dw.WriteString("lines", lineSuffix);

            if (options.ShowLineNumbers && effectiveLines > 0)
            {
                var headLineCount = shouldCollapse ? options.CollapseThresholdLines : effectiveLines;
                dw.WriteString("lnHead", BuildLineNumbersText(1, headLineCount));
                if (shouldCollapse)
                {
                    dw.WriteString("lnTail", BuildLineNumbersText(headLineCount + 1, effectiveLines));
                }
            }

            for (var i = 0; i < headTokens.Count; i++)
            {
                dw.WriteString(string.Create(CultureInfo.InvariantCulture, $"t{i}"), headTokens[i].Text);
            }

            for (var i = 0; i < tailTokens.Count; i++)
            {
                dw.WriteString(string.Create(CultureInfo.InvariantCulture, $"t{headTokens.Count + i}"), tailTokens[i].Text);
            }

            dw.WriteEndObject();
        }

        return new AdaptiveCodeCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan),
            LanguageLabel: langLabel,
            LineCount: effectiveLines,
            TokenCount: totalTokens,
            IsFluentDesign: true,
            IsCollapsible: shouldCollapse);
    }

    private static void WriteCodeWithLineNumbers(
        Utf8JsonWriter tw,
        IReadOnlyList<CodeHighlightToken> tokens,
        int tokenStartIndex,
        string lineNumbersExpr,
        bool separator,
        string spacing)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        if (separator)
        {
            tw.WriteBoolean("separator", true);
        }

        tw.WriteString("spacing", spacing);
        tw.WriteStartArray("columns");

        // Left column: subtle right-aligned monospace line numbers
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("horizontalAlignment", "right");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", lineNumbersExpr);
        tw.WriteString("fontType", "monospace");
        tw.WriteString("size", "default");
        tw.WriteBoolean("isSubtle", true);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        // Right column: code tokens
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteStartArray("items");
        WriteCodeRichTextBlock(tw, tokens, tokenStartIndex, tokens.Count, separator: false, spacing: "none", useFluentPalette: true);
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray(); // columns
        tw.WriteEndObject(); // ColumnSet
    }

    private static void WriteCodeRichTextBlock(
        Utf8JsonWriter tw,
        IReadOnlyList<CodeHighlightToken> tokens,
        int startIndex,
        int count,
        bool separator,
        string spacing,
        bool useFluentPalette)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        if (separator)
        {
            tw.WriteBoolean("separator", true);
        }

        tw.WriteString("spacing", spacing);
        tw.WriteStartArray("inlines");

        for (var i = 0; i < count; i++)
        {
            var token = tokens[i];
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", string.Create(CultureInfo.InvariantCulture, $"${{t{startIndex + i}}}"));
            tw.WriteString("fontType", "monospace");
            tw.WriteString("size", "default");
            if (useFluentPalette)
            {
                WriteFluentTokenStyle(tw, token.Kind);
            }
            else
            {
                WriteLegacyTokenStyle(tw, token.Kind);
            }

            tw.WriteEndObject();
        }

        tw.WriteEndArray(); // inlines
        tw.WriteEndObject(); // RichTextBlock
    }

    private static (List<CodeHighlightToken> Head, List<CodeHighlightToken> Tail) SplitTokensAtLine(
        IReadOnlyList<CodeHighlightToken> tokens,
        int headMaxLines)
    {
        var head = new List<CodeHighlightToken>(tokens.Count);
        var tail = new List<CodeHighlightToken>();
        var newlinesSeen = 0;
        var inTail = false;

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (inTail)
            {
                tail.Add(token);
                continue;
            }

            var text = token.Text;
            var splitAt = -1;
            for (var c = 0; c < text.Length; c++)
            {
                if (text[c] == '\n')
                {
                    newlinesSeen++;
                    if (newlinesSeen == headMaxLines)
                    {
                        splitAt = c;
                        break;
                    }
                }
            }

            if (splitAt < 0)
            {
                head.Add(token);
            }
            else
            {
                if (splitAt > 0)
                {
                    head.Add(new CodeHighlightToken(text[..splitAt], token.Kind));
                }

                // Keep the newline delimiter inside the tail (or skip leading newline so tail starts cleanly)
                var rest = text[(splitAt + 1)..];
                if (rest.Length > 0)
                {
                    tail.Add(new CodeHighlightToken(rest, token.Kind));
                }

                inTail = true;
            }
        }

        return (head, tail);
    }

    private static string BuildLineNumbersText(int startLine, int endLine)
    {
        if (endLine < startLine)
        {
            return string.Empty;
        }

        var sb = new StringBuilder((endLine - startLine + 1) * 4);
        for (var line = startLine; line <= endLine; line++)
        {
            if (line > startLine)
            {
                sb.Append('\n');
            }

            sb.Append(line.ToString(CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Fluent Design / Visual Studio 2022 semantic color palette (Spec 3.4):
    /// no bold keywords or doc-tags; only comments and doc-tags use italic.
    /// </summary>
    private static void WriteFluentTokenStyle(Utf8JsonWriter writer, CodeTokenKind kind)
    {
        switch (kind)
        {
            case CodeTokenKind.Keyword:
                writer.WriteString("color", "accent");
                break;

            case CodeTokenKind.BuiltIn:
            case CodeTokenKind.TypeName:
                writer.WriteString("color", "accent");
                writer.WriteBoolean("isSubtle", true);
                break;

            case CodeTokenKind.StringLiteral:
                writer.WriteString("color", "warning");
                break;

            case CodeTokenKind.EscapeSequence:
                writer.WriteString("color", "warning");
                writer.WriteBoolean("isSubtle", true);
                break;

            case CodeTokenKind.Number:
                writer.WriteString("color", "good");
                break;

            case CodeTokenKind.Function:
                // Default foreground reduces visual noise in Fluent/VS-style highlighting
                break;

            case CodeTokenKind.Attribute:
                writer.WriteString("color", "attention");
                break;

            case CodeTokenKind.Subst:
                writer.WriteString("color", "attention");
                writer.WriteBoolean("isSubtle", true);
                break;

            case CodeTokenKind.Comment:
                writer.WriteString("color", "good");
                writer.WriteBoolean("isSubtle", true);
                writer.WriteBoolean("italic", true);
                break;

            case CodeTokenKind.DocTag:
                writer.WriteString("color", "good");
                writer.WriteBoolean("italic", true);
                break;

            case CodeTokenKind.Addition:
                writer.WriteString("color", "good");
                writer.WriteString("weight", "bolder");
                break;

            case CodeTokenKind.Deletion:
                writer.WriteString("color", "attention");
                writer.WriteString("weight", "bolder");
                break;
        }
    }

    private static void WriteLegacyTokenStyle(Utf8JsonWriter writer, CodeTokenKind kind)
    {
        switch (kind)
        {
            case CodeTokenKind.Keyword:
                writer.WriteString("color", "accent");
                writer.WriteString("weight", "bolder");
                break;

            case CodeTokenKind.BuiltIn:
                writer.WriteString("color", "accent");
                break;

            case CodeTokenKind.TypeName:
                writer.WriteString("color", "accent");
                writer.WriteBoolean("isSubtle", true);
                break;

            case CodeTokenKind.StringLiteral:
                writer.WriteString("color", "good");
                break;

            case CodeTokenKind.EscapeSequence:
                writer.WriteString("color", "good");
                writer.WriteString("weight", "bolder");
                break;

            case CodeTokenKind.Number:
                writer.WriteString("color", "warning");
                break;

            case CodeTokenKind.Function:
                writer.WriteString("color", "warning");
                writer.WriteBoolean("isSubtle", true);
                break;

            case CodeTokenKind.Attribute:
                writer.WriteString("color", "attention");
                break;

            case CodeTokenKind.Subst:
                writer.WriteString("color", "attention");
                writer.WriteBoolean("isSubtle", true);
                break;

            case CodeTokenKind.Comment:
                writer.WriteString("color", "default");
                writer.WriteBoolean("isSubtle", true);
                writer.WriteBoolean("italic", true);
                break;

            case CodeTokenKind.DocTag:
                writer.WriteString("color", "warning");
                writer.WriteString("weight", "bolder");
                writer.WriteBoolean("italic", true);
                break;

            case CodeTokenKind.Addition:
                writer.WriteString("color", "good");
                writer.WriteString("weight", "bolder");
                break;

            case CodeTokenKind.Deletion:
                writer.WriteString("color", "attention");
                writer.WriteString("weight", "bolder");
                break;
        }
    }
}
