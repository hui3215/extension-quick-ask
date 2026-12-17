using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ExtensionQuickAsk.Core.Services;

public sealed record AdaptiveImageActionCardPayload(
    string TemplateJson,
    string DataJson,
    string Caption);

/// <summary>
/// Builds a compact single-row Fluent 2 Adaptive Card action bar placed beneath
/// standalone block-level Markdown images for one-click open, copy, and folder reveal.
/// </summary>
public static class ImageActionCardBuilder
{
    private static readonly JsonWriterOptions RelaxedWriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AdaptiveImageActionCardPayload Build(ExtractedMarkdownImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var caption = BuildBarCaption(image);
        var isLocalBacked = !string.IsNullOrWhiteSpace(image.LocalFilePath);

        var templateBuffer = new ArrayBufferWriter<byte>(1024);
        var dataBuffer = new ArrayBufferWriter<byte>(256);

        using (var tw = new Utf8JsonWriter(templateBuffer, RelaxedWriterOptions))
        {
            tw.WriteStartObject();
            tw.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            tw.WriteString("type", "AdaptiveCard");
            tw.WriteString("version", "1.5");
            tw.WriteStartArray("body");

            tw.WriteStartObject();
            tw.WriteString("type", "Container");
            tw.WriteString("style", "emphasis");
            tw.WriteBoolean("roundedCorners", true);
            tw.WriteBoolean("showBorder", true);
            tw.WriteStartArray("items");

            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteStartArray("columns");

            // Left column: compact image caption & source label
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "TextBlock");
            tw.WriteString("text", "${caption}");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteBoolean("wrap", false);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            // Right column: compact action buttons
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "auto");
            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "ActionSet");
            tw.WriteStartArray("actions");

            if (image.LoadState == RemoteImageLoadState.Failed)
            {
                WriteActionButton(tw, "重试加载", "retry");
                WriteActionButton(tw, "浏览器打开", "openUrl");
                WriteActionButton(tw, "复制链接", "copyUrl");
            }
            else if (isLocalBacked && !string.IsNullOrWhiteSpace(image.CleanRemoteUrl))
            {
                WriteActionButton(tw, "打开原图", "open");
                WriteActionButton(tw, "复制图片", "copyImage");
                WriteActionButton(tw, "复制链接", "copyUrl");
            }
            else if (isLocalBacked)
            {
                WriteActionButton(tw, "打开原图", "open");
                WriteActionButton(tw, "复制图片", "copyImage");
                WriteActionButton(tw, "定位目录", "reveal");
            }
            else
            {
                WriteActionButton(tw, "浏览器打开", "openUrl");
                WriteActionButton(tw, "复制链接", "copyUrl");
            }

            tw.WriteEndArray(); // actions
            tw.WriteEndObject(); // ActionSet
            tw.WriteEndArray(); // items
            tw.WriteEndObject(); // Column

            tw.WriteEndArray(); // columns
            tw.WriteEndObject(); // ColumnSet
            tw.WriteEndArray(); // Container.items
            tw.WriteEndObject(); // Container

            tw.WriteEndArray(); // body
            tw.WriteEndObject();
        }

        // All dynamic text stays strictly in DataJson to prevent AdaptiveCards templating injection
        using (var dw = new Utf8JsonWriter(dataBuffer, RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("caption", caption);
            dw.WriteEndObject();
        }

        return new AdaptiveImageActionCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan),
            Caption: caption);
    }

    public static string FormatSourceKindLabel(MarkdownImageSourceKind kind) => kind switch
    {
        MarkdownImageSourceKind.RemoteHttp => "网络图片",
        MarkdownImageSourceKind.RemoteCached => "网络图片（已缓存）",
        MarkdownImageSourceKind.LocalFile => "本地图片",
        MarkdownImageSourceKind.DataUriCached => "Base64 缓存",
        MarkdownImageSourceKind.DataUriInline => "内联 Data URI",
        MarkdownImageSourceKind.MermaidDiagram => "Mermaid 图表",
        _ => "图片",
    };

    public static string BuildDisplayTitle(ExtractedMarkdownImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var alt = image.AltText?.Trim();
        if (!string.IsNullOrWhiteSpace(alt) && !string.Equals(alt, "图片", StringComparison.Ordinal))
        {
            return Truncate(alt, 40);
        }

        if (!string.IsNullOrWhiteSpace(image.LocalFilePath))
        {
            var fileName = Path.GetFileName(image.LocalFilePath);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                return Truncate(fileName, 40);
            }
        }

        if (!string.IsNullOrWhiteSpace(image.CleanRemoteUrl) &&
            Uri.TryCreate(image.CleanRemoteUrl, UriKind.Absolute, out var uri))
        {
            var rawPath = uri.AbsolutePath;
            var lastSlash = rawPath.LastIndexOf('/');
            var segment = lastSlash >= 0 ? rawPath[(lastSlash + 1)..] : rawPath;
            if (!string.IsNullOrWhiteSpace(segment))
            {
                return Truncate(SafeUnescapeDataString(segment), 40);
            }

            if (!string.IsNullOrWhiteSpace(uri.Host))
            {
                return Truncate(uri.Host, 40);
            }
        }

        return image.SourceKind == MarkdownImageSourceKind.DataUriCached ? "Base64 图片" : "图片";
    }

    private static string SafeUnescapeDataString(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    public static string BuildSourceSubtitle(ExtractedMarkdownImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        if (image.SourceKind is MarkdownImageSourceKind.RemoteHttp or MarkdownImageSourceKind.RemoteCached &&
            !string.IsNullOrWhiteSpace(image.CleanRemoteUrl) &&
            Uri.TryCreate(image.CleanRemoteUrl, UriKind.Absolute, out var uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host;
        }

        if (!string.IsNullOrWhiteSpace(image.LocalFilePath))
        {
            return FormatSourceKindLabel(image.SourceKind);
        }

        return FormatSourceKindLabel(image.SourceKind);
    }

    private static string BuildBarCaption(ExtractedMarkdownImage image)
    {
        var title = BuildDisplayTitle(image);
        var kindLabel = BuildSourceSubtitle(image);

        if (image.LoadState == RemoteImageLoadState.Loading)
        {
            return string.Equals(title, kindLabel, StringComparison.OrdinalIgnoreCase)
                ? $"{title} · 加载中…"
                : $"{title} · {kindLabel} · 加载中…";
        }

        if (image.LoadState == RemoteImageLoadState.Failed)
        {
            var reason = string.IsNullOrWhiteSpace(image.LoadError) ? null : Truncate(image.LoadError.Trim(), 24);
            return reason is not null
                ? $"{title} · {reason}"
                : $"{title} · 加载失败";
        }

        if (string.Equals(title, kindLabel, StringComparison.OrdinalIgnoreCase))
        {
            return title;
        }

        return image.SourceKind == MarkdownImageSourceKind.RemoteCached
            ? $"{title} · {kindLabel} · 已缓存"
            : $"{title} · {kindLabel}";
    }

    private static void WriteActionButton(Utf8JsonWriter writer, string title, string action)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "Action.Submit");
        writer.WriteString("title", title);
        writer.WriteStartObject("data");
        writer.WriteString("action", action);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static string Truncate(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";
}
