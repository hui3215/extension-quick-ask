using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record InlineFollowUpCardOptions(
    bool IsDark = true,
    bool IsZh = true,
    SessionThinkingMode ThinkingMode = SessionThinkingMode.Unsupported,
    string DraftText = "",
    string? Placeholder = null,
    FollowUpComposerAssetStore? AssetStore = null);

public sealed record InlineFollowUpCardPayload(
    string TemplateJson,
    string DataJson);

/// <summary>
/// Builds a compact, auto-expanding capsule Adaptive Card 1.5 follow-up composer:
/// - 9-slice 12px rounded capsule border matching modern dark/light AI chat inputs
/// - Single-row layout when input is short, automatically stretching vertically as multiline input grows
/// - Bottom-aligned "思考 / Think" toggle pill (when supported by the active model) + circular orange ↑ send button
/// - All dynamic text (draft, placeholder, tooltips) isolated inside <c>DataJson</c> to prevent template injection.
/// </summary>
public static class InlineFollowUpCardBuilder
{
    public const string ActionSend = "send";
    public const string ActionToggleThinking = "toggle_thinking";

    public static InlineFollowUpCardPayload Build(InlineFollowUpCardOptions? options = null)
    {
        var opts = options ?? new InlineFollowUpCardOptions();
        var store = opts.AssetStore ?? FollowUpComposerAssetStore.Default;
        var palette = store.GetPalette(opts.IsDark, opts.IsZh);

        var placeholder = string.IsNullOrWhiteSpace(opts.Placeholder)
            ? CoreStrings.ComposerPlaceholder
            : opts.Placeholder!;
        var draft = opts.DraftText ?? string.Empty;
        var hasDraft = !string.IsNullOrEmpty(draft);
        var showThinking = opts.ThinkingMode != SessionThinkingMode.Unsupported;

        var thinkingTitle = CoreStrings.ComposerThinkingTitle;
        var thinkingTooltip = opts.ThinkingMode switch
        {
            SessionThinkingMode.On => CoreStrings.ComposerThinkingOnTooltip,
            SessionThinkingMode.Off => CoreStrings.ComposerThinkingOffTooltip,
            SessionThinkingMode.AlwaysOn => CoreStrings.ComposerThinkingAlwaysOnTooltip,
            _ => string.Empty,
        };
        var thinkingIconUri = opts.ThinkingMode switch
        {
            SessionThinkingMode.On => palette.ThinkingOnPillUri,
            SessionThinkingMode.AlwaysOn => palette.ThinkingAlwaysOnPillUri,
            _ => palette.ThinkingOffPillUri,
        };

        var sendTitle = CoreStrings.ComposerSendTitle;
        var sendTooltip = CoreStrings.ComposerSendTooltip;

        var templateBuffer = new ArrayBufferWriter<byte>(2048);
        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);

            // Outer wrapper with zero native padding so 9-slice capsule stays crisp edge-to-edge
            FluentCardBuilder.WriteFluentContainerStart(tw, style: string.Empty, roundedCorners: false, showBorder: false);

            // 1. Top 12px 9-slice rounded border cap
            WriteTopRoundedCap(tw, palette);

            // 2. Middle bordered row: [Input.Text (multiline, auto-grow) | Thinking pill | Circular ↑ send button]
            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("columns");

            WriteVerticalBorderColumn(tw, palette.BorderUri);

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteString("spacing", "none");
            WriteBackgroundImage(tw, palette.FillUri);
            tw.WriteStartArray("items");

            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("columns");

            WriteSpacerColumn(tw, "12px");

