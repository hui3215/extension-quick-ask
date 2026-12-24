using System.Text.Encodings.Web;
using System.Text.Json;

namespace ExtensionQuickAsk.Core.Rendering;

/// <summary>
/// Shared Fluent 2 Adaptive Card 1.5 chrome primitives reused across code cards,
/// image action bars, Mermaid cards, thinking panels, and diagnostic cards (Spec 3.4).
/// </summary>
public static class FluentCardBuilder
{
    public const string SchemaUrl = "http://adaptivecards.io/schemas/adaptive-card.json";
    public const string SchemaVersion = "1.5";

    public static JsonWriterOptions RelaxedWriterOptions { get; } = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void WriteCardStart(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("$schema", SchemaUrl);
        writer.WriteString("type", "AdaptiveCard");
        writer.WriteString("version", SchemaVersion);
        writer.WriteStartArray("body");
    }

    public static void WriteCardEnd(Utf8JsonWriter writer)
    {
        writer.WriteEndArray(); // body
        writer.WriteEndObject();
    }

    public static void WriteFluentContainerStart(
        Utf8JsonWriter writer,
        string style = "emphasis",
        bool roundedCorners = true,
        bool showBorder = true,
        bool bleed = false,
        string? id = null,
        bool? isVisible = null,
        string? spacing = null,
        bool separator = false)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "Container");
        if (!string.IsNullOrEmpty(id))
        {
            writer.WriteString("id", id);
        }

        if (isVisible.HasValue)
        {
            writer.WriteBoolean("isVisible", isVisible.Value);
        }

        if (!string.IsNullOrEmpty(style))
        {
            writer.WriteString("style", style);
        }

        if (roundedCorners)
        {
            writer.WriteBoolean("roundedCorners", true);
        }

        if (showBorder)
        {
            writer.WriteBoolean("showBorder", true);
        }

        if (bleed)
        {
            writer.WriteBoolean("bleed", true);
        }

        if (separator)
        {
            writer.WriteBoolean("separator", true);
        }

        if (!string.IsNullOrEmpty(spacing))
        {
            writer.WriteString("spacing", spacing);
        }

        writer.WriteStartArray("items");
    }

    public static void WriteFluentContainerEnd(Utf8JsonWriter writer)
    {
        writer.WriteEndArray(); // items
        writer.WriteEndObject(); // Container
    }

    /// <summary>
    /// Writes a Fluent 2 Caption header row (non-monospace, regular weight, subtle secondary text on the left,
    /// compact action buttons on the right). Uses <c>RichTextBlock</c> / <c>TextRun</c> so host Markdown
    /// parsing never alters dynamic captions (Spec 11.2 #8).
    /// </summary>
    public static void WriteFluentCaptionHeader(
        Utf8JsonWriter writer,
        string primaryExpr,
        string? secondaryExpr,
        Action<Utf8JsonWriter> writeActions)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "ColumnSet");
        writer.WriteStartArray("columns");

        writer.WriteStartObject();
        writer.WriteString("type", "Column");
        writer.WriteString("width", "stretch");
        writer.WriteString("verticalContentAlignment", "center");
        writer.WriteStartArray("items");

        writer.WriteStartObject();
        writer.WriteString("type", "RichTextBlock");
        writer.WriteStartArray("inlines");

        writer.WriteStartObject();
        writer.WriteString("type", "TextRun");
        writer.WriteString("text", primaryExpr);
        writer.WriteString("size", "small");
        writer.WriteBoolean("isSubtle", true);
        writer.WriteEndObject();

        if (!string.IsNullOrEmpty(secondaryExpr))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "TextRun");
            writer.WriteString("text", " · ");
            writer.WriteString("size", "small");
            writer.WriteBoolean("isSubtle", true);
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("type", "TextRun");
            writer.WriteString("text", secondaryExpr);
            writer.WriteString("size", "small");
            writer.WriteBoolean("isSubtle", true);
            writer.WriteEndObject();
        }

        writer.WriteEndArray(); // inlines
        writer.WriteEndObject(); // RichTextBlock
        writer.WriteEndArray(); // items
        writer.WriteEndObject(); // Column

        writer.WriteStartObject();
        writer.WriteString("type", "Column");
        writer.WriteString("width", "auto");
        writer.WriteString("verticalContentAlignment", "center");
        writer.WriteStartArray("items");

        writer.WriteStartObject();
        writer.WriteString("type", "ActionSet");
        writer.WriteStartArray("actions");
        writeActions(writer);
        writer.WriteEndArray(); // actions
        writer.WriteEndObject(); // ActionSet

        writer.WriteEndArray(); // items
        writer.WriteEndObject(); // Column

        writer.WriteEndArray(); // columns
        writer.WriteEndObject(); // ColumnSet
    }

    public static void WriteSubmitAction(
        Utf8JsonWriter writer,
        string title,
        string actionName,
        string? tooltip = null,
        string? iconUrl = null,
        IReadOnlyDictionary<string, string>? extraData = null,
        string? style = null)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "Action.Submit");
        writer.WriteString("title", title);
        if (!string.IsNullOrWhiteSpace(style))
        {
            writer.WriteString("style", style);
        }

        if (!string.IsNullOrWhiteSpace(tooltip))
        {
            writer.WriteString("tooltip", tooltip);
        }

        if (!string.IsNullOrWhiteSpace(iconUrl))
        {
            writer.WriteString("iconUrl", iconUrl);
        }

        writer.WriteStartObject("data");
        writer.WriteString("action", actionName);
        if (extraData is not null)
        {
            foreach (var (k, v) in extraData)
            {
                writer.WriteString(k, v);
            }
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    public static void WriteToggleVisibilityAction(
        Utf8JsonWriter writer,
        string title,
        params string[] targetElementIds)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "Action.ToggleVisibility");
        writer.WriteString("title", title);
        writer.WriteStartArray("targetElements");
        for (var i = 0; i < targetElementIds.Length; i++)
        {
            writer.WriteStringValue(targetElementIds[i]);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    public static void WriteOpenUrlAction(
        Utf8JsonWriter writer,
        string title,
        string safeUrl,
        string? tooltip = null,
        string? iconUrl = null)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "Action.OpenUrl");
        writer.WriteString("title", title);
        writer.WriteString("url", safeUrl);
        if (!string.IsNullOrWhiteSpace(tooltip))
        {
            writer.WriteString("tooltip", tooltip);
        }

        if (!string.IsNullOrWhiteSpace(iconUrl))
        {
            writer.WriteString("iconUrl", iconUrl);
        }

        writer.WriteEndObject();
    }
}
