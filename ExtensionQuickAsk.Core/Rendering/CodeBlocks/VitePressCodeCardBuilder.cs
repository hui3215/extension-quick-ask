using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering.CodeBlocks;

public sealed record VitePressCodeCardOptions(
    bool IsDark = true,
    bool DefaultShowLineNumbers = true,
    int CollapseThresholdLines = VitePressCodeCardBuilder.DefaultCollapseThresholdLines,
    VitePressNativeAssetStore? AssetStore = null)
{
    public static VitePressCodeCardOptions Default { get; } = new();
}

public sealed record VitePressCodeCardPayload(
    string TemplateJson,
    string DataJson,
    string CleanCode,
    string LanguageLabel,
    int LineCount,
    bool IsCollapsible,
    bool IsCodeGroup,
    int ActiveTabIndex,
    int BandCount);

/// <summary>
/// Builds 1:1 VitePress Mac-styled pure-native Adaptive Card 1.5 code blocks and multi-tab code groups.
/// Zero Direct2D Canvas and zero rasterized code text:
/// - 9-slice 8px rounded corners + 1px crisp card border + 4-layer bottom drop shadow + exact #161618/#F6F6F7 surface
/// - Exact 12x12px native WinUI XAML Ellipses (#FF5F56/#FFBD2E/#27C93F or #FC625D/#FDBC40/#35CD4B) at 20px pitch
/// - Continuous 1px native vertical line-number divider &amp; 1px horizontal header divider (works even when host separator=0)
/// - Clickable VitePress underline tabs (Column.selectAction + 2px #10B981 active underline + crisp 16x16 tool icons)
/// - Sleek 28x28 VitePress rounded copy icon button (Image.selectAction) and borderless ToggleVisibility expand/collapse bar
/// - 14px (size="medium") VitePress Shiki-mapped high-contrast syntax colors on directly selectable WinUI RichTextBlock
/// </summary>
public static class VitePressCodeCardBuilder
{
    public const int DefaultCollapseThresholdLines = 24;

    private const string CollapseTailContainerId = "code_tail";
    private const string ExpandBarId = "code_expand_bar";
    private const string CollapseBarId = "code_collapse_bar";

    // Exact VitePress Mac traffic-light hex colors
    private const string SingleDotRed = "#FF5F56";
    private const string SingleDotYellow = "#FFBD2E";
    private const string SingleDotGreen = "#27C93F";
    private const string ChromeDotRed = "#FC625D";
    private const string ChromeDotYellow = "#FDBC40";
    private const string ChromeDotGreen = "#35CD4B";

    private sealed record CodeBand(
        CodeLineEffect BandEffect,
        List<CodeBlockLineModel> Lines);

    private sealed class DataAccumulator
    {
        public List<(string Key, string Value)> Entries { get; } = [];
        private int _tokenCounter;
        private int _gutterCounter;

        public void Set(string key, string value) => Entries.Add((key, value));

        public string AddToken(string text)
        {
            var key = string.Create(CultureInfo.InvariantCulture, $"t{_tokenCounter++}");
            Entries.Add((key, text));
            return string.Create(CultureInfo.InvariantCulture, $"${{{key}}}");
        }

        public string AddGutter(string text)
        {
            var key = string.Create(CultureInfo.InvariantCulture, $"g{_gutterCounter++}");
            Entries.Add((key, text));
            return string.Create(CultureInfo.InvariantCulture, $"${{{key}}}");
        }
    }

    public static VitePressCodeCardPayload BuildSingle(
        ParsedCodeBlockDocument doc,
        VitePressCodeCardOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var opts = options ?? VitePressCodeCardOptions.Default;
        var store = opts.AssetStore ?? VitePressNativeAssetStore.Default;
        var assets = store.GetPalette(opts.IsDark);

        var showLineNumbers = doc.ResolveShowLineNumbers(opts.DefaultShowLineNumbers);
        var hasTitle = !string.IsNullOrWhiteSpace(doc.Fence.Title);
        var isCollapsible = opts.CollapseThresholdLines > 0 && doc.LineCount > opts.CollapseThresholdLines;

        var headLines = isCollapsible
            ? doc.Lines.Take(opts.CollapseThresholdLines).ToList()
            : doc.Lines.ToList();
        var tailLines = isCollapsible
            ? doc.Lines.Skip(opts.CollapseThresholdLines).ToList()
            : [];

        var headBands = GroupLinesIntoBands(headLines);
        var tailBands = tailLines.Count > 0 ? GroupLinesIntoBands(tailLines) : [];
        var hasAnyEffectBand = headBands.Any(static b => b.BandEffect != CodeLineEffect.None) ||
                               tailBands.Any(static b => b.BandEffect != CodeLineEffect.None);
        var lineNumColWidth = ComputeLineNumberColumnWidth(doc);

        var data = new DataAccumulator();
        var langBadge = !string.IsNullOrWhiteSpace(doc.Fence.DisplayLangBadge)
            ? doc.Fence.DisplayLangBadge
            : doc.LanguageLabel;
        data.Set("langBadge", langBadge);

        string? titleIconUri = null;
        if (hasTitle)
        {
            var iconKey = VitePressCodeParser.ResolveIconKey(doc.Fence.Title, doc.ResolvedLanguageId);
            titleIconUri = store.GetFileIconUri(iconKey);
            data.Set("title", doc.Fence.Title!);
        }

        var templateBuffer = new ArrayBufferWriter<byte>(Math.Max(2048, doc.CleanCode.Length * 4));
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);

