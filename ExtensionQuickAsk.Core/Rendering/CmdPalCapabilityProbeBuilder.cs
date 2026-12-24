using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record CapabilityProbeCard(
    string Id,
    string Title,
    string TemplateJson,
    string DataJson);

/// <summary>
/// Generates interactive Adaptive Card 1.5 probes for live M0 host capability testing inside
/// PowerToys Command Palette (Spec §8 M0 &amp; §11.1 #1, #2, #4, #8).
/// </summary>
public static class CmdPalCapabilityProbeBuilder
{
    public static IReadOnlyList<CapabilityProbeCard> BuildAllProbes(
        int submitCounter = 0,
        string? localPngFileUri = null)
    {
        return
        [
            BuildSurfaceComparisonProbe(),
            BuildEscapingProbe(),
            BuildSemanticColorsProbe(),
            BuildInteractiveRefreshProbe(submitCounter),
            BuildBlockquoteAndTableProbe(),
            BuildMediaAndIconUrlProbe(localPngFileUri),
            BuildCodeFeaturesProbe(),
        ];
    }

    public static CapabilityProbeCard BuildInteractiveRefreshProbe(int submitCounter)
    {
        var templateBuffer = new ArrayBufferWriter<byte>(2048);
        var dataBuffer = new ArrayBufferWriter<byte>(256);

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true);

            WriteTitle(tw, CoreStrings.ProbeInteractiveTitle);

            // 1. Container.selectAction test
            tw.WriteStartObject();
            tw.WriteString("type", "Container");
            tw.WriteString("style", "accent");
            tw.WriteBoolean("roundedCorners", true);
            tw.WriteString("spacing", "small");
            tw.WriteStartObject("selectAction");
            tw.WriteString("type", "Action.Submit");
            tw.WriteString("title", "ContainerClick");
            tw.WriteStartObject("data");
            tw.WriteString("action", "probe_increment");
            tw.WriteString("source", "container");
            tw.WriteEndObject();
            tw.WriteEndObject();
            tw.WriteStartArray("items");
            WritePlainTextRun(tw, "${containerLabel}", subtle: false);
            tw.WriteEndArray();
            tw.WriteEndObject();

            // 2. Hidden container toggled via Action.ToggleVisibility
            FluentCardBuilder.WriteFluentContainerStart(
                tw,
                style: "default",
                roundedCorners: true,
                showBorder: true,
                id: "probe_toggle_target",
                isVisible: false,
                spacing: "small");
            WritePlainTextRun(tw, "${hiddenBody}", subtle: true);
            FluentCardBuilder.WriteFluentContainerEnd(tw);

