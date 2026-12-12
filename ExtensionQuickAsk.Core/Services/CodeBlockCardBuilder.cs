using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ExtensionQuickAsk.Core.Services;

public sealed record AdaptiveCodeCardPayload(
    string TemplateJson,
    string DataJson,
    string LanguageLabel,
    int LineCount,
    int TokenCount);

public static class CodeBlockCardBuilder
{
    private static readonly JsonWriterOptions RelaxedWriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AdaptiveCodeCardPayload Build(string code, string? language, int lineCount)
    {
        var highlighted = CodeSyntaxHighlighter.Highlight(code, language);
        var tokens = highlighted.Tokens;
        var langLabel = highlighted.LanguageLabel;
        var effectiveLines = lineCount > 0 ? lineCount : (string.IsNullOrEmpty(code) ? 0 : code.Count(static c => c == '\n') + 1);
        var headerText = highlighted.IsAutoDetected
            ? string.Create(CultureInfo.InvariantCulture, $"{langLabel} (自动) · {effectiveLines} 行")
            : string.Create(CultureInfo.InvariantCulture, $"{langLabel} · {effectiveLines} 行");

        var templateBuffer = new ArrayBufferWriter<byte>(Math.Max(512, tokens.Count * 96));
        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, code.Length + (tokens.Count * 16)));

        using (var tw = new Utf8JsonWriter(templateBuffer, RelaxedWriterOptions))
        {
            tw.WriteStartObject();
            tw.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            tw.WriteString("type", "AdaptiveCard");
            tw.WriteString("version", "1.5");
            tw.WriteStartArray("body");

            // Fluent 2 emphasis card with rounded corners and subtle card stroke border
            tw.WriteStartObject();
            tw.WriteString("type", "Container");
            tw.WriteString("style", "emphasis");
            tw.WriteBoolean("roundedCorners", true);
            tw.WriteBoolean("showBorder", true);
            tw.WriteStartArray("items");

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
            tw.WriteStartObject();
            tw.WriteString("type", "Action.Submit");
            tw.WriteString("title", "复制");
            tw.WriteStartObject("data");
            tw.WriteString("action", "copy");
            tw.WriteEndObject();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray(); // columns
            tw.WriteEndObject(); // ColumnSet

            // Syntax-highlighted monospace RichTextBlock (native WinUI selection enabled)
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteBoolean("separator", true);
            tw.WriteString("spacing", "small");
            tw.WriteStartArray("inlines");

            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", string.Create(CultureInfo.InvariantCulture, $"${{t{i}}}"));
                tw.WriteString("fontType", "monospace");
                tw.WriteString("size", "default");
                WriteTokenStyle(tw, token.Kind);
                tw.WriteEndObject();
            }

            tw.WriteEndArray(); // inlines
            tw.WriteEndObject(); // RichTextBlock

            tw.WriteEndArray(); // Container.items
            tw.WriteEndObject(); // Container

            tw.WriteEndArray(); // body
            tw.WriteEndObject();
        }

        // All code text lives strictly in DataJson so `${...}` inside JS/Bash/PowerShell/C#
        // is never re-evaluated by AdaptiveCards.Templating.
        using (var dw = new Utf8JsonWriter(dataBuffer, RelaxedWriterOptions))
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
            TokenCount: tokens.Count);
    }

    private static void WriteTokenStyle(Utf8JsonWriter writer, CodeTokenKind kind)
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
                writer.WriteBoolean("highlight", true);
                break;

            case CodeTokenKind.Deletion:
                writer.WriteString("color", "attention");
                writer.WriteBoolean("highlight", true);
                break;
        }
    }
}
