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
    bool AnimateHeaderCompletion = false);

public sealed record ExecutionTraceCardPayload(
    string TemplateJson,
    string DataJson,
    ExecutionTraceHeaderSummary Header,
    IReadOnlyList<ExecutionTraceDisplayRow> Rows,
    bool IsCardExpanded);

/// <summary>
/// Builds a lightweight, native-chrome Adaptive Card 1.5 unified Thinking &amp; Tool Execution
/// Timeline card:
/// - Native <c>emphasis</c> rounded bordered card surface &amp; native <c>separator</c> divider (zero async <c>backgroundImage</c> tiles)
/// - Full-height rounded interactive hover bars (34px header, 32px timeline rows) with balanced 4-side padding
/// - Official rasterized platform logos for all supported search engines (Bing, DuckDuckGo, Tavily, Brave, Google/Serper, Bocha, SearXNG) with magnifier fallback
/// - Play-once smooth entrance &amp; completion animations (rail draw, dot pop/ripple, icon slide-up + scale-in, pill sheen sweep)
/// - Zero text underlines on header/row titles (<c>selectAction</c> attached only to enclosing containers)
/// - All dynamic text isolated in <c>DataJson</c> (<c>RichTextBlock</c>/<c>TextRun</c> only) with strict <see cref="SafeLinkPolicy"/>.
/// </summary>
public static class ExecutionTraceCardBuilder
{
    public const string ActionToggleCard = "toggle_trace_card";
    public const string ActionToggleRow = "toggle_trace_row";
    public const string ActionCopyThinking = "copy_trace_thinking";

    private sealed class DataBag
    {
        public List<(string Key, string Value)> Entries { get; } = [];
        private int _counter;

        public string Add(string value)
        {
            var key = string.Create(CultureInfo.InvariantCulture, $"v{_counter++}");
            Entries.Add((key, value ?? string.Empty));
            return string.Create(CultureInfo.InvariantCulture, $"${{{key}}}");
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
            FluentCardBuilder.WriteFluentContainerStart(
                tw,
                style: "emphasis",
                roundedCorners: true,
                showBorder: true,
                bleed: false);

            // 1. Full-height (34px) rounded clickable Header bar
            WriteHeaderRow(tw, data, store, palette, header, opts.IsCardExpanded, opts.AnimateHeaderCompletion);

            // 2. Expanded timeline body (native 1px separator + vertical connected rows)
            if (opts.IsCardExpanded && displayRows.Count > 0)
            {
                WriteTimelineBody(tw, data, store, palette, displayRows, opts);
            }

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new ExecutionTraceCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: SerializeData(data),
            Header: header,
            Rows: displayRows,
            IsCardExpanded: opts.IsCardExpanded);
    }

    private static void WriteHeaderRow(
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
        var titleColor = ChartColor.FromHex(palette.IsDark ? "#F0F0F4" : "#18181B");
        var subtleColor = ChartColor.FromHex(palette.IsDark ? "#8E8E98" : "#6B7280");
        var titleAsset = store.GetTextLineAsset(
            [new TraceTextRun(header.TitleText, titleColor, Bold: true, Monospace: false, FontSize: 12.4f)],
            palette.IsDark,
            maxWidthDip: 560);
        var elapsedAsset = !string.IsNullOrEmpty(header.ElapsedText)
            ? store.GetTextLineAsset(
                [new TraceTextRun(header.ElapsedText, subtleColor, Bold: false, Monospace: true, FontSize: 11.4f)],
                palette.IsDark,
                maxWidthDip: 96)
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

        // Full-height 34px rounded hover target (spacing="none" required whenever selectAction is present)
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("minHeight", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.HeaderHitHeightDip}px"));
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteBoolean("roundedCorners", true);
        tw.WriteString("spacing", "none");
        WriteSelectSubmitAction(tw, toggleTitle, ActionToggleCard);
        tw.WriteStartArray("items");

        // [8px left pad + 1x34 transparent height strut | 16px icon (x=8..24, center=16px!) | 8px spacer | stretch title (x=32px!) | 8px | auto elapsed | 10px | 12px chevron | 8px right pad]
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteHeightStrutColumn(tw, "8px", palette.HeaderHeightStrutUri, ExecutionTraceAssetStore.HeaderHitHeightDip);

        // 16x16 animated spinner / status icon (center x = 8 + 8 = 16px -> dead-center over timeline rail!)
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
        tw.WriteString("altText", string.Empty);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "8px");

