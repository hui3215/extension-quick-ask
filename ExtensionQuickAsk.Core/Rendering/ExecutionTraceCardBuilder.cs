using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Security;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record ExecutionTraceCardOptions(
    bool IsDark = true,
    bool IsCardExpanded = true,
    bool IsRunning = false,
    MessageStatus MessageStatus = MessageStatus.Complete,
    long TotalElapsedMs = 0,
    int MaxThinkingBodyChars = 12_000,
    IReadOnlySet<string>? ExpandedRowIds = null,
    ExecutionTraceAssetStore? AssetStore = null,
    IReadOnlySet<string>? EnteringRowIds = null,
    IReadOnlySet<string>? JustCompletedRowIds = null,
    bool AnimateHeaderCompletion = false,
    AssistantHeaderInfo? LeadingHeader = null,
    CompiledMarkdownSegment? TrailingProse = null);

public sealed record ExecutionTraceCardPayload(
    string TemplateJson,
    string DataJson,
    ExecutionTraceHeaderSummary Header,
    IReadOnlyList<ExecutionTraceDisplayRow> Rows,
    bool IsCardExpanded);

/// <summary>
/// Builds a compact document-stream Adaptive Card 1.5 unified Thinking &amp; Tool Execution
/// Timeline card (with optional directly merged Model Header row above to eliminate host spacing gaps):
/// - Native <c>emphasis</c> rounded bordered card surface &amp; native <c>separator</c> divider (zero async <c>backgroundImage</c> tiles)
/// - Unified 16x28px left vertical spine passing cleanly through centered 14x14px semantic icons &amp; official search engine logos
/// - Inline semantic pill tags (<c>[深度思考]</c>, <c>[Bing RSS]</c>, etc.) &amp; 100% click-through 3x DirectWrite labels inside full-height rounded hover bars (30px header, 26px rows)
/// - Play-once 50fps entrance &amp; completion animations
/// - All dynamic text isolated in <c>DataJson</c> with strict <see cref="SafeLinkPolicy"/>.
/// </summary>
public static class ExecutionTraceCardBuilder
{
    public const string ActionToggleCard = "toggle_trace_card";
    public const string ActionToggleRow = "toggle_trace_row";
    public const string ActionCopyThinking = "copy_trace_thinking";

    private sealed class DataBag
    {
        public List<(string Key, string Value)> Entries { get; } = [];
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
        private int _counter;

        public string Add(string value)
        {
            string key;
            do
            {
                key = string.Create(CultureInfo.InvariantCulture, $"v{_counter++}");
            }
            while (!_keys.Add(key));

            Entries.Add((key, value ?? string.Empty));
            return string.Create(CultureInfo.InvariantCulture, $"${{{key}}}");
        }

        public void MergeExternal(string key, string value)
        {
            if (_keys.Add(key))
            {
                Entries.Add((key, value ?? string.Empty));
            }
        }
    }

    public static ExecutionTraceCardPayload Build(
        IReadOnlyList<ExecutionTraceNode> nodes,
        ExecutionTraceCardOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        var opts = options ?? new ExecutionTraceCardOptions();
        var store = opts.AssetStore ?? ExecutionTraceAssetStore.Default;
        var palette = store.GetPalette(opts.IsDark);
        var displayRows = ExecutionTraceHelper.BuildDisplayRows(nodes);
        var header = ExecutionTraceHelper.BuildHeaderSummary(
            nodes,
            opts.IsRunning,
            opts.MessageStatus,
            opts.TotalElapsedMs);

        var data = new DataBag();
        var templateBuffer = new ArrayBufferWriter<byte>(Math.Max(1536, (displayRows.Count * 768) + 1024));

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);

            var hasLeadingHeader = opts.LeadingHeader is not null;
            if (hasLeadingHeader)
            {
                WriteEmbeddedAssistantHeader(tw, data, opts.LeadingHeader!);
            }

            var isExpandedWithBody = opts.IsCardExpanded && displayRows.Count > 0;

            if (isExpandedWithBody)
            {
                // Expanded card shell:
                // - Outer Container(showBorder=true, roundedCorners=true) provides the single shared 1px rounded
                //   card border around both Header and Timeline Body (Padding=8, CornerRadius=8).
                // - Child 0 Header uses spacing="medium" (0px top gap on child 0; Button Margin={-12,-8,-12,-8})
                //   so its hover wash fills edge-to-edge across the 36px (1+8+18+8+1) header and stops flush
                //   at the 1px separator divider above Row 1.
                FluentCardBuilder.WriteFluentContainerStart(
                    tw,
                    style: "default",
                    roundedCorners: true,
                    showBorder: true,
                    bleed: false,
                    spacing: hasLeadingHeader ? "small" : null);

                WriteUnifiedHeaderRow(tw, data, store, palette, header, isExpanded: true, opts.AnimateHeaderCompletion, carryBorderOnHeader: false);
                WriteTimelineBody(tw, data, store, palette, displayRows, opts);

                FluentCardBuilder.WriteFluentContainerEnd(tw);
            }
            else
            {
                // Collapsed card shell (exact same 36px height & 13px icon alignment as Expanded!):
                // - Outer 0-padding Container(style="default", roundedCorners=true, showBorder=false) creates a
                //   <Border CornerRadius="8" Padding="0" Background="#00000000"> clip mask matching [0..W, 0..36].
                // - Child 0 Header carries roundedCorners=true + showBorder=true + spacing="large" + selectAction,
                //   so AdaptiveContainerRenderer wraps the 36px bordered container inside Button(Margin={-12,-12,-12,-12},
                //   Padding={12,12,12,12}). The full 12px overhang on all 4 sides exceeds WinUI 3's ~10px
                //   PointerDownThemeAnimation press shrink, keeping ALL 4 corners smoothly rounded on BOTH hover AND press!
                FluentCardBuilder.WriteFluentContainerStart(
                    tw,
                    style: "default",
                    roundedCorners: true,
                    showBorder: false,
                    bleed: false,
                    spacing: hasLeadingHeader ? "small" : null);

                WriteUnifiedHeaderRow(tw, data, store, palette, header, isExpanded: false, opts.AnimateHeaderCompletion, carryBorderOnHeader: true);

                FluentCardBuilder.WriteFluentContainerEnd(tw);
            }

