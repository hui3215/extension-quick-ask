using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record FluentReasoningCardOptions(
    bool IsExpanded = false,
    bool IsStreaming = false,
    double ElapsedSeconds = 0,
    int MaxBodyChars = 12_000,
    string? BulbIconUrl = null,
    string? ChevronIconUrl = null);

public sealed record AdaptiveReasoningCardPayload(
    string TemplateJson,
    string DataJson,
    int TotalChars,
    bool IsExpanded,
    bool IsTruncated);

/// <summary>
/// Builds a Fluent 2 Expander-style Adaptive Card for reasoning model thinking traces (Spec 12.3).
/// Header row is clickable via <c>Action.Submit</c> so the extension persists expand/collapse state
/// across page refreshes; body renders inside <c>RichTextBlock</c>/<c>TextRun</c> (no Markdown re-parsing).
/// </summary>
public static class FluentReasoningCardBuilder
{
    public const int StreamingPreviewLineLimit = 6;

    public static AdaptiveReasoningCardPayload Build(
        string reasoningText,
        FluentReasoningCardOptions? options = null)
    {
        var opts = options ?? new FluentReasoningCardOptions();
        var trimmed = (reasoningText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        var totalChars = trimmed.Length;
        var titleText = opts.IsStreaming
            ? CoreStrings.ReasoningPanelThinkingTitle(opts.ElapsedSeconds)
            : CoreStrings.ReasoningPanelDoneTitle(opts.ElapsedSeconds);
        var charsText = CoreStrings.ReasoningPanelCharCount(totalChars);

        var isTruncated = false;
        var displayBody = trimmed;
        if (opts.IsStreaming)
        {
            displayBody = TakeLastLines(trimmed, StreamingPreviewLineLimit);
        }
        else if (opts.MaxBodyChars > 0 && trimmed.Length > opts.MaxBodyChars)
        {
            isTruncated = true;
            displayBody = trimmed[^opts.MaxBodyChars..];
        }

        var toggleTitle = opts.IsExpanded
            ? CoreStrings.ReasoningPanelCollapseAction
            : CoreStrings.ReasoningPanelExpandAction;
        var chevronGlyph = opts.IsExpanded ? "▴" : "▾";

        var templateBuffer = new ArrayBufferWriter<byte>(1536);
        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, displayBody.Length + 256));

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true, bleed: false);

            // Clickable Expander Header Row
            tw.WriteStartObject();
            tw.WriteString("type", "Container");
            tw.WriteStartObject("selectAction");
            tw.WriteString("type", "Action.Submit");
            tw.WriteString("title", toggleTitle);
            tw.WriteStartObject("data");
            tw.WriteString("action", "toggle_reasoning");
            tw.WriteEndObject();
            tw.WriteEndObject();
            tw.WriteStartArray("items");

            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteStartArray("columns");

            // Optional Fluent bulb icon PNG
            if (!string.IsNullOrWhiteSpace(opts.BulbIconUrl))
            {
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "auto");
                tw.WriteString("verticalContentAlignment", "center");
                tw.WriteStartArray("items");
                tw.WriteStartObject();
                tw.WriteString("type", "Image");
                tw.WriteString("url", opts.BulbIconUrl);
                tw.WriteString("width", "16px");
                tw.WriteString("height", "16px");
                tw.WriteString("altText", string.Empty);
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();
            }

            // Title + char count caption
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${title}");
            tw.WriteString("size", "small");
            tw.WriteString("weight", "bolder");
            tw.WriteEndObject();
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", " · ");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteEndObject();
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${chars}");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            // Right expand/collapse action button
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "ActionSet");
            tw.WriteStartArray("actions");
            FluentCardBuilder.WriteSubmitAction(
                tw,
                title: $"{toggleTitle} {chevronGlyph}",
                actionName: "toggle_reasoning",
                tooltip: toggleTitle,
                iconUrl: opts.ChevronIconUrl);
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray(); // columns
            tw.WriteEndObject(); // ColumnSet
            tw.WriteEndArray(); // header container items
            tw.WriteEndObject(); // header container

            if (opts.IsExpanded && !string.IsNullOrEmpty(displayBody))
            {
                // Indented body container using RichTextBlock (never parses Markdown)
                tw.WriteStartObject();
                tw.WriteString("type", "ColumnSet");
                tw.WriteBoolean("separator", true);
                tw.WriteString("spacing", "small");
                tw.WriteStartArray("columns");

                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "10px");
                tw.WriteStartArray("items");
                tw.WriteEndArray();
                tw.WriteEndObject();

                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "stretch");
                tw.WriteStartArray("items");

                if (isTruncated)
                {
                    tw.WriteStartObject();
                    tw.WriteString("type", "RichTextBlock");
                    tw.WriteStartArray("inlines");
                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", "${truncNotice}");
                    tw.WriteString("size", "small");
                    tw.WriteBoolean("isSubtle", true);
                    tw.WriteBoolean("italic", true);
                    tw.WriteEndObject();
                    tw.WriteEndArray();
                    tw.WriteEndObject();
                }

                tw.WriteStartObject();
                tw.WriteString("type", "RichTextBlock");
                tw.WriteString("spacing", isTruncated ? "small" : "none");
                tw.WriteStartArray("inlines");
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", "${body}");
                tw.WriteString("size", "small");
                tw.WriteBoolean("isSubtle", true);
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();

                if (isTruncated)
                {
                    tw.WriteStartObject();
                    tw.WriteString("type", "ActionSet");
                    tw.WriteString("spacing", "small");
                    tw.WriteStartArray("actions");
                    FluentCardBuilder.WriteSubmitAction(tw, CoreStrings.ReasoningPanelCopyAllAction, "copy_reasoning");
                    tw.WriteEndArray();
                    tw.WriteEndObject();
                }

                tw.WriteEndArray();
                tw.WriteEndObject();

                tw.WriteEndArray(); // columns
                tw.WriteEndObject(); // ColumnSet
            }

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("title", titleText);
            dw.WriteString("chars", charsText);
            dw.WriteString("body", displayBody);
            if (isTruncated)
            {
                dw.WriteString("truncNotice", CoreStrings.ReasoningPanelTruncatedNotice(displayBody.Length, totalChars));
            }

            dw.WriteEndObject();
        }

        return new AdaptiveReasoningCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan),
            TotalChars: totalChars,
            IsExpanded: opts.IsExpanded,
            IsTruncated: isTruncated);
    }

    /// <summary>
    /// Formats a lightweight streaming reasoning preview showing the last 6 lines (Spec 12.3).
    /// </summary>
    public static string FormatStreamingReasoningPreview(string reasoningText, double elapsedSeconds)
    {
        var trimmed = (reasoningText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        var header = CoreStrings.ReasoningPanelThinkingTitle(elapsedSeconds);
        var charLabel = CoreStrings.ReasoningPanelCharCount(trimmed.Length);
        var tail = TakeLastLines(trimmed, StreamingPreviewLineLimit);

        var sb = new StringBuilder(tail.Length + 96);
        sb.Append("> **").Append(header).Append("** · *").Append(charLabel).Append("*\n>\n");
        foreach (var line in tail.Split('\n'))
        {
            sb.Append("> ").Append(line).Append('\n');
        }

        sb.Append('\n');
        return sb.ToString();
    }

    private static string TakeLastLines(string text, int maxLines)
    {
        if (string.IsNullOrEmpty(text) || maxLines <= 0)
        {
            return string.Empty;
        }

        var lines = text.Split('\n');
        if (lines.Length <= maxLines)
        {
            return text;
        }

        return string.Join('\n', lines[^maxLines..]);
    }
}