        // Header title (3x transparent DirectWrite PNG -> 100% click pass-through to Container.selectAction, zero underline!)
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

        // Header collapse/expand chevron (12x12, right edge at W - 8px -> flush with row chevrons!)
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
        tw.WriteString("altText", toggleTitle);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "8px");

        tw.WriteEndArray(); // columns
        tw.WriteEndObject(); // ColumnSet

        tw.WriteEndArray(); // header container items
        tw.WriteEndObject(); // header container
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
        tw.WriteString("spacing", "small");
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

        var dotColor = ResolveDotColor(row);
        var dotUri = store.GetTimelineDotUri(
            dotColor,
            hasTopRail,
            hasBottomRail,
            isActivePulse,
            palette.IsDark,
            animateEntrance: isEntering,
            animateCompletion: isJustCompleted);
        var iconUri = ResolveRowIconUri(store, palette, row, animateEntrance: isEntering);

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

        var (rightMetaText, pillAsset) = ResolveRightSide(
            store,
            row,
            palette.IsDark,
            animateStaticPill: isEntering || isJustCompleted);
        var rightMetaExpr = !string.IsNullOrWhiteSpace(rightMetaText) ? data.Add(rightMetaText!) : null;
        var rowToggleTitle = CoreStrings.TraceToggleRowTooltip(isRowExpanded);
        var rowActionData = isExpandable
            ? new Dictionary<string, string>(1) { ["rowId"] = row.RowId }
            : null;

        // Outer row ColumnSet (34px tall):
        // [8px left pad | 16px rail+dot (center x=16px!) | 2px gap | stretch clickable 32px rounded row pill (x=26..W)]
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteSpacerColumn(tw, "8px");

        // Left 16px timeline rail + dot column (center x = 8 + 8 = 16px -> dead-center beneath header spinner!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RailColumnWidthDip}px"));
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");

        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", dotUri);
        tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RailColumnWidthDip}px"));
        tw.WriteString("height", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RailRowHeightDip}px"));
        tw.WriteString("spacing", "none");
        tw.WriteString("altText", string.Empty);
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "2px");

        // Right column hosting the full-height 32px rounded interactive hover pill
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");

        // Rounded 32px clickable row Container matching design screenshot hover pill!
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("minHeight", string.Create(CultureInfo.InvariantCulture, $"{ExecutionTraceAssetStore.RowHitHeightDip}px"));
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteBoolean("roundedCorners", true);
        tw.WriteString("spacing", "none");
        if (isExpandable)
        {
            WriteSelectSubmitAction(tw, rowToggleTitle, ActionToggleRow, extraData: rowActionData);
        }
        else if (directOpenUrl is not null)
        {
            WriteSelectOpenUrlAction(tw, directOpenTooltip ?? directOpenUrl, directOpenUrl);
        }

        tw.WriteStartArray("items");

        // [6px left pad + 1x32 transparent height strut | 16px icon (x=26+6=32px!) | 7px | stretch title | 8px | auto meta | 8px | auto pill | 10px | 12px chevron | 8px right pad]
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteHeightStrutColumn(tw, "6px", palette.RowHeightStrutUri, ExecutionTraceAssetStore.RowHitHeightDip);

        // 16x16 row icon (starts at x = 32px -> dead-flush with header title!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "16px");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", iconUri);
        tw.WriteString("width", "16px");
        tw.WriteString("height", "16px");
        tw.WriteString("altText", string.Empty);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteSpacerColumn(tw, "7px");

        // Row primary label + subtle subtitle (3x transparent DirectWrite PNG -> 100% click pass-through, zero underline!)
        var rowTitleMaxWidth = (!string.IsNullOrEmpty(rightMetaExpr) || pillAsset is not null) ? 430 : 540;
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

        // Optional right-aligned monospace metadata / duration (3x transparent DirectWrite PNG -> 100% click pass-through!)
        if (!string.IsNullOrEmpty(rightMetaText) && !string.IsNullOrEmpty(rightMetaExpr))
        {
            var metaColor = ChartColor.FromHex(palette.IsDark ? "#8E8E98" : "#6B7280");
            var rightMetaAsset = store.GetTextLineAsset(
                [new TraceTextRun(rightMetaText!, metaColor, Bold: false, Monospace: true, FontSize: 11.4f)],
                palette.IsDark,
                maxWidthDip: 210);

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

        // Optional custom outlined status pill badge (static transparent PNG or smooth entrance/running GIF)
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

        WriteSpacerColumn(tw, "8px");

        tw.WriteEndArray(); // inner row columns
        tw.WriteEndObject(); // inner row ColumnSet

        tw.WriteEndArray(); // clickable Container items
        tw.WriteEndObject(); // clickable Container

        tw.WriteEndArray(); // right wrapper column items
        tw.WriteEndObject(); // right wrapper column

        tw.WriteEndArray(); // outer row columns
        tw.WriteEndObject(); // outer row ColumnSet

        // Expanded inline detail drawer (native recessed default Container, aligned flush with hover pill!)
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
        var primaryColor = ChartColor.FromHex(isDark ? "#ECECF0" : "#18181B");
        var secondaryColor = ChartColor.FromHex(isDark ? "#D4D4D8" : "#27272A");
        var subtleColor = ChartColor.FromHex(isDark ? "#9494A0" : "#6B7280");
        var mutedColor = ChartColor.FromHex(isDark ? "#71717A" : "#71717A");
        var accentColor = ChartColor.FromHex(isDark ? "#93C5FD" : "#2563EB");

        switch (row.Kind)
        {
            case ExecutionTraceDisplayRowKind.Thinking:
            {
                var label = CoreStrings.TraceDeepThinkingLabel;
                var headline = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : ExecutionTraceHelper.ExtractThinkingHeadline(primary.DetailText, primary.Status == ExecutionTraceStatus.Running);
                var runs = new TraceTextRun[]
                {
                    new(label, secondaryColor, Bold: false, Monospace: false, FontSize: 12.2f),
                    new("  ·  ", mutedColor, Bold: false, Monospace: false, FontSize: 12.2f),
                    new(headline, subtleColor, Bold: false, Monospace: false, FontSize: 12.2f),
                };
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), $"{label} · {headline}");
            }

            case ExecutionTraceDisplayRowKind.WebSearch:
            {
                var rawQuery = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : CoreStrings.ToolShortName("web_search");
                var displayQuery = ExecutionTraceHelper.TruncateVisualWidth(rawQuery, 68);
                var runs = new TraceTextRun[]
                {
                    new(displayQuery, primaryColor, Bold: true, Monospace: false, FontSize: 12.2f),
                };
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), rawQuery);
            }

            case ExecutionTraceDisplayRowKind.GroupedWebFetchFailure:
            {
                var allTimeout = row.Status == ExecutionTraceStatus.Timeout;
                var titleText = allTimeout
                    ? CoreStrings.TraceGroupedWebTimeoutTitle(row.GroupedNodes.Count)
                    : CoreStrings.TraceGroupedWebFailedTitle(row.GroupedNodes.Count);
                var hostsText = ExecutionTraceHelper.FormatGroupedHostsLabel(row.GroupedNodes);
                var runs = new List<TraceTextRun>(3)
                {
                    new(titleText, subtleColor, Bold: false, Monospace: false, FontSize: 12.2f),
                };
                if (!string.IsNullOrWhiteSpace(hostsText))
                {
                    runs.Add(new(" ", mutedColor, Bold: false, Monospace: false, FontSize: 12.2f));
                    runs.Add(new(hostsText, mutedColor, Bold: false, Monospace: true, FontSize: 11.4f));
                }

                var alt = string.IsNullOrWhiteSpace(hostsText) ? titleText : $"{titleText} {hostsText}";
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), alt);
            }

            case ExecutionTraceDisplayRowKind.WebFetch:
            {
                var host = !string.IsNullOrWhiteSpace(primary.Host)
                    ? primary.Host!
                    : ExecutionTraceHelper.NormalizeHost(primary.Url ?? primary.Summary);
                var hostDisplay = string.IsNullOrWhiteSpace(host) ? (primary.Summary ?? "webpage") : host;
                var isRunning = row.Status == ExecutionTraceStatus.Running;
                var runs = new TraceTextRun[]
                {
                    new(hostDisplay, isRunning ? accentColor : subtleColor, Bold: false, Monospace: true, FontSize: 11.8f),
                };
                return (store.GetTextLineAsset(runs, isDark, maxWidthDip), hostDisplay);
            }

            default:
            {
                var rawSummary = !string.IsNullOrWhiteSpace(primary.Summary)
                    ? primary.Summary!
                    : (primary.ToolName ?? CoreStrings.TodoToolTag);
                var displaySummary = ExecutionTraceHelper.TruncateVisualWidth(rawSummary, 60);
                var runs = new TraceTextRun[]
                {
                    new(displaySummary, secondaryColor, Bold: false, Monospace: false, FontSize: 12.2f),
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

        WriteSpacerColumn(tw, "26px"); // aligns drawer flush with clickable row pill (8px + 16px + 2px)

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");

        FluentCardBuilder.WriteFluentContainerStart(
            tw,
            style: "default",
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

    private static TraceDotColor ResolveDotColor(ExecutionTraceDisplayRow row) => row.Kind switch
    {
        ExecutionTraceDisplayRowKind.Thinking => TraceDotColor.Purple,
        ExecutionTraceDisplayRowKind.WebSearch => row.Status == ExecutionTraceStatus.Failed ? TraceDotColor.Red : TraceDotColor.Cyan,
        ExecutionTraceDisplayRowKind.GroupedWebFetchFailure => row.Status == ExecutionTraceStatus.Timeout ? TraceDotColor.Amber : TraceDotColor.Red,
        ExecutionTraceDisplayRowKind.WebFetch => row.Status switch
        {
            ExecutionTraceStatus.Running => TraceDotColor.Blue,
            ExecutionTraceStatus.Timeout => TraceDotColor.Amber,
            ExecutionTraceStatus.Failed => TraceDotColor.Red,
            _ => TraceDotColor.Emerald,
        },
        ExecutionTraceDisplayRowKind.TodoTool => row.Status switch
        {
            ExecutionTraceStatus.Running => TraceDotColor.Blue,
            ExecutionTraceStatus.Failed => TraceDotColor.Amber,
            _ => TraceDotColor.Emerald,
        },
        _ => row.Status switch
        {
            ExecutionTraceStatus.Running => TraceDotColor.Blue,
            ExecutionTraceStatus.Failed => TraceDotColor.Red,
            _ => TraceDotColor.Emerald,
        },
    };

    private static string ResolveRowIconUri(
        ExecutionTraceAssetStore store,
        ExecutionTracePalette palette,
        ExecutionTraceDisplayRow row,
        bool animateEntrance)
    {
        var primary = row.PrimaryNode;
        return row.Kind switch
        {
            ExecutionTraceDisplayRowKind.Thinking => row.Status == ExecutionTraceStatus.Running
                ? palette.SparkleActiveGifUri
                : palette.SparkleIconUri,
            ExecutionTraceDisplayRowKind.WebSearch => store.GetSearchEngineIconUri(
                primary.EngineId,
                primary.EngineName,
                palette.IsDark,
                animateEntrance: animateEntrance),
            ExecutionTraceDisplayRowKind.GroupedWebFetchFailure => row.Status == ExecutionTraceStatus.Timeout
                ? (animateEntrance ? palette.ClockIconEnterGifUri : palette.ClockIconUri)
                : (animateEntrance ? palette.ErrorIconEnterGifUri : palette.ErrorIconUri),
            ExecutionTraceDisplayRowKind.WebFetch when row.Status == ExecutionTraceStatus.Timeout =>
                animateEntrance ? palette.ClockIconEnterGifUri : palette.ClockIconUri,
            ExecutionTraceDisplayRowKind.WebFetch when row.Status == ExecutionTraceStatus.Failed =>
                animateEntrance ? palette.ErrorIconEnterGifUri : palette.ErrorIconUri,
            ExecutionTraceDisplayRowKind.WebFetch => store.GetDomainMonogramUri(
                ExecutionTraceHelper.ExtractMonogramLetter(primary.Host ?? primary.Url ?? primary.Summary),
                primary.Host ?? primary.Url,
                palette.IsDark,
                animateEntrance: animateEntrance),
            ExecutionTraceDisplayRowKind.TodoTool => primary.ToolName?.ToLowerInvariant() switch
            {
                "search_todos" => animateEntrance ? palette.TodoSearchIconEnterGifUri : palette.TodoSearchIconUri,
                "update_todo" => animateEntrance ? palette.TodoEditIconEnterGifUri : palette.TodoEditIconUri,
                _ => animateEntrance ? palette.TodoDoneIconEnterGifUri : palette.TodoDoneIconUri,
            },
            _ => row.Status == ExecutionTraceStatus.Failed
                ? (animateEntrance ? palette.ErrorIconEnterGifUri : palette.ErrorIconUri)
                : (animateEntrance ? palette.ToolGenericIconEnterGifUri : palette.ToolGenericIconUri),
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

    private static (string? RightMetaText, TracePillAsset? Pill) ResolveRightSide(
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
                    ? (null, store.GetRunningPill(CoreStrings.TracePillThinking, TracePillVariant.Purple, isDark))
                    : (string.IsNullOrEmpty(dur) ? null : dur, null);

            case ExecutionTraceDisplayRowKind.WebSearch:
                if (row.Status == ExecutionTraceStatus.Running)
                {
                    return (null, store.GetRunningPill(CoreStrings.TracePillSearching, TracePillVariant.Blue, isDark));
                }

                if (row.Status == ExecutionTraceStatus.Failed)
                {
                    return (string.IsNullOrEmpty(dur) ? null : dur, store.GetStaticPill(CoreStrings.TracePillFailed, TracePillVariant.Red, isDark, animateStaticPill));
                }

                var parts = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(primary.EngineName))
                {
                    parts.Add(primary.EngineName!);
                }

                parts.Add(CoreStrings.TraceSearchHitsCount(primary.ResultCount));
                if (!string.IsNullOrEmpty(dur))
                {
                    parts.Add(dur);
                }

                return (string.Join(" · ", parts), null);

            case ExecutionTraceDisplayRowKind.GroupedWebFetchFailure:
            {
                var timeoutSec = ExecutionTraceHelper.ResolveGroupedTimeoutSeconds(row.GroupedNodes);
                var label = row.Status == ExecutionTraceStatus.Timeout
                    ? CoreStrings.TracePillTimeout(timeoutSec)
                    : CoreStrings.TracePillFailed;
                var variant = row.Status == ExecutionTraceStatus.Timeout
                    ? TracePillVariant.Amber
                    : TracePillVariant.Red;
                return (null, store.GetStaticPill(label, variant, isDark, animateStaticPill));
            }

            case ExecutionTraceDisplayRowKind.WebFetch:
                return row.Status switch
                {
                    ExecutionTraceStatus.Running => (null, store.GetRunningPill(CoreStrings.TracePillReading, TracePillVariant.Blue, isDark)),
                    ExecutionTraceStatus.Timeout => (null, store.GetStaticPill(CoreStrings.TracePillTimeout(primary.TimeoutSeconds), TracePillVariant.Amber, isDark, animateStaticPill)),
                    ExecutionTraceStatus.Failed => (string.IsNullOrEmpty(dur) ? null : dur, store.GetStaticPill(CoreStrings.TracePillFailed, TracePillVariant.Red, isDark, animateStaticPill)),
                    _ => (string.IsNullOrEmpty(dur) ? null : dur, store.GetStaticPill(CoreStrings.TracePillRead, TracePillVariant.Emerald, isDark, animateStaticPill)),
                };

            case ExecutionTraceDisplayRowKind.TodoTool:
            {
                if (row.Status == ExecutionTraceStatus.Running)
                {
                    return (null, store.GetRunningPill(CoreStrings.TracePillRunning, TracePillVariant.Blue, isDark));
                }

                var label = !string.IsNullOrWhiteSpace(primary.StatusLabel)
                    ? primary.StatusLabel!
                    : (row.Status == ExecutionTraceStatus.Failed ? CoreStrings.TracePillFailed : CoreStrings.TracePillDone);
                var variant = row.Status == ExecutionTraceStatus.Failed
                    ? TracePillVariant.Amber
                    : (string.Equals(primary.ToolName, "search_todos", StringComparison.OrdinalIgnoreCase)
                        ? TracePillVariant.Blue
                        : TracePillVariant.Emerald);
                return (string.IsNullOrEmpty(dur) ? null : dur, store.GetStaticPill(label, variant, isDark, animateStaticPill));
            }

            default:
            {
                if (row.Status == ExecutionTraceStatus.Running)
                {
                    return (null, store.GetRunningPill(CoreStrings.TracePillRunning, TracePillVariant.Blue, isDark));
                }

                var label = !string.IsNullOrWhiteSpace(primary.StatusLabel)
                    ? primary.StatusLabel!
                    : (row.Status == ExecutionTraceStatus.Failed ? CoreStrings.TracePillFailed : CoreStrings.TracePillDone);
                var variant = row.Status == ExecutionTraceStatus.Failed ? TracePillVariant.Red : TracePillVariant.Emerald;
                return (string.IsNullOrEmpty(dur) ? null : dur, store.GetStaticPill(label, variant, isDark, animateStaticPill));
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