            // Outer wrapper (no container style -> 0px padding, crisp 9-slice frame)
            FluentCardBuilder.WriteFluentContainerStart(tw, style: string.Empty, roundedCorners: false, showBorder: false);

            // 1. Top 10px 9-slice rounded border cap
            WriteTopRoundedCap(tw, assets, useHeaderSurface: hasTitle);

            // 2. Header section
            if (hasTitle)
            {
                WriteTitledHeaderRow(tw, assets, titleIconUri!);
                WriteHorizontalDividerRow(tw, assets);
            }
            else
            {
                WriteSingleMacTopRow(tw, assets);
            }

            // 3. Code body section (bordered left/right 1px, emphasis palette for bright #2E89FC accent)
            WriteBorderedCodeBodyStart(tw, assets);
            WriteBandCollection(
                tw,
                data,
                assets,
                headBands,
                showLineNumbers,
                hasAnyEffectBand,
                doc.HasFocusedLines,
                lineNumColWidth);

            if (isCollapsible && tailBands.Count > 0)
            {
                WriteCollapsibleTailAndBars(
                    tw,
                    data,
                    assets,
                    tailBands,
                    doc.LineCount,
                    opts.CollapseThresholdLines,
                    showLineNumbers,
                    hasAnyEffectBand,
                    doc.HasFocusedLines,
                    lineNumColWidth);
            }

            WriteBorderedCodeBodyEnd(tw, assets);