            // Stretch multiline text input: 1 line when empty/short, auto-expands vertically as text grows
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "Input.Text");
            tw.WriteString("id", "prompt");
            tw.WriteString("placeholder", "${placeholder}");
            tw.WriteBoolean("isMultiline", true);
            if (hasDraft)
            {
                tw.WriteString("value", "${draft}");
            }

            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            if (showThinking)
            {
                WriteSpacerColumn(tw, "8px");

                // Outer column handles bottom alignment without selectAction so multiline growth
                // never stretches the interactive button height above the 32px opaque pill image.
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "auto");
                tw.WriteString("spacing", "none");
                tw.WriteString("verticalContentAlignment", "bottom");
                tw.WriteStartArray("items");
                WriteTightClickableImageRow(
                    tw,
                    imageUrl: thinkingIconUri,
                    widthPx: string.Create(CultureInfo.InvariantCulture, $"{palette.ThinkingPillWidthDip}px"),
                    heightPx: string.Create(CultureInfo.InvariantCulture, $"{FollowUpComposerAssetStore.ThinkingPillHeightDip}px"),
                    titleExpr: "${thinkingTitle}",
                    tooltipExpr: "${thinkingTooltip}",
                    actionName: ActionToggleThinking);
                tw.WriteEndArray();
                tw.WriteEndObject();
            }

            WriteSpacerColumn(tw, "8px");

            // Circular warm-orange ↑ send button anchored to bottom-right inside a tight 32x32 hit-target
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", string.Create(CultureInfo.InvariantCulture, $"{FollowUpComposerAssetStore.SendButtonSizeDip}px"));
            tw.WriteString("spacing", "none");
            tw.WriteString("verticalContentAlignment", "bottom");
            tw.WriteStartArray("items");
            WriteTightClickableImageRow(
                tw,
                imageUrl: palette.SendButtonUri,
                widthPx: string.Create(CultureInfo.InvariantCulture, $"{FollowUpComposerAssetStore.SendButtonSizeDip}px"),
                heightPx: string.Create(CultureInfo.InvariantCulture, $"{FollowUpComposerAssetStore.SendButtonSizeDip}px"),
                titleExpr: "${sendTitle}",
                tooltipExpr: "${sendTooltip}",
                actionName: ActionSend);
            tw.WriteEndArray();
            tw.WriteEndObject();

            WriteSpacerColumn(tw, "10px");

            tw.WriteEndArray(); // inner columns
            tw.WriteEndObject(); // inner ColumnSet

            tw.WriteEndArray(); // stretch center items
            tw.WriteEndObject(); // stretch center column

            WriteVerticalBorderColumn(tw, palette.BorderUri);

            tw.WriteEndArray(); // outer middle columns
            tw.WriteEndObject(); // outer middle ColumnSet

            // 3. Bottom 12px 9-slice rounded border cap
            WriteBottomRoundedCap(tw, palette);

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, draft.Length + 256));
        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("placeholder", placeholder);
            if (hasDraft)
            {
                dw.WriteString("draft", draft);
            }

            dw.WriteString("sendTitle", sendTitle);
            dw.WriteString("sendTooltip", sendTooltip);
            if (showThinking)
            {
                dw.WriteString("thinkingTitle", thinkingTitle);
                dw.WriteString("thinkingTooltip", thinkingTooltip);
            }

            dw.WriteEndObject();
        }

        return new InlineFollowUpCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan));
    }

    private static void WriteTopRoundedCap(Utf8JsonWriter tw, FollowUpComposerPalette palette)
    {
        var innerFillHeight = FollowUpComposerAssetStore.CornerSizeDip - 1;
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteCornerColumn(tw, palette.TopLeftCornerUri);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        WriteColorStrip(tw, palette.BorderUri, minHeightPx: 1);
        WriteColorStrip(tw, palette.FillUri, minHeightPx: innerFillHeight);
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteCornerColumn(tw, palette.TopRightCornerUri);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteBottomRoundedCap(Utf8JsonWriter tw, FollowUpComposerPalette palette)
    {
        var innerFillHeight = FollowUpComposerAssetStore.CornerSizeDip - 1;
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        WriteCornerColumn(tw, palette.BottomLeftCornerUri);

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", "stretch");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        WriteColorStrip(tw, palette.FillUri, minHeightPx: innerFillHeight);
        WriteColorStrip(tw, palette.BorderUri, minHeightPx: 1);
        tw.WriteEndArray();
        tw.WriteEndObject();

        WriteCornerColumn(tw, palette.BottomRightCornerUri);

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteCornerColumn(Utf8JsonWriter tw, string cornerUri)
    {
        var px = string.Create(CultureInfo.InvariantCulture, $"{FollowUpComposerAssetStore.CornerSizeDip}px");
        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", px);
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", cornerUri);
        tw.WriteString("width", px);
        tw.WriteString("height", px);
        tw.WriteString("spacing", "none");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteColorStrip(Utf8JsonWriter tw, string swatchUri, int minHeightPx)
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

    private static void WriteBackgroundImage(Utf8JsonWriter tw, string swatchUri)
    {
        tw.WriteStartObject("backgroundImage");
        tw.WriteString("url", swatchUri);
        tw.WriteString("fillMode", "cover");
        tw.WriteEndObject();
    }

    private static void WriteTightClickableImageRow(
        Utf8JsonWriter tw,
        string imageUrl,
        string widthPx,
        string heightPx,
        string titleExpr,
        string tooltipExpr,
        string actionName)
    {
        tw.WriteStartObject();
        tw.WriteString("type", "ColumnSet");
        tw.WriteString("spacing", "none");
        tw.WriteStartArray("columns");

        tw.WriteStartObject();
        tw.WriteString("type", "Column");
        tw.WriteString("width", widthPx);
        tw.WriteString("spacing", "none");
        WriteSelectSubmitAction(tw, titleExpr, tooltipExpr, actionName);
        tw.WriteStartArray("items");
        tw.WriteStartObject();
        tw.WriteString("type", "Image");
        tw.WriteString("url", imageUrl);
        tw.WriteString("width", widthPx);
        tw.WriteString("height", heightPx);
        tw.WriteString("altText", titleExpr);
        tw.WriteString("spacing", "none");
        tw.WriteEndObject();
        tw.WriteEndArray();
        tw.WriteEndObject();

        tw.WriteEndArray();
        tw.WriteEndObject();
    }

    private static void WriteSelectSubmitAction(Utf8JsonWriter tw, string titleExpr, string tooltipExpr, string actionName)
    {
        tw.WriteStartObject("selectAction");
        tw.WriteString("type", "Action.Submit");
        tw.WriteString("title", titleExpr);
        tw.WriteString("tooltip", tooltipExpr);
        tw.WriteString("associatedInputs", "auto");
        tw.WriteStartObject("data");
        tw.WriteString("action", actionName);
        tw.WriteEndObject();
        tw.WriteEndObject();
    }
}
