using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Security;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record AdaptiveCitationSourcesCardPayload(
    string TemplateJson,
    string DataJson,
    int SourceCount,
    bool HasCollapsedOverflow);

/// <summary>
/// Builds a Fluent footer bar of clickable <c>Action.OpenUrl</c> citation pill buttons
/// with automatic &gt;4 overflow folding via <c>Action.ToggleVisibility</c> (Spec 12.4).
/// Respects <see cref="SafeLinkPolicy"/> and the remote image privacy toggle.
/// </summary>
public static class CitationSourcesCardBuilder
{
    public const int DefaultVisibleSourceCount = 4;

    public static AdaptiveCitationSourcesCardPayload? Build(
        IReadOnlyList<CitationSource> sources,
        bool allowRemoteFavicons = false,
        string? fallbackGlobeIconUrl = null,
        int visibleCount = DefaultVisibleSourceCount)
    {
        if (sources is null || sources.Count == 0)
        {
            return null;
        }

        // Re-validate every source URL through SafeLinkPolicy (Spec 12.2 defense-in-depth)
        var validSources = new List<CitationSource>(sources.Count);
        for (var i = 0; i < sources.Count; i++)
        {
            var src = sources[i];
            var check = SafeLinkPolicy.ValidateLink(src.Url);
            if (check.IsAllowed && !string.IsNullOrWhiteSpace(check.NormalizedUrl))
            {
                validSources.Add(src with { Url = check.NormalizedUrl });
            }
        }

        if (validSources.Count == 0)
        {
            return null;
        }

        var visibleLimit = Math.Max(1, visibleCount);
        var hasOverflow = validSources.Count > visibleLimit;
        var primarySlice = hasOverflow ? validSources.Take(visibleLimit).ToList() : validSources;
        var overflowSlice = hasOverflow ? validSources.Skip(visibleLimit).ToList() : [];

        var templateBuffer = new ArrayBufferWriter<byte>(2048);
        var dataBuffer = new ArrayBufferWriter<byte>(256);

        using (var tw = new Utf8JsonWriter(templateBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            FluentCardBuilder.WriteCardStart(tw);
            FluentCardBuilder.WriteFluentContainerStart(tw, style: "emphasis", roundedCorners: true, showBorder: true, bleed: false);

            // Caption heading: "Sources · N"
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", "${heading}");
            tw.WriteString("size", "small");
            tw.WriteBoolean("isSubtle", true);
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            // Primary row of OpenUrl source pill buttons
            tw.WriteStartObject();
            tw.WriteString("type", "ActionSet");
            tw.WriteString("spacing", "small");
            tw.WriteStartArray("actions");

            foreach (var src in primarySlice)
            {
                WriteSourceAction(tw, src, allowRemoteFavicons, fallbackGlobeIconUrl);
            }

            if (hasOverflow)
            {
                FluentCardBuilder.WriteToggleVisibilityAction(
                    tw,
                    CoreStrings.CitationSourcesMoreButton(overflowSlice.Count),
                    "sources_overflow");
            }

            tw.WriteEndArray();
            tw.WriteEndObject();

            if (hasOverflow)
            {
                FluentCardBuilder.WriteFluentContainerStart(
                    tw,
                    style: string.Empty,
                    roundedCorners: false,
                    showBorder: false,
                    id: "sources_overflow",
                    isVisible: false,
                    spacing: "small");

                tw.WriteStartObject();
                tw.WriteString("type", "ActionSet");
                tw.WriteStartArray("actions");
                foreach (var src in overflowSlice)
                {
                    WriteSourceAction(tw, src, allowRemoteFavicons, fallbackGlobeIconUrl);
                }

                tw.WriteEndArray();
                tw.WriteEndObject();

                FluentCardBuilder.WriteFluentContainerEnd(tw);
            }

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            FluentCardBuilder.WriteCardEnd(tw);
        }

        using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
        {
            dw.WriteStartObject();
            dw.WriteString("heading", CoreStrings.CitationSourcesHeading(validSources.Count));
            dw.WriteEndObject();
        }

        return new AdaptiveCitationSourcesCardPayload(
            TemplateJson: Encoding.UTF8.GetString(templateBuffer.WrittenSpan),
            DataJson: Encoding.UTF8.GetString(dataBuffer.WrittenSpan),
            SourceCount: validSources.Count,
            HasCollapsedOverflow: hasOverflow);
    }

    private static void WriteSourceAction(
        Utf8JsonWriter tw,
        CitationSource src,
        bool allowRemoteFavicons,
        string? fallbackGlobeIconUrl)
    {
        var label = string.Create(CultureInfo.InvariantCulture, $"{src.Index} · {src.Host}");
        var tooltip = $"{src.Title}\n{src.Url}";

        string? iconUrl = fallbackGlobeIconUrl;
        if (allowRemoteFavicons && Uri.TryCreate(src.Url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            // Only use site origin favicon over https when remote image loading is explicitly enabled
            iconUrl = $"https://{uri.Host}/favicon.ico";
        }

        FluentCardBuilder.WriteOpenUrlAction(tw, label, src.Url, tooltip, iconUrl);
    }
}