            // 4. Bottom 10px 9-slice rounded border cap + 4-layer soft elevation drop shadow
            WriteBottomRoundedCapAndShadow(tw, assets);

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new VitePressCodeCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: SerializeData(data),
            CleanCode: doc.CleanCode,
            LanguageLabel: doc.LanguageLabel,
            LineCount: doc.LineCount,
            IsCollapsible: isCollapsible,
            IsCodeGroup: false,
            ActiveTabIndex: 0,
            BandCount: headBands.Count + tailBands.Count);
    }

    public static VitePressCodeCardPayload BuildCodeGroup(
        IReadOnlyList<CodeGroupTabItem> tabs,
        int activeTabIndex,
        VitePressCodeCardOptions? options = null,
        string? resolvedImageFileUri = null)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        if (tabs.Count == 0)
        {
            throw new ArgumentException("Code group must contain at least one tab.", nameof(tabs));
        }

        var opts = options ?? VitePressCodeCardOptions.Default;
        var store = opts.AssetStore ?? VitePressNativeAssetStore.Default;
        var assets = store.GetPalette(opts.IsDark);

        var clampedIdx = Math.Clamp(activeTabIndex, 0, tabs.Count - 1);
        var activeTab = tabs[clampedIdx];
        var activeDoc = activeTab.CodeBlock;
        var data = new DataAccumulator();

        var cleanCode = activeDoc?.CleanCode ?? string.Empty;
        var lineCount = activeDoc?.LineCount ?? 0;
        var langLabel = activeDoc?.LanguageLabel ?? activeTab.TabTitle;
        var isCollapsible = activeDoc is not null &&
                            opts.CollapseThresholdLines > 0 &&
                            activeDoc.LineCount > opts.CollapseThresholdLines;

        var totalBands = 0;
        var badgeText = activeDoc is not null
            ? (!string.IsNullOrWhiteSpace(activeDoc.Fence.DisplayLangBadge)
                ? activeDoc.Fence.DisplayLangBadge
                : activeDoc.LanguageLabel)
            : "img";
        data.Set("langBadge", badgeText);

        for (var i = 0; i < tabs.Count; i++)
        {
            data.Set(string.Create(CultureInfo.InvariantCulture, $"tab{i}"), tabs[i].TabTitle);
        }

        var hasResolvedImage = activeTab.IsImageTab && !string.IsNullOrWhiteSpace(resolvedImageFileUri);
        if (activeTab.IsImageTab)
        {
            var alt = !string.IsNullOrWhiteSpace(activeTab.ImageAltText)
                ? activeTab.ImageAltText!
                : activeTab.TabTitle;
            data.Set("imgAlt", alt);
            if (hasResolvedImage)
            {
                data.Set("imgUrl", resolvedImageFileUri!);
            }
            else
            {
                data.Set("imgFallback", CoreStrings.CodeBlockImageTabUnavailable(alt));
                if (!string.IsNullOrWhiteSpace(activeTab.ImageUrl))
                {
                    data.Set("imgSource", activeTab.ImageUrl!);
                }
            }
        }

        var templateBuffer = new ArrayBufferWriter<byte>(Math.Max(2560, (cleanCode.Length * 4) + (tabs.Count * 320)));
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: string.Empty, roundedCorners: false, showBorder: false);

            // 1. Top 10px rounded header cap
            WriteTopRoundedCap(tw, assets, useHeaderSurface: true);

            // 2. Code-group Mac dots + VitePress underline tab strip
            WriteCodeGroupHeaderRow(tw, store, assets, tabs, clampedIdx, activeDoc is not null, hasResolvedImage);
            WriteHorizontalDividerRow(tw, assets);

            // 3. Active tab body
            WriteBorderedCodeBodyStart(tw, assets);
            if (activeDoc is not null)
            {
                var showLineNumbers = activeDoc.ResolveShowLineNumbers(opts.DefaultShowLineNumbers);
                var headLines = isCollapsible
                    ? activeDoc.Lines.Take(opts.CollapseThresholdLines).ToList()
                    : activeDoc.Lines.ToList();
                var tailLines = isCollapsible
                    ? activeDoc.Lines.Skip(opts.CollapseThresholdLines).ToList()
                    : [];

                var headBands = GroupLinesIntoBands(headLines);
                var tailBands = tailLines.Count > 0 ? GroupLinesIntoBands(tailLines) : [];
                totalBands = headBands.Count + tailBands.Count;
                var hasAnyEffectBand = headBands.Any(static b => b.BandEffect != CodeLineEffect.None) ||
                                       tailBands.Any(static b => b.BandEffect != CodeLineEffect.None);
                var lineNumColWidth = ComputeLineNumberColumnWidth(activeDoc);

                WriteBandCollection(
                    tw,
                    data,
                    assets,
                    headBands,
                    showLineNumbers,
                    hasAnyEffectBand,
                    activeDoc.HasFocusedLines,
                    lineNumColWidth);

                if (isCollapsible && tailBands.Count > 0)
                {
                    WriteCollapsibleTailAndBars(
                        tw,
                        data,
                        assets,
                        tailBands,
                        activeDoc.LineCount,
                        opts.CollapseThresholdLines,
                        showLineNumbers,
                        hasAnyEffectBand,
                        activeDoc.HasFocusedLines,
                        lineNumColWidth);
                }
            }
            else if (activeTab.IsImageTab)
            {
                WriteNativeImageTabBody(tw, hasResolvedImage, !string.IsNullOrWhiteSpace(activeTab.ImageUrl));
            }

            WriteBorderedCodeBodyEnd(tw, assets);

            // 4. Bottom 10px rounded cap + soft drop shadow
            WriteBottomRoundedCapAndShadow(tw, assets);

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        return new VitePressCodeCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: SerializeData(data),
            CleanCode: cleanCode,
            LanguageLabel: langLabel,
            LineCount: lineCount,
            IsCollapsible: isCollapsible,
            IsCodeGroup: true,
            ActiveTabIndex: clampedIdx,
            BandCount: totalBands);
    }

    private static void WriteTopRoundedCap(Utf8JsonWriter tw, VitePressAssetPalette assets, bool useHeaderSurface)
    {
        var tl = useHeaderSurface ? assets.TopLeftHeaderCornerUri : assets.TopLeftBodyCornerUri;
        var tr = useHeaderSurface ? assets.TopRightHeaderCornerUri : assets.TopRightBodyCornerUri;
        var fill = useHeaderSurface ? assets.HeaderFillUri : assets.BodyFillUri;

        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        // Left 10x10 corner cap
        WriteFixedCornerColumn(tw, tl);

        // Middle 1px top border + 9px interior fill
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        WriteColorStripContainer(tw, assets.BorderUri, minHeightPx: 1);
        WriteColorStripContainer(tw, fill, minHeightPx: 9);
        tw.WriteEndArray();
        tw.WriteEndObject();

        // Right 10x10 corner cap
        WriteFixedCornerColumn(tw, tr);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteBottomRoundedCapAndShadow(Utf8JsonWriter tw, VitePressAssetPalette assets)
    {
        // Bottom 10px rounded border cap
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteFixedCornerColumn(tw, assets.BottomLeftBodyCornerUri);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        WriteColorStripContainer(tw, assets.BodyFillUri, minHeightPx: 9);
        WriteColorStripContainer(tw, assets.BorderUri, minHeightPx: 1);
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteFixedCornerColumn(tw, assets.BottomRightBodyCornerUri);

        tw.WriteEndArray();
        tw.WriteEndObject();

        // 4-layer feathered elevation drop shadow directly beneath the bottom border
        WriteShadowFeatherRow(tw, assets.Shadow1Uri, insetPx: 4);
        WriteShadowFeatherRow(tw, assets.Shadow2Uri, insetPx: 6);
        WriteShadowFeatherRow(tw, assets.Shadow3Uri, insetPx: 8);
        WriteShadowFeatherRow(tw, assets.Shadow4Uri, insetPx: 10);
    }

    private static void WriteShadowFeatherRow(Utf8JsonWriter tw, string shadowSwatchUri, int insetPx)
    {
        var insetWidth = string.Create(CultureInfo.InvariantCulture, $"{insetPx}px");
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteEmptySpacerColumn(tw, insetWidth);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        WriteColorStripContainer(tw, shadowSwatchUri, minHeightPx: 1);
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteEmptySpacerColumn(tw, insetWidth);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteFixedCornerColumn(Utf8JsonWriter tw, string cornerUri)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "10px");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", cornerUri);
        tw.WriteString("width", "10px");
        tw.WriteString("height", "10px");
        tw.WriteString("spacing", "none");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteHorizontalDividerRow(Utf8JsonWriter tw, VitePressAssetPalette assets) =>
        WriteColorStripContainer(tw, assets.BorderUri, minHeightPx: 1);

    private static void WriteSingleMacTopRow(Utf8JsonWriter tw, VitePressAssetPalette assets)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        // Interior top strip (no emphasis padding so Mac dots sit at exact Y=12px, X=12px!)
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        WriteBackgroundImage(tw, assets.BodyFillUri);
        tw.WriteStartArray("items");

        WriteVerticalSpacer(tw, 2);

        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteEmptySpacerColumn(tw, "11px");

        // Mac 3 crisp 12x12px native XAML Ellipses at exact 20px pitch
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        WriteMacEllipses(tw, assets.TransparentUri, useChromePalette: false);
        tw.WriteEndArray();
        tw.WriteEndObject();

        // Right-aligned subtle lowercase language tag
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "default");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        WriteSubtleLangBadge(tw);
        tw.WriteEndArray();
        tw.WriteEndObject();

        // Compact 26x26 VitePress rounded copy icon button (selectAction on Column -> 0 negative margin bleed)
        WriteEmptySpacerColumn(tw, "8px");
        WriteCopyIconButtonColumn(tw, assets.CopyButtonUri);

        WriteEmptySpacerColumn(tw, "11px");

        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteTitledHeaderRow(Utf8JsonWriter tw, VitePressAssetPalette assets, string titleIconUri)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        WriteBackgroundImage(tw, assets.HeaderFillUri);
        tw.WriteStartArray("items");

        WriteVerticalSpacer(tw, 2);

        // Row 1: Mac dots + subtle lang tag + sleek copy icon
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteEmptySpacerColumn(tw, "11px");

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        WriteMacEllipses(tw, assets.TransparentUri, useChromePalette: true);
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "default");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        WriteSubtleLangBadge(tw);
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteEmptySpacerColumn(tw, "8px");
        WriteCopyIconButtonColumn(tw, assets.CopyButtonUri);

        WriteEmptySpacerColumn(tw, "11px");

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteVerticalSpacer(tw, 8);

        // Row 2: 16x16 colorful filetype icon + bold 14px filename
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteEmptySpacerColumn(tw, "14px");

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", titleIconUri);
        tw.WriteString("width", "16px");
        tw.WriteString("height", "16px");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "default");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", "${title}");
        tw.WriteString("size", "default");
        tw.WriteString("weight", "bolder");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteEmptySpacerColumn(tw, "12px");

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteVerticalSpacer(tw, 10);

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteCodeGroupHeaderRow(
        Utf8JsonWriter tw,
        VitePressNativeAssetStore store,
        VitePressAssetPalette assets,
        IReadOnlyList<CodeGroupTabItem> tabs,
        int activeTabIndex,
        bool isCodeTab,
        bool hasResolvedImage)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        WriteBackgroundImage(tw, assets.HeaderFillUri);
        tw.WriteStartArray("items");

        WriteVerticalSpacer(tw, 2);

        // Row 1: Mac dots + subtle active lang badge + contextual Copy / Open Image button
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteEmptySpacerColumn(tw, "11px");

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        WriteMacEllipses(tw, assets.TransparentUri, useChromePalette: true);
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "default");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        WriteSubtleLangBadge(tw);
        tw.WriteEndArray();
        tw.WriteEndObject();

        if (isCodeTab)
        {
            WriteEmptySpacerColumn(tw, "8px");
            WriteCopyIconButtonColumn(tw, assets.CopyButtonUri);
        }
        else if (hasResolvedImage)
        {
            WriteEmptySpacerColumn(tw, "8px");
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", CoreStrings.CodeBlockOpenImageAction);
            tw.WriteString("size", "small");
            tw.WriteString("color", "good");
            WriteSelectSubmitAction(tw, CoreStrings.CodeBlockOpenImageAction, "open_image");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            WriteSelectSubmitAction(tw, CoreStrings.CodeBlockOpenImageAction, "open_image");
            tw.WriteEndObject();
        }

        WriteEmptySpacerColumn(tw, "11px");

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteVerticalSpacer(tw, 8);

        // Row 2: Authentic VitePress underline tab strip (Column.selectAction + 14x14 tool icons + 2px #10B981 active bar)
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteEmptySpacerColumn(tw, "12px");

        for (var i = 0; i < tabs.Count; i++)
        {
            if (i > 0)
            {
                WriteEmptySpacerColumn(tw, "16px");
            }

            var tab = tabs[i];
            var isActive = i == activeTabIndex;
            var iconUri = store.GetFileIconUri(tab.IconKey);
            var tabExpr = string.Create(CultureInfo.InvariantCulture, $"${{tab{i}}}");
            var tabActionData = new Dictionary<string, string>(1)
            {
                ["tab"] = i.ToString(CultureInfo.InvariantCulture),
            };
            // Explicit non-Default foreground ("light" on Dark, "dark" on Light) preserves crisp
            // VitePress white/charcoal tab colors inside WinUI Hyperlink (TextHelpers.h line 148).
            var tabTextColor = assets.IsDark ? "light" : "dark";

            // Keep spacing="none" on every clickable tab Column so ActionHelpers.WrapInTouchTarget
            // applies identical 0px padding/margin to every tab hit-target.
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("items");

            // Tab icon + label
            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("columns");

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", iconUri);
            tw.WriteString("width", "14px");
            tw.WriteString("height", "14px");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("spacing", "small");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", tabExpr);
            tw.WriteString("size", "default");
            tw.WriteString("color", tabTextColor);
            if (isActive)
            {
                tw.WriteString("weight", "bolder");
            }
            else
            {
                tw.WriteBoolean("isSubtle", true);
            }

            // Attach matching selectAction on TextRun so clicking directly on the tab text
            // triggers WinUI Hyperlink.Click instead of being swallowed by RichTextBlock selection.
            WriteSelectSubmitAction(tw, title: tab.TabTitle, actionName: "select_tab", extraData: tabActionData);

            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray();
            tw.WriteEndObject();

            // 6px gap then 2px VitePress #10B981 active underline sitting flush on the horizontal divider
            WriteVerticalSpacer(tw, 6);
            if (isActive)
            {
                WriteColorStripContainer(tw, assets.BrandGreenUri, minHeightPx: 2);
            }
            else
            {
                WriteVerticalSpacer(tw, 2);
            }

            tw.WriteEndArray(); // items

            WriteSelectSubmitAction(tw, title: tab.TabTitle, actionName: "select_tab", extraData: tabActionData);

            tw.WriteEndObject(); // Column (tab)
        }

        // Trailing spacer column so tabs left-align naturally
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    /// <summary>
    /// Renders the 3 iconic Mac traffic-light circles as 100% native WinUI XAML Ellipses
    /// (Image style="person" + exact hex backgroundColor + 12x12px + 8px gap = 20px exact VitePress pitch).
    /// </summary>
    private static void WriteMacEllipses(Utf8JsonWriter tw, string transparentUri, bool useChromePalette)
    {
        var red = useChromePalette ? ChromeDotRed : SingleDotRed;
        var yellow = useChromePalette ? ChromeDotYellow : SingleDotYellow;
        var green = useChromePalette ? ChromeDotGreen : SingleDotGreen;

        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteSingleDotColumn(tw, transparentUri, red, spacing: "none");
        WriteSingleDotColumn(tw, transparentUri, yellow, spacing: "default");
        WriteSingleDotColumn(tw, transparentUri, green, spacing: "default");

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteSingleDotColumn(Utf8JsonWriter tw, string transparentUri, string hexColor, string spacing)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteString("spacing", spacing);
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", transparentUri);
        tw.WriteString("style", "person");
        tw.WriteString("backgroundColor", hexColor);
        tw.WriteString("width", "12px");
        tw.WriteString("height", "12px");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteSubtleLangBadge(Utf8JsonWriter tw)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("horizontalAlignment", "right");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", "${langBadge}");
        tw.WriteString("size", "small");
        tw.WriteBoolean("isSubtle", true);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteCopyIconButtonColumn(Utf8JsonWriter tw, string copyButtonUri)
    {
        // Attach selectAction to the Column (fullWidth=false) with spacing="none" so WinUI
        // ActionHelpers.WrapInTouchTarget adds 0px negative margin and never clips the right border.
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "auto");
        tw.WriteString("spacing", "none");
        tw.WriteString("verticalContentAlignment", "center");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", copyButtonUri);
        tw.WriteString("width", "26px");
        tw.WriteString("height", "26px");
        tw.WriteString("altText", CoreStrings.CodeBlockCopyTooltip);
        tw.WriteEndObject();
        tw.WriteEndArray();
        WriteSelectSubmitAction(tw, CoreStrings.CodeBlockCopyButton, "copy", CoreStrings.CodeBlockCopyTooltip);
        tw.WriteEndObject();
    }

    private static void WriteBorderedCodeBodyStart(Utf8JsonWriter tw, VitePressAssetPalette assets)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        // Main code surface Column: style="emphasis" unlocks bright #2E89FC sky-blue accent palette
        // on all CmdPal versions while backgroundImage fills 100% edge-to-edge with exact VitePress surface.
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteString("style", "emphasis");
        WriteBackgroundImage(tw, assets.BodyFillUnderEmphasisUri);
        tw.WriteStartArray("items");
    }

    private static void WriteBorderedCodeBodyEnd(Utf8JsonWriter tw, VitePressAssetPalette assets)
    {
        tw.WriteEndArray(); // items
        tw.WriteEndObject(); // main body Column

        WriteVerticalBorderColumn(tw, assets.BorderUri);

        tw.WriteEndArray(); // columns
        tw.WriteEndObject(); // ColumnSet
    }

    private static void WriteNativeImageTabBody(Utf8JsonWriter tw, bool hasResolvedImage, bool hasSourceUrl)
    {
        if (hasResolvedImage)
        {
            tw.WriteStartObject();
            tw.WriteString("type", "Image");
            tw.WriteString("url", "${imgUrl}");
            tw.WriteString("altText", "${imgAlt}");
            tw.WriteString("size", "stretch");
            tw.WriteEndObject();
            return;
        }

        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteStartArray("inlines");

        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", "${imgFallback}");
        tw.WriteString("size", "small");
        tw.WriteBoolean("isSubtle", true);
        tw.WriteEndObject();

        if (hasSourceUrl)
        {
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "\n");
            tw.WriteEndObject();

            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${imgSource}");
            tw.WriteString("fontType", "monospace");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteEndObject();
        }

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteCollapsibleTailAndBars(
        Utf8JsonWriter tw,
        DataAccumulator data,
        VitePressAssetPalette assets,
        List<CodeBand> tailBands,
        int totalLines,
        int collapseThresholdLines,
        bool showLineNumbers,
        bool hasAnyEffectBand,
        bool hasFocusedLines,
        string lineNumColWidth)
    {
        // Hidden tail container (native Action.ToggleVisibility, zero IPC round-trip)
        FluentCardBuilder.WriteFluentContainerStart(
            tw,
            style: string.Empty,
            roundedCorners: false,
            showBorder: false,
            id: CollapseTailContainerId,
            isVisible: false,
            spacing: "none");

        WriteBandCollection(
            tw,
            data,
            assets,
            tailBands,
            showLineNumbers,
            hasAnyEffectBand,
            hasFocusedLines,
            lineNumColWidth);

        FluentCardBuilder.WriteFluentContainerEnd(tw);

        var hiddenLineCount = Math.Max(1, totalLines - collapseThresholdLines);

        // Breathing gap above toggle bar so ActionHelpers fullWidth touch target never overlaps line 24
        WriteVerticalSpacer(tw, 8);

        // Sleek VitePress centered green expand link bar (no clunky Windows button chrome)
        WriteToggleLinkBar(
            tw,
            assets,
            id: ExpandBarId,
            isVisible: true,
            expandOnClick: true,
            label: CoreStrings.CodeBlockExpandAll(hiddenLineCount, totalLines));

        // Matching collapse bar shown once expanded
        WriteToggleLinkBar(
            tw,
            assets,
            id: CollapseBarId,
            isVisible: false,
            expandOnClick: false,
            label: CoreStrings.CodeBlockCollapseAction);
    }

    private static void WriteToggleLinkBar(
        Utf8JsonWriter tw,
        VitePressAssetPalette assets,
        string id,
        bool isVisible,
        bool expandOnClick,
        string label)
    {
        // spacing="none" keeps vertical touch-target margin 0px while fullWidth=true horizontally
        // stretches the divider + hover area seamlessly across the body column on both 0.13 and main.
        // Matching explicit (idempotent) Action.ToggleVisibility on BOTH TextRun and Container ensures
        // clicking directly on the text OR any surrounding whitespace reliably expands/collapses.
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("id", id);
        if (!isVisible)
        {
            tw.WriteBoolean("isVisible", false);
        }

        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");

        WriteColorStripContainer(tw, assets.BorderUri, minHeightPx: 1);
        WriteVerticalSpacer(tw, 6);

        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("horizontalAlignment", "center");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", label);
        tw.WriteString("size", "small");
        tw.WriteString("color", "good");
        tw.WriteString("weight", "bolder");
        WriteToggleCodeTailSelectAction(tw, label, expandOnClick);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray(); // items

        WriteToggleCodeTailSelectAction(tw, label, expandOnClick);

        tw.WriteEndObject();
    }

    private static void WriteToggleCodeTailSelectAction(Utf8JsonWriter tw, string title, bool expandOnClick)
    {
        tw.WriteStartObject("selectAction");
        tw.WriteString("type", "Action.ToggleVisibility");
        tw.WriteString("title", title);
        tw.WriteStartArray("targetElements");

        tw.WriteStartObject();
        tw.WriteString("elementId", CollapseTailContainerId);
        tw.WriteBoolean("isVisible", expandOnClick);
        tw.WriteEndObject();

        tw.WriteStartObject();
        tw.WriteString("elementId", ExpandBarId);
        tw.WriteBoolean("isVisible", !expandOnClick);
        tw.WriteEndObject();

        tw.WriteStartObject();
        tw.WriteString("elementId", CollapseBarId);
        tw.WriteBoolean("isVisible", expandOnClick);
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteBandCollection(
        Utf8JsonWriter tw,
        DataAccumulator data,
        VitePressAssetPalette assets,
        List<CodeBand> bands,
        bool showLineNumbers,
        bool hasAnyEffectBand,
        bool hasFocusedLines,
        string lineNumColWidth)
    {
        for (var i = 0; i < bands.Count; i++)
        {
            var band = bands[i];
            var (bandBgUri, accentBarUri) = ResolveBandSwatches(band.BandEffect, assets);
            if (!string.IsNullOrEmpty(bandBgUri))
            {
                // Semantic highlight/diff/warning/error band with NO container style so:
                // 1) parent emphasis palette (#2E89FC sky-blue accent) is inherited directly,
                // 2) containerBorder.Padding stays 0px (zero vertical gap between consecutive bands),
                // 3) exact 3px accent bar + 6px spacer matches normal bands across CmdPal 0.13 (8px) & main (12px).
                tw.WriteStartObject();
                tw.WriteString("type", "Container");
                tw.WriteString("spacing", "none");
                WriteBackgroundImage(tw, bandBgUri);
                tw.WriteStartArray("items");

                tw.WriteStartObject();
                tw.WriteString("type", "ColumnSet");
                tw.WriteString("spacing", "none");
                tw.WriteStartArray("columns");

                // 3px colored left accent edge strip spanning full band height
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "3px");
                tw.WriteString("height", "stretch");
                tw.WriteString("spacing", "none");
                WriteBackgroundImage(tw, accentBarUri!);
                tw.WriteStartArray("items");
                tw.WriteEndArray();
                tw.WriteEndObject();

                WriteEmptySpacerColumn(tw, "6px");

                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "stretch");
                tw.WriteString("spacing", "none");
                tw.WriteStartArray("items");
                WriteBandColumns(tw, data, assets, band, showLineNumbers, hasAnyEffectBand, hasFocusedLines, lineNumColWidth);
                tw.WriteEndArray();
                tw.WriteEndObject();

                WriteEmptySpacerColumn(tw, "6px");

                tw.WriteEndArray();
                tw.WriteEndObject();

                tw.WriteEndArray();
                tw.WriteEndObject();
            }
            else
            {
                // Normal band: identical 3px + 6px = 9px left inset & 6px right inset for razor-straight column alignment
                tw.WriteStartObject();
                tw.WriteString("type", "ColumnSet");
                tw.WriteString("spacing", "none");
                tw.WriteStartArray("columns");

                WriteEmptySpacerColumn(tw, "9px");

                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "stretch");
                tw.WriteString("spacing", "none");
                tw.WriteStartArray("items");
                WriteBandColumns(tw, data, assets, band, showLineNumbers, hasAnyEffectBand, hasFocusedLines, lineNumColWidth);
                tw.WriteEndArray();
                tw.WriteEndObject();

                WriteEmptySpacerColumn(tw, "6px");

                tw.WriteEndArray();
                tw.WriteEndObject();
            }
        }
    }

    private static void WriteBandColumns(
        Utf8JsonWriter tw,
        DataAccumulator data,
        VitePressAssetPalette assets,
        CodeBand band,
        bool showLineNumbers,
        bool hasAnyEffectBand,
        bool hasFocusedLines,
        string lineNumColWidth)
    {
        if (!showLineNumbers && !hasAnyEffectBand)
        {
            WriteBandCodeRichTextBlock(tw, data, band, assets.IsDark, hasFocusedLines);
            return;
        }

        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        if (showLineNumbers)
        {
            // Column A: Flush right-aligned pure line numbers (no ASCII pipes, zero jaggedness)
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", lineNumColWidth);
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("items");
            WriteLineNumbersRichTextBlock(tw, data, band);
            tw.WriteEndArray();
            tw.WriteEndObject();

            // Column B: Continuous razor-straight 1px vertical divider line spanning exact band height
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "1px");
            tw.WriteString("height", "stretch");
            tw.WriteString("spacing", "default");
            WriteBackgroundImage(tw, assets.BorderUri);
            tw.WriteStartArray("items");
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        if (hasAnyEffectBand)
        {
            // Column C: Isolated Diff/Warning/Error marker column (+, -, !, x) excluded from code drag selection
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "14px");
            tw.WriteString("spacing", showLineNumbers ? "small" : "none");
            tw.WriteStartArray("items");
            WriteEffectMarkerRichTextBlock(tw, data, band);
            tw.WriteEndArray();
            tw.WriteEndObject();
        }

        // Column D: Directly selectable 14px syntax-highlighted code
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", hasAnyEffectBand ? "small" : "medium");
        tw.WriteStartArray("items");
        WriteBandCodeRichTextBlock(tw, data, band, assets.IsDark, hasFocusedLines);
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteLineNumbersRichTextBlock(Utf8JsonWriter tw, DataAccumulator data, CodeBand band)
    {
        var sb = new StringBuilder(band.Lines.Count * 4);
        for (var i = 0; i < band.Lines.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            sb.Append(band.Lines[i].DisplayLineNumber.ToString(CultureInfo.InvariantCulture));
        }

        var expr = data.AddGutter(sb.ToString());
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("horizontalAlignment", "right");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", expr);
        tw.WriteString("fontType", "monospace");
        tw.WriteString("size", "medium");
        tw.WriteBoolean("isSubtle", true);
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteEffectMarkerRichTextBlock(Utf8JsonWriter tw, DataAccumulator data, CodeBand band)
    {
        var (glyph, color) = ResolveBandGutterMarker(band.BandEffect);
        var sb = new StringBuilder(band.Lines.Count * 2);
        for (var i = 0; i < band.Lines.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            sb.Append(glyph);
        }

        var expr = data.AddGutter(sb.ToString());
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("horizontalAlignment", "center");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");
        tw.WriteStartObject();
        tw.WriteString("type", "TextRun");
        tw.WriteString("text", expr);
        tw.WriteString("fontType", "monospace");
        tw.WriteString("size", "medium");
        if (!string.IsNullOrEmpty(color))
        {
            tw.WriteString("color", color);
            tw.WriteString("weight", "bolder");
        }
        else
        {
            tw.WriteBoolean("isSubtle", true);
        }

        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteBandCodeRichTextBlock(
        Utf8JsonWriter tw,
        DataAccumulator data,
        CodeBand band,
        bool isDark,
        bool hasFocusedLines)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "RichTextBlock");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("inlines");

        for (var i = 0; i < band.Lines.Count; i++)
        {
            if (i > 0)
            {
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", "\n");
                tw.WriteString("fontType", "monospace");
                tw.WriteString("size", "medium");
                tw.WriteEndObject();
            }

            var line = band.Lines[i];
            var dimForFocus = hasFocusedLines && line.Effect == CodeLineEffect.None;

            if (line.Tokens.Count == 0)
            {
                var blankExpr = data.AddToken(" ");
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", blankExpr);
                tw.WriteString("fontType", "monospace");
                tw.WriteString("size", "medium");
                if (dimForFocus)
                {
                    tw.WriteBoolean("isSubtle", true);
                }

                tw.WriteEndObject();
                continue;
            }

            for (var t = 0; t < line.Tokens.Count; t++)
            {
                var token = line.Tokens[t];
                var expr = data.AddToken(token.Text);
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", expr);
                tw.WriteString("fontType", "monospace");
                tw.WriteString("size", "medium");
                WriteVitePressSyntaxStyle(tw, token.Kind, isDark, forceSubtle: dimForFocus);
                tw.WriteEndObject();
            }
        }

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    /// <summary>
    /// High-contrast VitePress Shiki-mapped semantic palette calibrated directly against
    /// Command Palette's HostConfig foreground tokens (both 0.13 and Fluent main).
    /// Deliberately avoids low-contrast <c>accent + isSubtle</c> on dark surfaces and
    /// low-contrast yellow <c>warning</c> (#C3AB23) on light #F6F6F7 surfaces.
    /// </summary>
    private static void WriteVitePressSyntaxStyle(Utf8JsonWriter writer, CodeTokenKind kind, bool isDark, bool forceSubtle)
    {
        if (forceSubtle)
        {
            // Unfocused lines in [!code focus] render as uniform muted gray (never muddy accent+isSubtle)
            writer.WriteBoolean("isSubtle", true);
            if (kind is CodeTokenKind.Comment or CodeTokenKind.DocTag)
            {
                writer.WriteBoolean("italic", true);
            }

            return;
        }

        var isSubtle = false;
        var isItalic = false;
        string? color = null;

        switch (kind)
        {
            case CodeTokenKind.Keyword:
                // Matches Shiki github-dark #F97583 / github-light #D73A49 coral-red keywords
                color = "attention";
                break;

            case CodeTokenKind.StringLiteral:
            case CodeTokenKind.EscapeSequence:
            case CodeTokenKind.Number:
                // Matches Shiki #9ECBFF / #79B8FF bright sky-blue strings & numbers (NO isSubtle!)
                color = "accent";
                break;

            case CodeTokenKind.TypeName:
            case CodeTokenKind.BuiltIn:
            case CodeTokenKind.Attribute:
            case CodeTokenKind.Subst:
                // Dark: warm gold #C3AB23/#FCE100 (8.7:1+ contrast); Light: crisp royal blue #2E89FC (avoids 2.0:1 yellow-on-white)
                color = isDark ? "warning" : "accent";
                break;

            case CodeTokenKind.Function:
                // Vibrant green for functions, selectors, CLI commands (pnpm/yarn)
                color = "good";
                break;

            case CodeTokenKind.Comment:
            case CodeTokenKind.DocTag:
                // Matches Shiki #6A737D italic gray comments (NOT green)
                isSubtle = true;
                isItalic = true;
                break;

            case CodeTokenKind.Addition:
                color = "good";
                break;

            case CodeTokenKind.Deletion:
                color = "attention";
                break;
        }

        if (!string.IsNullOrEmpty(color))
        {
            writer.WriteString("color", color);
        }

        if (isSubtle)
        {
            writer.WriteBoolean("isSubtle", true);
        }

        if (isItalic)
        {
            writer.WriteBoolean("italic", true);
        }
    }

    private static void WriteColorStripContainer(Utf8JsonWriter tw, string swatchUri, int minHeightPx)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("minHeight", string.Create(CultureInfo.InvariantCulture, $"{minHeightPx}px"));
        tw.WriteString("spacing", "none");
        WriteBackgroundImage(tw, swatchUri);
        tw.WriteStartArray("items");
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteVerticalSpacer(Utf8JsonWriter tw, int heightPx)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Container");
        tw.WriteString("minHeight", string.Create(CultureInfo.InvariantCulture, $"{heightPx}px"));
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteVerticalBorderColumn(Utf8JsonWriter tw, string borderUri)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "1px");
        tw.WriteString("height", "stretch");
        tw.WriteString("spacing", "none");
        WriteBackgroundImage(tw, borderUri);
        tw.WriteStartArray("items");
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteEmptySpacerColumn(Utf8JsonWriter tw, string pixelWidth)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", pixelWidth);
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteBackgroundImage(Utf8JsonWriter tw, string swatchUri)
    {
        tw.WriteStartObject("backgroundImage");
        tw.WriteString("url", swatchUri);
        tw.WriteString("fillMode", "cover");
        tw.WriteEndObject();
    }

    private static void WriteSelectSubmitAction(
        Utf8JsonWriter tw,
        string title,
        string actionName,
        string? tooltip = null,
        IReadOnlyDictionary<string, string>? extraData = null)
    {
        tw.WriteStartObject("selectAction");
        tw.WriteString("type", "Action.Submit");
        tw.WriteString("title", title);
        tw.WriteString("associatedInputs", "none");
        if (!string.IsNullOrWhiteSpace(tooltip))
        {
            tw.WriteString("tooltip", tooltip);
        }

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

    private static List<CodeBand> GroupLinesIntoBands(List<CodeBlockLineModel> lines)
    {
        var bands = new List<CodeBand>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var key = line.Effect == CodeLineEffect.Focused ? CodeLineEffect.None : line.Effect;
            if (bands.Count == 0 || bands[^1].BandEffect != key)
            {
                bands.Add(new CodeBand(key, [line]));
            }
            else
            {
                bands[^1].Lines.Add(line);
            }
        }

        return bands;
    }

    private static (string? BandBgUri, string? AccentBarUri) ResolveBandSwatches(
        CodeLineEffect effect,
        VitePressAssetPalette assets) => effect switch
    {
        CodeLineEffect.Highlighted => (assets.HighlightBandUri, assets.AccentBarHighlightUri),
        CodeLineEffect.DiffAdd => (assets.DiffAddBandUri, assets.AccentBarAddUri),
        CodeLineEffect.DiffRemove => (assets.DiffRemoveBandUri, assets.AccentBarRemoveUri),
        CodeLineEffect.Warning => (assets.WarningBandUri, assets.AccentBarWarningUri),
        CodeLineEffect.Error => (assets.ErrorBandUri, assets.AccentBarErrorUri),
        _ => (null, null),
    };

    private static (string Glyph, string Color) ResolveBandGutterMarker(CodeLineEffect effect) => effect switch
    {
        CodeLineEffect.DiffAdd => ("+", "good"),
        CodeLineEffect.DiffRemove => ("-", "attention"),
        CodeLineEffect.Warning => ("!", "warning"),
        CodeLineEffect.Error => ("\u00D7", "attention"),
        _ => (" ", string.Empty),
    };

    private static string ComputeLineNumberColumnWidth(ParsedCodeBlockDocument doc)
    {
        var maxLineNum = doc.Fence.StartLineNumber + Math.Max(0, doc.LineCount - 1);
        var digits = Math.Max(2, maxLineNum.ToString(CultureInfo.InvariantCulture).Length);
        var px = Math.Max(28, (digits * 10) + 8);
        return string.Create(CultureInfo.InvariantCulture, $"{px}px");
    }

    private static string SerializeData(DataAccumulator data)
    {
        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, data.Entries.Count * 24));
        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            for (var i = 0; i < data.Entries.Count; i++)
            {
                var (k, v) = data.Entries[i];
                dw.WriteString(k, v);
            }

            dw.WriteEndObject();
        }

        return Encoding.UTF8.GetString(dataBuffer.WrittenSpan);
    }
}
