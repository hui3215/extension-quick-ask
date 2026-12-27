using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record CompactTurnCardPayload(
    string TemplateJson,
    string DataJson);

/// <summary>
/// Builds compact document-stream Adaptive Card 1.5 User Prompt Bars:
/// a rounded bordered bar with an inline <c>[#N]</c> badge and selectable prompt text
/// strictly isolated in <c>DataJson</c>.
/// </summary>
public static class CompactTurnCardBuilder
{
    public static CompactTurnCardPayload BuildUserPromptCard(
        int turnIndex,
        string promptText,
        bool isDark,
        ExecutionTraceAssetStore? assetStore = null)
    {
        var store = assetStore ?? ExecutionTraceAssetStore.Default;
        var cleanPrompt = (promptText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var badge = store.GetTurnIndexBadge(turnIndex, isDark);
        var isCompactHeadline = !cleanPrompt.Contains('\n', StringComparison.Ordinal) && cleanPrompt.Length <= 180;

        var templateBuffer = new ArrayBufferWriter<byte>(512);
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(
                tw,
                style: "default",
                roundedCorners: true,
                showBorder: true,
                bleed: false,
                spacing: "none");

            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("columns");

            // [#N] turn badge column
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", isCompactHeadline ? "center" : "top");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", badge.Uri);
            tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{badge.WidthDip}px"));
            tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{badge.HeightDip}px"));
            tw.WriteString("spacing", "none");
            tw.WriteString("altText", "${turnTag}");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            // 8px breathing gap
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "8px");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("items");
            tw.WriteEndArray();
            tw.WriteEndObject();

            // Selectable user prompt text (DataJson-isolated)
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${prompt}");
            tw.WriteString("size", "default");
            if (isCompactHeadline)
            {
                tw.WriteString("weight", "bolder");
            }

            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray(); // columns
            tw.WriteEndObject(); // ColumnSet

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(128, cleanPrompt.Length + 64));
        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("turnTag", string.Create(CultureInfo.InvariantCulture, $"#{Math.Max(1, turnIndex)}"));
            dw.WriteString("prompt", cleanPrompt);
            dw.WriteEndObject();
        }

        return new CompactTurnCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan));
    }
}