            // 3. ActionSet: ToggleVisibility + In-place Submit refresh counter
            tw.WriteStartObject();
            tw.WriteString("type", "ActionSet");
            tw.WriteString("spacing", "small");
            tw.WriteStartArray("actions");
            FluentCardBuilder.WriteToggleVisibilityAction(tw, CoreStrings.ProbeToggleDetailsLabel, "probe_toggle_target");
            FluentCardBuilder.WriteSubmitAction(tw, CoreStrings.ProbeSubmitCounterLabel(submitCounter), "probe_increment");
            tw.WriteEndArray();
            tw.WriteEndObject();

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("containerLabel", $"{CoreStrings.ProbeContainerClickLabel} · #{submitCounter}");
            dw.WriteString("hiddenBody", CoreStrings.ProbeToggleHiddenBody);
            dw.WriteEndObject();
        }

        return new CapabilityProbeCard(
            "probe-4-interactive",
            CoreStrings.ProbeInteractiveTitle,
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            Encoding.UTF8.GetString(dataBuffer.WrittenSpan));
    }

    private static CapabilityProbeCard BuildSurfaceComparisonProbe()
    {
        var templateBuffer = new ArrayBufferWriter<byte>(2048);
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            WriteTitle(tw, CoreStrings.ProbeSurfaceTitle);

            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteStartArray("columns");

            foreach (var style in new[] { "default", "emphasis", "accent" })
            {
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "stretch");
                tw.WriteStartArray("items");
                FluentCardBuilder.WriteFluentContainerStart(tw, style: style, roundedCorners: true, showBorder: true);
                WritePlainTextRun(tw, $"style: \"{style}\"\nroundedCorners: true\nshowBorder: true", subtle: false);
                FluentCardBuilder.WriteFluentContainerEnd(tw);
                tw.WriteEndArray();
                tw.WriteEndObject();
            }

            tw.WriteEndArray();
            tw.WriteEndObject();
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new CapabilityProbeCard(
            "probe-1-surfaces",
            CoreStrings.ProbeSurfaceTitle,
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            "{}");
    }

    private static CapabilityProbeCard BuildEscapingProbe()
    {
        var templateBuffer = new ArrayBufferWriter<byte>(1536);
        var dataBuffer = new ArrayBufferWriter<byte>(256);

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true);
            WriteTitle(tw, CoreStrings.ProbeEscapingTitle);

            // TextBlock (expected to parse Markdown)
            tw.WriteStartObject();
            tw.WriteString("type", "TextBlock");
            tw.WriteString("text", "TextBlock: ${sample}");
            tw.WriteBoolean("wrap", true);
            tw.WriteEndObject();

            // RichTextBlock / TextRun (expected to stay literal — Spec #8)
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteBoolean("separator", true);
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "RichTextBlock: ${sample}");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("sample", "a*b*c  **bold**  [link](https://example.com)  _under_");
            dw.WriteEndObject();
        }

        return new CapabilityProbeCard(
            "probe-2-escaping",
            CoreStrings.ProbeEscapingTitle,
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            Encoding.UTF8.GetString(dataBuffer.WrittenSpan));
    }

    private static CapabilityProbeCard BuildSemanticColorsProbe()
    {
        var templateBuffer = new ArrayBufferWriter<byte>(4096);
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true);
            WriteTitle(tw, CoreStrings.ProbeColorsTitle);

            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");

            string[] colors = ["default", "accent", "good", "warning", "attention", "dark", "light"];
            for (var i = 0; i < colors.Length; i++)
            {
                var c = colors[i];
                WriteColorSampleRun(tw, $"{c,-10}", c, subtle: false, highlight: false);
                WriteColorSampleRun(tw, "  ");
                WriteColorSampleRun(tw, $"{c}+subtle", c, subtle: true, highlight: false);
                WriteColorSampleRun(tw, "  ");
                WriteColorSampleRun(tw, $" {c}+hi ", c, subtle: false, highlight: true);
                if (i + 1 < colors.Length)
                {
                    WriteColorSampleRun(tw, "\n");
                }
            }

            tw.WriteEndArray();
            tw.WriteEndObject();

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new CapabilityProbeCard(
            "probe-3-colors",
            CoreStrings.ProbeColorsTitle,
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            "{}");
    }

    private static CapabilityProbeCard BuildBlockquoteAndTableProbe()
    {
        var templateBuffer = new ArrayBufferWriter<byte>(4096);
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true);
            WriteTitle(tw, CoreStrings.ProbeLayoutTitle);

            // 1. Blockquote 4px vertical bar
            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", "medium");
            tw.WriteStartArray("columns");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "4px");
            tw.WriteString("style", "accent");
            tw.WriteStartArray("items");
            WritePlainTextRun(tw, " ", subtle: true);
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteStartArray("items");
            WritePlainTextRun(tw, "Blockquote probe: verify the 4px accent column fills full multiline height cleanly across both Light and Dark themes.", subtle: true);
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray();
            tw.WriteEndObject();

            // 2. ChatGPT horizontal-rule-only table (Container + separator + ColumnSet)
            WriteHorizontalTableRow(tw, isHeader: true, separator: true, "Column A", "Status", "Score");
            WriteHorizontalTableRow(tw, isHeader: false, separator: true, "Horizontal-Only Row 1", "OK", "98.5");
            WriteHorizontalTableRow(tw, isHeader: false, separator: true, "Horizontal-Only Row 2", "Fluent", "100.0");

            // 3. Native Adaptive Card 1.5 Table element comparison
            tw.WriteStartObject();
            tw.WriteString("type", "Table");
            tw.WriteString("spacing", "medium");
            tw.WriteBoolean("firstRowAsHeader", true);
            tw.WriteBoolean("showGridLines", true);
            tw.WriteStartArray("columns");
            for (var i = 0; i < 3; i++)
            {
                tw.WriteStartObject();
                tw.WriteNumber("width", i == 0 ? 3 : 1);
                tw.WriteEndObject();
            }

            tw.WriteEndArray();
            tw.WriteStartArray("rows");
            WriteNativeTableRow(tw, "Native Table 1.5", "Grid", "Score");
            WriteNativeTableRow(tw, "Row 1", "Full", "98.5");
            tw.WriteEndArray();
            tw.WriteEndObject();

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new CapabilityProbeCard(
            "probe-5-layout",
            CoreStrings.ProbeLayoutTitle,
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            "{}");
    }

    private static CapabilityProbeCard BuildMediaAndIconUrlProbe(string? localPngFileUri)
    {
        var templateBuffer = new ArrayBufferWriter<byte>(2048);
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true);
            WriteTitle(tw, CoreStrings.ProbeMediaTitle);

            if (!string.IsNullOrWhiteSpace(localPngFileUri))
            {
                tw.WriteStartObject();
                tw.WriteString("type", "Image");
                tw.WriteString("url", localPngFileUri);
                tw.WriteString("altText", "Local file:// PNG probe");
                tw.WriteString("size", "medium");
                tw.WriteEndObject();

                tw.WriteStartObject();
                tw.WriteString("type", "ActionSet");
                tw.WriteString("spacing", "small");
                tw.WriteStartArray("actions");
                FluentCardBuilder.WriteSubmitAction(
                    tw,
                    title: "Submit with local iconUrl",
                    actionName: "probe_noop",
                    tooltip: localPngFileUri,
                    iconUrl: localPngFileUri);
                tw.WriteEndArray();
                tw.WriteEndObject();
            }
            else
            {
                WritePlainTextRun(tw, "No local PNG URI supplied for media probe.", subtle: true);
            }

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new CapabilityProbeCard(
            "probe-6-media",
            CoreStrings.ProbeMediaTitle,
            Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            "{}");
    }

    private static CapabilityProbeCard BuildCodeFeaturesProbe()
    {
        const string sample = """
            // Line-number alignment & Fluent collapse probe
            public sealed class ProbeDemo
            {
                public int Sum(int[] values)
                {
                    var total = 0;
                    foreach (var v in values)
                    {
                        total += v;
                    }
                    return total;
                }
            }
            """;

        var payload = CodeBlockCardBuilder.Build(
            sample,
            "csharp",
            lineCount: 13,
            options: new FluentCodeCardOptions(
                UseFluentDesign: true,
                ContainerStyle: "emphasis",
                CollapseThresholdLines: 6,
                ShowLineNumbers: true));

        return new CapabilityProbeCard(
            "probe-7-code-features",
            CoreStrings.ProbeCodeFeaturesTitle,
            payload.TemplateJson,
            payload.DataJson);
    }

    private static void WriteTitle(Utf8JsonWriter tw, string title)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", title);
        tw.WriteString("size", "small");
        tw.WriteString("weight", "bolder");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WritePlainTextRun(Utf8JsonWriter tw, string text, bool subtle)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", text);
        if (subtle)
        {
            tw.WriteBoolean("isSubtle", true);
        }

        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteColorSampleRun(Utf8JsonWriter tw, string text, string? color = null, bool subtle = false, bool highlight = false)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", text);
        tw.WriteString("fontType", "monospace");
        if (!string.IsNullOrEmpty(color))
        {
            tw.WriteString("color", color);
        }

        if (subtle)
        {
            tw.WriteBoolean("isSubtle", true);
        }

        if (highlight)
        {
            tw.WriteBoolean("highlight", true);
        }

        tw.WriteEndObject();
    }

    private static void WriteHorizontalTableRow(Utf8JsonWriter tw, bool isHeader, bool separator, params string[] cells)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        if (separator)
        {
            tw.WriteBoolean("separator", true);
        }

        tw.WriteString("spacing", "small");
        tw.WriteStartArray("columns");
        for (var i = 0; i < cells.Length; i++)
        {
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", i == 0 ? "3" : "1");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", cells[i]);
            if (isHeader)
            {
                tw.WriteString("weight", "bolder");
            }

            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteNativeTableRow(Utf8JsonWriter tw, params string[] cells)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "TableRow");
        tw.WriteStartArray("cells");
        for (var i = 0; i < cells.Length; i++)
        {
            tw.WriteStartObject();
            tw.WriteString("type", "TableCell");
            tw.WriteStartArray("items");
            WritePlainTextRun(tw, cells[i], subtle: false);
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        tw.WriteEndArray();
        tw.WriteEndObject();
    }
}