            // 3. Directly merged leading Adaptive Prose block (spacing="medium" ≈ 18px below timeline, eliminating host inter-card gap!)
            if (opts.TrailingProse is { Kind: CompiledSegmentKind.AdaptiveProseCard, TemplateJson: { Length: > 0 }, DataJson: { Length: > 0 } })
            {
                AppendTrailingProse(tw, data, opts.TrailingProse);
            }

            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new ExecutionTraceCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: SerializeData(data),
            Header: header,
            Rows: displayRows,
            IsCardExpanded: opts.IsCardExpanded);
    }

    private static void WriteEmbeddedAssistantHeader(
        Utf8JsonWriter tw,
        DataBag data,
        AssistantHeaderInfo header)
    {
        var modelExpr = data.Add(header.ModelLabel);
        var metricsExpr = !string.IsNullOrWhiteSpace(header.MetricsText) ? data.Add(header.MetricsText!) : null;

        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        if (!string.IsNullOrWhiteSpace(header.BrandIconUri))
        {
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", header.BrandIconUri);
            tw.WriteString("width", "20px");
            tw.WriteString("height", "20px");
            tw.WriteString("spacing", "none");
            tw.WriteString("altText", string.Empty);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        if (!string.IsNullOrWhiteSpace(header.BrandIconUri))
        {
            tw.WriteString("spacing", "small");
        }

        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", modelExpr);
        tw.WriteString("size", "default");
        tw.WriteString("weight", "bolder");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        if (!string.IsNullOrEmpty(metricsExpr))
        {
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "small");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteString("horizontalAlignment", "right");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", metricsExpr);
            tw.WriteString("fontType", "monospace");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteUnifiedHeaderRow(
        Utf8JsonWriter tw,
        DataBag data,
        ExecutionTraceAssetStore store,
        ExecutionTracePalette palette,
        ExecutionTraceHeaderSummary header,
        bool isExpanded,
        bool animateCompletion,
        bool carryBorderOnHeader)
    {
        var toggleTitle = CoreStrings.TraceToggleCardTooltip(isExpanded);

        // Child 0 Header Container (exact 36px total height = 1+8+18+8+1 in both Collapsed and Expanded states!):
        // - Collapsed (carryBorderOnHeader=true): lives inside a 0-padding outer roundedCorners clip Container and
        //   carries showBorder=true + roundedCorners=true + spacing="large" -> Button Margin={-12,-12,-12,-12} gives
        //   12px overhang on all 4 sides, staying 100% rounded even under WinUI 3 PointerDownThemeAnimation press shrink!
        // - Expanded (carryBorderOnHeader=false): lives inside the shared outer showBorder Container (Padding=8) with
        //   spacing="medium" -> Button Margin={-12,-8,-12,-8} fills the 36px header flush down to the 1px divider.
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("style", "default");
        if (carryBorderOnHeader)
        {
            tw.WriteBoolean("roundedCorners", true);
            tw.WriteBoolean("showBorder", true);
        }

        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteString("spacing", carryBorderOnHeader ? "large" : "medium");
        WriteSelectSubmitAction(tw, toggleTitle, ActionToggleCard);
        tw.WriteStartArray("items");

        WriteHeaderColumns(tw, data, store, palette, header, isExpanded, animateCompletion);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteHeaderColumns(
        Utf8JsonWriter tw,
        DataBag data,
        ExecutionTraceAssetStore store,
        ExecutionTracePalette palette,
        ExecutionTraceHeaderSummary header,
        bool isExpanded,
        bool animateCompletion)
    {
        var titleExpr = data.Add(header.TitleText);
        var elapsedExpr = !string.IsNullOrEmpty(header.ElapsedText) ? data.Add(header.ElapsedText) : null;
        var toggleTitle = CoreStrings.TraceToggleCardTooltip(isExpanded);
        var titleColor = ChartColor.FromHex(palette.IsDark ? "#EDEDf2" : "#18181B");
        var subtleColor = ChartColor.FromHex(palette.IsDark ? "#8E8E98" : "#6B7280");
        var titleAsset = store.GetTextLineAsset(
            [new TraceTextRun(header.TitleText, titleColor, Bold: true, Monospace: false, FontSize: 12.0f)],
            palette.IsDark,
            maxWidthDip: 560,
            heightDip: ExecutionTraceAssetStore.HeaderLabelHeightDip);
        var elapsedAsset = !string.IsNullOrEmpty(header.ElapsedText)
            ? store.GetTextLineAsset(
                [new TraceTextRun(header.ElapsedText, subtleColor, Bold: false, Monospace: true, FontSize: 11.2f)],
                palette.IsDark,
                maxWidthDip: 96,
                heightDip: ExecutionTraceAssetStore.HeaderLabelHeightDip)
            : null;

        string statusIconUri;
        if (header.IsRunning)
        {
            statusIconUri = palette.HeaderSpinnerGifUri;
        }
        else if (header.HasErrorOrTimeout && header.WebpageCount == 0 && header.SearchCount == 0 && header.ThinkingCount == 0)
        {
            statusIconUri = palette.HeaderErrorUri;
        }
        else if (header.IsThinkingOnly)
        {
            statusIconUri = palette.HeaderDoneSparkleUri;
        }
        else
        {
            statusIconUri = animateCompletion ? palette.HeaderDoneCheckEnterGifUri : palette.HeaderDoneCheckUri;
        }

        var chevronUri = isExpanded ? palette.HeaderChevronUpUri : palette.HeaderChevronDownUri;

        // [4px left pad | 16px icon (center=12px!) | 10px spacer | stretch 18px title (x=30px!) | 8px | auto elapsed | 10px | 12px chevron | 4px right pad]
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteSpacerColumn(tw, "4px");

        // 16x16 animated spinner / status icon (center x = 4 + 8 = 12px -> dead-center over unified spine!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "16px");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", statusIconUri);
        tw.WriteString("width", "16px");
        tw.WriteString("height", "16px");
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", string.Empty);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "10px");

        // Header title (3x transparent DirectWrite PNG -> 100% click pass-through, zero underline!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", titleAsset.Uri);
        tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{titleAsset.WidthDip}px"));
        tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{titleAsset.HeightDip}px"));
        tw.WriteString("horizontalAlignment", "left");
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", titleExpr);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        if (elapsedAsset is not null && !string.IsNullOrEmpty(elapsedExpr))
        {
            WriteSpacerColumn(tw, "8px");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", elapsedAsset.Uri);
            tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{elapsedAsset.WidthDip}px"));
            tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{elapsedAsset.HeightDip}px"));
            tw.WriteString("horizontalAlignment", "right");
            tw.WriteString("spacing", "none");
            tw.WriteString("altText", elapsedExpr);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        WriteSpacerColumn(tw, "10px");

        // Header collapse/expand chevron (12x12, right edge flush with row chevrons!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "12px");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", chevronUri);
        tw.WriteString("width", "12px");
        tw.WriteString("height", "12px");
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", toggleTitle);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "4px");

        tw.WriteEndArray(); // columns
        tw.WriteEndObject(); // ColumnSet
    }

    private static void AppendTrailingProse(
        Utf8JsonWriter tw,
        DataBag data,
        CompiledMarkdownSegment prose)
    {
        try
        {
            using var proseDataDoc = JsonDocument.Parse(prose.DataJson!);
            if (proseDataDoc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in proseDataDoc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        data.MergeExternal(prop.Name, prop.Value.GetString() ?? string.Empty);
                    }
                }
            }

            using var proseTplDoc = JsonDocument.Parse(prose.TemplateJson!);
            if (!proseTplDoc.RootElement.TryGetProperty("body", out var bodyProp) ||
                bodyProp.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var idx = 0;
            foreach (var elem in bodyProp.EnumerateArray())
            {
                if (idx == 0 && elem.ValueKind == JsonValueKind.Object)
                {
                    // Set spacing="medium" (≈16-18px in Command Palette) between timeline card and first prose block
                    tw.WriteStartObject();
                    var wroteSpacing = false;
                    foreach (var prop in elem.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, "spacing", StringComparison.Ordinal))
                        {
                            tw.WriteString("spacing", "medium");
                            wroteSpacing = true;
                        }
                        else
                        {
                            prop.WriteTo(tw);
                        }
                    }

                    if (!wroteSpacing)
                    {
                        tw.WriteString("spacing", "medium");
                    }

                    tw.WriteEndObject();
                }
                else
                {
                    elem.WriteTo(tw);
                }

                idx++;
            }
        }
        catch (JsonException)
        {
        }
    }

    private static void WriteTimelineBody(
        Utf8JsonWriter tw,
        DataBag data,
        ExecutionTraceAssetStore store,
        ExecutionTracePalette palette,
        IReadOnlyList<ExecutionTraceDisplayRow> rows,
        ExecutionTraceCardOptions opts)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteBoolean("separator", true);
        // spacing="medium" (16px) places the 1px divider at +7px below Header's 18px content (y=33..34px),
        // landing flush along the exact bottom edge of Header's 34px hover zone with 7px breathing room above Row 1!
        tw.WriteString("spacing", "medium");
        tw.WriteStartArray("items");

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var isFirst = i == 0;
            var isLast = i == rows.Count - 1;
            var isRowExpanded = opts.ExpandedRowIds is not null && opts.ExpandedRowIds.Contains(row.RowId);
            var isEntering = opts.EnteringRowIds is not null && opts.EnteringRowIds.Contains(row.RowId);
            var isJustCompleted = opts.JustCompletedRowIds is not null && opts.JustCompletedRowIds.Contains(row.RowId);

            WriteTimelineRow(tw, data, store, palette, row, isFirst, isLast, isRowExpanded, isEntering, isJustCompleted, opts);
        }

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteTimelineRow(
        Utf8JsonWriter tw,
        DataBag data,
        ExecutionTraceAssetStore store,
        ExecutionTracePalette palette,
        ExecutionTraceDisplayRow row,
        bool isFirst,
        bool isLast,
        bool isRowExpanded,
        bool isEntering,
        bool isJustCompleted,
        ExecutionTraceCardOptions opts)
    {
        var primary = row.PrimaryNode;
        var hasTopRail = !isFirst;
        var hasBottomRail = !isLast;
        var isActivePulse = row.Status == ExecutionTraceStatus.Running;

        var spineKind = ResolveSpineIconKind(row);
        var spineUri = store.GetSpineIconUri(
            spineKind,
            hasTopRail,
            hasBottomRail,
            palette.IsDark,
            searchEngineId: primary.EngineId,
            searchEngineName: primary.EngineName,
            isActivePulse: isActivePulse,
            animateEntrance: isEntering,
            animateCompletion: isJustCompleted);

        var isExpandable = IsRowExpandable(row);
        string? directOpenUrl = null;
        string? directOpenTooltip = null;
        if (!isExpandable &&
            row.Kind == ExecutionTraceDisplayRowKind.WebFetch &&
            row.Status == ExecutionTraceStatus.Completed &&
            !string.IsNullOrWhiteSpace(primary.Url))
        {
            var check = SafeLinkPolicy.ValidateLink(primary.Url);
            if (check.IsAllowed && !string.IsNullOrWhiteSpace(check.NormalizedUrl))
            {
                directOpenUrl = check.NormalizedUrl;
                var pageTitle = string.IsNullOrWhiteSpace(primary.PageTitle) ? (primary.Host ?? check.NormalizedUrl) : primary.PageTitle!;
                directOpenTooltip = CoreStrings.TraceOpenWebpageTooltip(pageTitle, check.NormalizedUrl, primary.CharCount);
            }
        }

        var (rightMetaText, rightMetaMonospace, pillAsset) = ResolveRightSide(
            store,
            row,
            palette.IsDark,
            animateStaticPill: isEntering || isJustCompleted);
        var rightMetaExpr = !string.IsNullOrWhiteSpace(rightMetaText) ? data.Add(rightMetaText!) : null;
        var rowToggleTitle = CoreStrings.TraceToggleRowTooltip(isRowExpanded);
        var rowActionData = isExpandable
            ? new Dictionary<string, string>(1) { ["rowId"] = row.RowId }
            : null;

        // Outer row ColumnSet (28px tall):
        // [4px left pad | 16x28px unified spine icon (center x=12px -> dead-center under header!) | 4px gap | stretch clickable 26px rounded row pill (x=24..W)]
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteSpacerColumn(tw, "4px");

        // Left 16x28 unified timeline spine + semantic icon (center x = 4 + 8 = 12px -> dead-center beneath header check/spinner!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RailColumnWidthDip}px"));
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");

        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", spineUri);
        tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RailColumnWidthDip}px"));
        tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RailRowHeightDip}px"));
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", string.Empty);
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "4px");

        // Right column hosting the rounded 26px interactive hover & press pill:
        // - Outer Container(style="default", roundedCorners=true, spacing="none") creates a 0-padding
        //   <Border CornerRadius="8" Background="#00000000"> that clips BOTH hover (scale=1.0) AND
        //   WinUI 3 PointerDownThemeAnimation press (scale≈0.975) cleanly to 8px rounded corners!
        // - Inner Container(style="default", minHeight="26px", spacing="large", selectAction=...) uses
        //   AdaptiveContainerRenderer's fullWidth=true -> WrapInTouchTarget applies Button Margin={-12,-12,-12,-12}
        //   & Padding={12,12,12,12} (0px top gap on child index 0), providing 12px overhang on all 4 sides
        //   (> ~9.7px press shrink) so RootGrid's square corners stay outside the rounded clip while pressed!
        var hasRowAction = isExpandable || directOpenUrl is not null;
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");

        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("style", "default");
        tw.WriteBoolean("roundedCorners", true);
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");

        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("style", "default");
        tw.WriteString("minHeight", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RowHitHeightDip}px"));
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteString("spacing", hasRowAction ? "large" : "none");
        if (isExpandable)
        {
            WriteSelectSubmitAction(tw, rowToggleTitle, ActionToggleRow, extraData: rowActionData);
        }
        else if (directOpenUrl is not null)
        {
            WriteSelectOpenUrlAction(tw, directOpenTooltip ?? directOpenUrl, directOpenUrl);
        }

        tw.WriteStartArray("items");

        // [6px left pad + 1x26 strut (content starts at x=24+6=30px -> dead-flush with header title!) | stretch badge+label | 8px | auto meta | 8px | auto pill | 10px | 12px chevron | 4px right pad]
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteHeightStrutColumn(tw, "6px", palette.RowHeightStrutUri, ExecutionTraceAssetStore.RowHitHeightDip);

        // Row primary label (+ inline semantic pill badge, 3x transparent DirectWrite PNG -> 100% click pass-through!)
        var rowTitleMaxWidth = (!string.IsNullOrEmpty(rightMetaExpr) || pillAsset is not null) ? 490 : 560;
        var (rowTitleAsset, rowTitleAltText) = BuildRowTitleLabelAsset(store, palette.IsDark, row, rowTitleMaxWidth);
        var rowTitleAltExpr = data.Add(rowTitleAltText);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", rowTitleAsset.Uri);
        tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{rowTitleAsset.WidthDip}px"));
        tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{rowTitleAsset.HeightDip}px"));
        tw.WriteString("horizontalAlignment", "left");
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", rowTitleAltExpr);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        // Optional right-aligned subtle metadata / duration (3x transparent DirectWrite PNG -> 100% click pass-through!)
        if (!string.IsNullOrEmpty(rightMetaText) && !string.IsNullOrEmpty(rightMetaExpr))
        {
            var metaColor = ChartColor.FromHex(palette.IsDark ? "#868692" : "#6B7280");
            var rightMetaAsset = store.GetTextLineAsset(
                [new TraceTextRun(rightMetaText!, metaColor, Bold: false, Monospace: rightMetaMonospace, FontSize: rightMetaMonospace ? 11.2f : 11.4f)],
                palette.IsDark,
                maxWidthDip: 180);

            WriteSpacerColumn(tw, "8px");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", rightMetaAsset.Uri);
            tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{rightMetaAsset.WidthDip}px"));
            tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{rightMetaAsset.HeightDip}px"));
            tw.WriteString("horizontalAlignment", "right");
            tw.WriteString("spacing", "none");
            tw.WriteString("altText", rightMetaExpr);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        // Optional animated running / error status pill badge
        if (pillAsset is not null)
        {
            WriteSpacerColumn(tw, "8px");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", pillAsset.Uri);
            tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{pillAsset.WidthDip}px"));
            tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{pillAsset.HeightDip}px"));
            tw.WriteString("altText", string.Empty);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        // Optional expand/collapse row chevron (10x10 inside 12px column, aligned flush under header chevron!)
        if (isExpandable)
        {
            WriteSpacerColumn(tw, "10px");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "12px");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", isRowExpanded ? palette.RowChevronUpUri : palette.RowChevronDownUri);
            tw.WriteString("width", "10px");
            tw.WriteString("height", "10px");
            tw.WriteString("altText", rowToggleTitle);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        WriteSpacerColumn(tw, "4px");

        tw.WriteEndArray(); // inner row columns
        tw.WriteEndObject(); // inner row ColumnSet

        tw.WriteEndArray(); // clickable Container items
        tw.WriteEndObject(); // clickable Container

        tw.WriteEndArray(); // rounded clip Container items
        tw.WriteEndObject(); // rounded clip Container

        tw.WriteEndArray(); // right wrapper column items
        tw.WriteEndObject(); // right wrapper column

        tw.WriteEndArray(); // outer row columns
        tw.WriteEndObject(); // outer row ColumnSet

        // Expanded inline detail drawer (native recessed emphasis Container, aligned flush with hover pill!)
        if (isExpandable && isRowExpanded)
        {
            WriteExpandedRowDrawer(tw, data, row, opts);
        }
    }

    private static (TracePillAsset Asset, string PlainAltText) BuildRowTitleLabelAsset(
        ExecutionTraceAssetStore store,
        bool isDark,
        ExecutionTraceDisplayRow row,
        int maxWidthDip)
    {
        var primary = row.PrimaryNode;
        var primaryColor = ChartColor.FromHex(isDark ? "#EDEDf2" : "#18181B");
        var secondaryColor = ChartColor.FromHex(isDark ? "#D4D4DC" : "#27272A");
        var subtleColor = ChartColor.FromHex(isDark ? "#9E9EAA" : "#52525B");
        var mutedColor = ChartColor.FromHex(isDark ? "#787886" : "#71717A");
        var emeraldColor = ChartColor.FromHex(isDark ? "#34D399" : "#059669");
        var accentColor = ChartColor.FromHex(isDark ? "#60A5FA" : "#2563EB");
        var amberColor = ChartColor.FromHex(isDark ? "#E6B33D" : "#B45309");
        var errorColor = ChartColor.FromHex(isDark ? "#F87171" : "#DC2626");

        switch (row.Kind)
        {
            case ExecutionTraceDisplayRowKind.Thinking:
            {
                var badgeLabel = CoreStrings.TraceDeepThinkingLabel;
                var headline = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : ExecutionTraceHelper.ExtractThinkingHeadline(primary.DetailText, primary.Status == ExecutionTraceStatus.Running);
                var runs = new TraceTextRun[]
                {
                    new(headline, secondaryColor, Bold: false, Monospace: false, FontSize: 12.0f),
                };
                return (
                    store.GetTextLineAsset(
                        runs,
                        isDark,
                        maxWidthDip,
                        leadingBadge: new TraceInlineBadge(badgeLabel, TraceInlineBadgeVariant.Purple)),
                    $"{badgeLabel} · {headline}");
            }

            case ExecutionTraceDisplayRowKind.WebSearch:
            {
                var engineTag = !string.IsNullOrWhiteSpace(primary.EngineName)
                    ? primary.EngineName!.Trim()
                    : CoreStrings.TraceDefaultSearchTag;
                var rawQuery = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : CoreStrings.ToolShortName("web_search");
                var displayQuery = CoreStrings.TraceQuoteQuery(ExecutionTraceHelper.TruncateVisualWidth(rawQuery, 76));
                var runs = new TraceTextRun[]
                {
                    new(displayQuery, primaryColor, Bold: true, Monospace: false, FontSize: 12.0f),
                };
                return (
                    store.GetTextLineAsset(
                        runs,
                        isDark,
                        maxWidthDip,
                        leadingBadge: new TraceInlineBadge(engineTag, TraceInlineBadgeVariant.Cyan)),
                    $"{engineTag} {rawQuery}");
            }

            case ExecutionTraceDisplayRowKind.GroupedWebFetchFailure:
            case ExecutionTraceDisplayRowKind.WebFetch when row.Status is ExecutionTraceStatus.Timeout or ExecutionTraceStatus.Failed:
            {
                var failedCount = Math.Max(1, row.GroupedNodes.Count);
                var isTimeout = row.Status == ExecutionTraceStatus.Timeout;
                var titleText = isTimeout
                    ? CoreStrings.TraceSkippedTimeoutWebpages(failedCount)
                    : CoreStrings.TraceSkippedFailedWebpages(failedCount);

                var hostsRaw = ExecutionTraceHelper.FormatGroupedHostsLabel(row.GroupedNodes);
                var hostsClean = hostsRaw.Trim('(', ')', ' ');
                var timeoutSec = ExecutionTraceHelper.ResolveGroupedTimeoutSeconds(row.GroupedNodes);
                var durSuffix = isTimeout && timeoutSec > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{timeoutSec}s")
                    : ExecutionTraceHelper.FormatDurationSeconds(primary.ElapsedMs);

                var metaParts = new List<string>(2);
                if (!string.IsNullOrWhiteSpace(hostsClean))
                {
                    metaParts.Add(hostsClean);
                }

                if (!string.IsNullOrWhiteSpace(durSuffix))
                {
                    metaParts.Add(durSuffix);
                }

                var metaText = string.Join(" · ", metaParts);
                var runs = new List<TraceTextRun>(2)
                {
                    new(titleText, isTimeout ? amberColor : errorColor, Bold: false, Monospace: false, FontSize: 12.0f),
                };
                if (!string.IsNullOrWhiteSpace(metaText))
                {
                    runs.Add(new("  " + metaText, mutedColor, Bold: false, Monospace: true, FontSize: 11.2f));
                }

                var alt = string.IsNullOrWhiteSpace(metaText) ? titleText : $"{titleText} {metaText}";
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), alt);
            }

            case ExecutionTraceDisplayRowKind.WebFetch:
            {
                var host = !string.IsNullOrWhiteSpace(primary.Host)
                    ? primary.Host!
                    : ExecutionTraceHelper.NormalizeHost(primary.Url ?? primary.Summary);
                var hostDisplay = string.IsNullOrWhiteSpace(host) ? (primary.Summary ?? "webpage") : host;
                var isRunning = row.Status == ExecutionTraceStatus.Running;
                var verb = isRunning ? CoreStrings.TracePillReading : CoreStrings.TracePillRead;
                var runs = new TraceTextRun[]
                {
                    new(verb + "  ", subtleColor, Bold: false, Monospace: false, FontSize: 12.0f),
                    new(hostDisplay, isRunning ? accentColor : emeraldColor, Bold: false, Monospace: true, FontSize: 11.8f),
                };
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), $"{verb} {hostDisplay}");
            }

            case ExecutionTraceDisplayRowKind.TodoTool:
            {
                var rawSummary = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : (primary.ToolName ?? CoreStrings.TodoToolTag);
                var displaySummary = ExecutionTraceHelper.TruncateVisualWidth(rawSummary, 58);
                var runs = new TraceTextRun[]
                {
                    new(displaySummary, secondaryColor, Bold: false, Monospace: false, FontSize: 12.0f),
                };
                return (
                    store.GetTextLineAsset(
                        runs,
                        isDark,
                        maxWidthDip,
                        leadingBadge: new TraceInlineBadge(CoreStrings.TodoToolTag, TraceInlineBadgeVariant.Emerald)),
                    $"{CoreStrings.TodoToolTag} {rawSummary}");
            }

            default:
            {
                var rawSummary = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : (primary.ToolName ?? CoreStrings.TodoToolTag);
                var displaySummary = ExecutionTraceHelper.TruncateVisualWidth(rawSummary, 58);
                var runs = new TraceTextRun[]
                {
                    new(displaySummary, secondaryColor, Bold: false, Monospace: false, FontSize: 12.0f),
                };
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), rawSummary);
            }
        }
    }

    private static void WriteExpandedRowDrawer(
        Utf8JsonWriter tw,
        DataBag data,
        ExecutionTraceDisplayRow row,
        ExecutionTraceCardOptions opts)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteSpacerColumn(tw, "24px"); // aligns drawer flush with clickable row pill (4px + 16px + 4px)

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");

        FluentCardBuilder.WriteFluentContainerStart(
            tw,
            style: "emphasis",
            roundedCorners: true,
            showBorder: true,
            bleed: false,
            spacing: "none");

        WriteDrawerBodyContent(tw, data, row, opts);

        FluentCardBuilder.WriteFluentContainerEnd(tw);

        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteDrawerBodyContent(
        Utf8JsonWriter tw,
        DataBag data,
        ExecutionTraceDisplayRow row,
        ExecutionTraceCardOptions opts)
    {
        var primary = row.PrimaryNode;

        switch (row.Kind)
        {
            case ExecutionTraceDisplayRowKind.Thinking:
            {
                var raw = (primary.DetailText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    WriteSubtleBodyLine(tw, data.Add(CoreStrings.TraceThinkingRunningFallback));
                    return;
                }

                var isTruncated = opts.MaxThinkingBodyChars > 0 && raw.Length > opts.MaxThinkingBodyChars;
                var shown = isTruncated ? raw[^opts.MaxThinkingBodyChars..] : raw;

                if (isTruncated)
                {
                    tw.WriteStartObject();
                    tw.WriteString("type", "RichTextBlock");
                    tw.WriteString("spacing", "none");
                    tw.WriteStartArray("inlines");
                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", data.Add(CoreStrings.ReasoningPanelTruncatedNotice(shown.Length, raw.Length)));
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
                tw.WriteString("text", data.Add(shown));
                tw.WriteString("size", "small");
                tw.WriteBoolean("isSubtle", true);
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();

                // Inline copy action for thinking trace
                tw.WriteStartObject();
                tw.WriteString("type", "RichTextBlock");
                tw.WriteString("horizontalAlignment", "right");
                tw.WriteString("spacing", "small");
                tw.WriteStartArray("inlines");
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", data.Add(CoreStrings.ReasoningPanelCopyAllAction));
                tw.WriteString("size", "small");
                tw.WriteString("color", "accent");
                WriteSelectSubmitAction(
                    tw,
                    CoreStrings.ReasoningPanelCopyAllAction,
                    ActionCopyThinking,
                    extraData: new Dictionary<string, string>(1) { ["rowId"] = row.RowId });
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();
                break;
            }

            case ExecutionTraceDisplayRowKind.WebSearch:
            {
                if (!string.IsNullOrWhiteSpace(primary.ErrorMessage))
                {
                    WriteErrorBodyLine(tw, data.Add(primary.ErrorMessage!));
                    return;
                }

                var hits = primary.SearchHits;
                if (hits is null || hits.Count == 0)
                {
                    WriteSubtleBodyLine(tw, data.Add(CoreStrings.TraceNoSearchHitsDetail));
                    return;
                }

                for (var h = 0; h < hits.Count; h++)
                {
                    var hit = hits[h];
                    var check = SafeLinkPolicy.ValidateLink(hit.Url);
                    var host = !string.IsNullOrWhiteSpace(hit.Host) ? hit.Host! : ExecutionTraceHelper.NormalizeHost(hit.Url);

                    tw.WriteStartObject();
                    tw.WriteString("type", "RichTextBlock");
                    tw.WriteString("spacing", h == 0 ? "none" : "small");
                    tw.WriteStartArray("inlines");

                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", string.Create(CultureInfo.InvariantCulture, $"{h + 1}. "));
                    tw.WriteString("fontType", "monospace");
                    tw.WriteString("size", "small");
                    tw.WriteBoolean("isSubtle", true);
                    tw.WriteEndObject();

                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", data.Add(hit.Title));
                    tw.WriteString("size", "small");
                    if (check.IsAllowed && !string.IsNullOrWhiteSpace(check.NormalizedUrl))
                    {
                        tw.WriteString("color", "accent");
                        WriteSelectOpenUrlAction(tw, $"{hit.Title}\n{check.NormalizedUrl}", check.NormalizedUrl);
                    }

                    tw.WriteEndObject();

                    if (!string.IsNullOrWhiteSpace(host))
                    {
                        tw.WriteStartObject();
                        tw.WriteString("type", "TextRun");
                        tw.WriteString("text", data.Add($"  ·  {host}"));
                        tw.WriteString("fontType", "monospace");
                        tw.WriteString("size", "small");
                        tw.WriteBoolean("isSubtle", true);
                        tw.WriteEndObject();
                    }

                    if (!string.IsNullOrWhiteSpace(hit.Snippet))
                    {
                        tw.WriteStartObject();
                        tw.WriteString("type", "TextRun");
                        tw.WriteString("text", data.Add($"\n{hit.Snippet}"));
                        tw.WriteString("size", "small");
                        tw.WriteBoolean("isSubtle", true);
                        tw.WriteEndObject();
                    }

                    tw.WriteEndArray();
                    tw.WriteEndObject();
                }

                break;
            }

            case ExecutionTraceDisplayRowKind.GroupedWebFetchFailure:
            case ExecutionTraceDisplayRowKind.WebFetch when row.Status is ExecutionTraceStatus.Timeout or ExecutionTraceStatus.Failed:
            {
                for (var g = 0; g < row.GroupedNodes.Count; g++)
                {
                    var item = row.GroupedNodes[g];
                    var host = !string.IsNullOrWhiteSpace(item.Host) ? item.Host! : ExecutionTraceHelper.NormalizeHost(item.Url);
                    var dur = ExecutionTraceHelper.FormatDurationSeconds(item.ElapsedMs);
                    var reason = !string.IsNullOrWhiteSpace(item.ErrorMessage)
                        ? item.ErrorMessage!
                        : (item.Status == ExecutionTraceStatus.Timeout
                            ? CoreStrings.TracePillTimeout(item.TimeoutSeconds)
                            : CoreStrings.TracePillFailed);

                    var check = !string.IsNullOrWhiteSpace(item.Url)
                        ? SafeLinkPolicy.ValidateLink(item.Url)
                        : null;

                    tw.WriteStartObject();
                    tw.WriteString("type", "RichTextBlock");
                    tw.WriteString("spacing", g == 0 ? "none" : "small");
                    tw.WriteStartArray("inlines");

                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", "• ");
                    tw.WriteString("size", "small");
                    tw.WriteString("color", item.Status == ExecutionTraceStatus.Timeout ? "warning" : "attention");
                    tw.WriteEndObject();

                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", data.Add(string.IsNullOrWhiteSpace(host) ? (item.Url ?? "webpage") : host));
                    tw.WriteString("fontType", "monospace");
                    tw.WriteString("size", "small");
                    if (check is { IsAllowed: true } && !string.IsNullOrWhiteSpace(check.NormalizedUrl))
                    {
                        tw.WriteString("color", "accent");
                        WriteSelectOpenUrlAction(tw, check.NormalizedUrl, check.NormalizedUrl);
                    }

                    tw.WriteEndObject();

                    var suffix = string.IsNullOrEmpty(dur) ? $"  ·  {reason}" : $"  ·  {reason}  ·  {dur}";
                    tw.WriteStartObject();
                    tw.WriteString("type", "TextRun");
                    tw.WriteString("text", data.Add(suffix));
                    tw.WriteString("size", "small");
                    tw.WriteBoolean("isSubtle", true);
                    tw.WriteEndObject();

                    tw.WriteEndArray();
                    tw.WriteEndObject();
                }

                break;
            }

            default:
            {
                var detail = !string.IsNullOrWhiteSpace(primary.DetailText)
                    ? primary.DetailText!
                    : (!string.IsNullOrWhiteSpace(primary.ErrorMessage)
                        ? primary.ErrorMessage!
                        : (primary.Url ?? primary.Summary ?? string.Empty));
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    if (row.Status == ExecutionTraceStatus.Failed && string.IsNullOrWhiteSpace(primary.DetailText))
                    {
                        WriteErrorBodyLine(tw, data.Add(detail));
                    }
                    else
                    {
                        WriteSubtleBodyLine(tw, data.Add(detail));
                    }
                }

                if (!string.IsNullOrWhiteSpace(primary.Url))
                {
                    var check = SafeLinkPolicy.ValidateLink(primary.Url);
                    if (check.IsAllowed && !string.IsNullOrWhiteSpace(check.NormalizedUrl))
                    {
                        tw.WriteStartObject();
                        tw.WriteString("type", "RichTextBlock");
                        tw.WriteString("spacing", "small");
                        tw.WriteStartArray("inlines");
                        tw.WriteStartObject();
                        tw.WriteString("type", "TextRun");
                        tw.WriteString("text", data.Add(check.NormalizedUrl));
                        tw.WriteString("fontType", "monospace");
                        tw.WriteString("size", "small");
                        tw.WriteString("color", "accent");
                        WriteSelectOpenUrlAction(tw, check.NormalizedUrl, check.NormalizedUrl);
                        tw.WriteEndObject();
                        tw.WriteEndArray();
                        tw.WriteEndObject();
                    }
                }

                break;
            }
        }
    }

    private static TraceSpineIconKind ResolveSpineIconKind(ExecutionTraceDisplayRow row)
    {
        var primary = row.PrimaryNode;
        return row.Kind switch
        {
            ExecutionTraceDisplayRowKind.Thinking => TraceSpineIconKind.Thinking,
            ExecutionTraceDisplayRowKind.WebSearch => row.Status == ExecutionTraceStatus.Failed
                ? TraceSpineIconKind.Error
                : TraceSpineIconKind.WebSearch,
            ExecutionTraceDisplayRowKind.GroupedWebFetchFailure => row.Status == ExecutionTraceStatus.Timeout
                ? TraceSpineIconKind.WarningTimeout
                : TraceSpineIconKind.Error,
            ExecutionTraceDisplayRowKind.WebFetch => row.Status switch
            {
                ExecutionTraceStatus.Running => TraceSpineIconKind.WebFetchRunning,
                ExecutionTraceStatus.Timeout => TraceSpineIconKind.WarningTimeout,
                ExecutionTraceStatus.Failed => TraceSpineIconKind.Error,
                _ => TraceSpineIconKind.WebFetchDone,
            },
            ExecutionTraceDisplayRowKind.TodoTool => primary.ToolName?.ToLowerInvariant() switch
            {
                "search_todos" => TraceSpineIconKind.TodoList,
                "update_todo" => TraceSpineIconKind.TodoEdit,
                _ => TraceSpineIconKind.TodoCheck,
            },
            _ => row.Status == ExecutionTraceStatus.Failed
                ? TraceSpineIconKind.Error
                : TraceSpineIconKind.GenericTool,
        };
    }

    private static bool IsRowExpandable(ExecutionTraceDisplayRow row) => row.Kind switch
    {
        ExecutionTraceDisplayRowKind.Thinking => true,
        ExecutionTraceDisplayRowKind.WebSearch => true,
        ExecutionTraceDisplayRowKind.GroupedWebFetchFailure => true,
        ExecutionTraceDisplayRowKind.WebFetch => row.Status is ExecutionTraceStatus.Timeout or ExecutionTraceStatus.Failed,
        ExecutionTraceDisplayRowKind.TodoTool => true,
        _ => true,
    };

    private static (string? RightMetaText, bool RightMetaMonospace, TracePillAsset? Pill) ResolveRightSide(
        ExecutionTraceAssetStore store,
        ExecutionTraceDisplayRow row,
        bool isDark,
        bool animateStaticPill)
    {
        var primary = row.PrimaryNode;
        var dur = ExecutionTraceHelper.FormatDurationSeconds(primary.ElapsedMs);

        switch (row.Kind)
        {
            case ExecutionTraceDisplayRowKind.Thinking:
                return row.Status == ExecutionTraceStatus.Running
                    ? (null, true, store.GetRunningPill(CoreStrings.TracePillThinking, TracePillVariant.Purple, isDark))
                    : (string.IsNullOrEmpty(dur) ? null : dur, true, null);

            case ExecutionTraceDisplayRowKind.WebSearch:
                if (row.Status == ExecutionTraceStatus.Running)
                {
                    return (null, true, store.GetRunningPill(CoreStrings.TracePillSearching, TracePillVariant.Blue, isDark));
                }

                if (row.Status == ExecutionTraceStatus.Failed)
                {
                    return (string.IsNullOrEmpty(dur) ? null : dur, true, store.GetStaticPill(CoreStrings.TracePillFailed, TracePillVariant.Red, isDark, animateStaticPill));
                }

                var parts = new List<string>(2)
                {
                    CoreStrings.TraceSearchHitsCount(primary.ResultCount),
                };
                if (!string.IsNullOrEmpty(dur))
                {
                    parts.Add(dur);
                }

                return (string.Join(" · ", parts), true, null);

            case ExecutionTraceDisplayRowKind.GroupedWebFetchFailure:
            case ExecutionTraceDisplayRowKind.WebFetch when row.Status is ExecutionTraceStatus.Timeout or ExecutionTraceStatus.Failed:
                return (CoreStrings.TraceDetailsMetaLabel, false, null);

            case ExecutionTraceDisplayRowKind.WebFetch:
                return row.Status == ExecutionTraceStatus.Running
                    ? (null, true, store.GetRunningPill(CoreStrings.TracePillReading, TracePillVariant.Blue, isDark))
                    : (string.IsNullOrEmpty(dur) ? null : dur, true, null);

            case ExecutionTraceDisplayRowKind.TodoTool:
            {
                if (row.Status == ExecutionTraceStatus.Running)
                {
                    return (null, true, store.GetRunningPill(CoreStrings.TracePillRunning, TracePillVariant.Blue, isDark));
                }

                var label = !string.IsNullOrWhiteSpace(primary.StatusLabel)
                    ? primary.StatusLabel!
                    : (row.Status == ExecutionTraceStatus.Failed ? CoreStrings.TracePillFailed : CoreStrings.TracePillDone);
                var variant = row.Status == ExecutionTraceStatus.Failed
                    ? TracePillVariant.Amber
                    : (string.Equals(primary.ToolName, "search_todos", StringComparison.OrdinalIgnoreCase)
                        ? TracePillVariant.Blue
                        : TracePillVariant.Emerald);
                return (string.IsNullOrEmpty(dur) ? null : dur, true, store.GetStaticPill(label, variant, isDark, animateStaticPill));
            }

            default:
            {
                if (row.Status == ExecutionTraceStatus.Running)
                {
                    return (null, true, store.GetRunningPill(CoreStrings.TracePillRunning, TracePillVariant.Blue, isDark));
                }

                var label = !string.IsNullOrWhiteSpace(primary.StatusLabel)
                    ? primary.StatusLabel!
                    : (row.Status == ExecutionTraceStatus.Failed ? CoreStrings.TracePillFailed : CoreStrings.TracePillDone);
                var variant = row.Status == ExecutionTraceStatus.Failed ? TracePillVariant.Red : TracePillVariant.Emerald;
                return (string.IsNullOrEmpty(dur) ? null : dur, true, store.GetStaticPill(label, variant, isDark, animateStaticPill));
            }
        }
    }

    private static void WriteHeightStrutColumn(Utf8JsonWriter tw, string columnWidthPx, string strutUri, int heightPx)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", columnWidthPx);
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", strutUri);
        tw.WriteString("width", "1px");
        tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{heightPx}px"));
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", string.Empty);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteSubtleBodyLine(Utf8JsonWriter tw, string textExpr)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", textExpr);
        tw.WriteString("size", "small");
        tw.WriteBoolean("isSubtle", true);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteErrorBodyLine(Utf8JsonWriter tw, string textExpr)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", textExpr);
        tw.WriteString("size", "small");
        tw.WriteString("color", "attention");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteSpacerColumn(Utf8JsonWriter tw, string widthPx)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", widthPx);
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteSelectSubmitAction(
        Utf8JsonWriter tw,
        string title,
        string actionName,
        IReadOnlyDictionary<string, string>? extraData = null)
    {
        tw.WriteStartObject("selectAction");
        tw.WriteString("type", "Action.Submit");
        tw.WriteString("title", title);
        tw.WriteString("associatedInputs", "none");
        tw.WriteStartObject("data");
        tw.WriteString("action", actionName);
        if (extraData is not null)
        {
            foreach (var (k, v) in extraData)
            {
                tw.WriteString(k, v);
            }
        }

        tw.WriteEndObject();
        tw.WriteEndObject();
    }

    private static void WriteSelectOpenUrlAction(Utf8JsonWriter tw, string title, string safeUrl)
    {
        tw.WriteStartObject("selectAction");
        tw.WriteString("type", "Action.OpenUrl");
        tw.WriteString("title", title);
        tw.WriteString("url", safeUrl);
        tw.WriteEndObject();
    }

    private static string SerializeData(DataBag data)
    {
        var buffer = new ArrayBufferWriter<byte>(Math.Max(256, data.Entries.Count * 48));
        using (var dw = new Utf8JsonWriter(buffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            for (var i = 0; i < data.Entries.Count; i++)
            {
                var (key, value) = data.Entries[i];
                dw.WriteString(key, value);
            }

            dw.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
