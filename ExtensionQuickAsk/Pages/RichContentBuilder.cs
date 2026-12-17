using System.Collections.Generic;
using ExtensionQuickAsk.Core.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal static class RichContentBuilder
{
    public static List<IContent> BuildMarkdownWithHighlightedCode(
        AppServices services,
        string? markdown,
        bool includeImageActionBars = true)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return [];
        }

        var segments = MarkdownConversationFormatter.SplitIntoRichSegments(
            markdown,
            includeImageActionBars: includeImageActionBars,
            localPathMetadataLookup: services.TryLookupRemoteImageMetadata);
        var result = new List<IContent>(segments.Count);

        foreach (var seg in segments)
        {
            if (seg.Kind == MarkdownSegmentKind.CodeBlock || seg.IsCodeBlock)
            {
                result.Add(new CodeBlockFormContent(services, seg.Content, seg.Language, seg.LineCount));
            }
            else if (seg.Kind == MarkdownSegmentKind.ImageActionBar && seg.Image is not null)
            {
                result.Add(new ImageActionFormContent(services, seg.Image));
            }
            else if (!string.IsNullOrWhiteSpace(seg.Content))
            {
                result.Add(new MarkdownContent(seg.Content));
            }
        }

        if (result.Count == 0)
        {
            result.Add(new MarkdownContent(markdown));
        }

        return result;
    }

    public static string BuildImagesStateSignature(IReadOnlyList<ExtractedMarkdownImage> images)
    {
        if (images.Count == 0)
        {
            return "0";
        }

        var readyCount = 0;
        var loadingCount = 0;
        var failedCount = 0;
        for (var i = 0; i < images.Count; i++)
        {
            switch (images[i].LoadState)
            {
                case RemoteImageLoadState.Ready:
                    readyCount++;
                    break;
                case RemoteImageLoadState.Loading:
                    loadingCount++;
                    break;
                case RemoteImageLoadState.Failed:
                    failedCount++;
                    break;
            }
        }

        return $"{images.Count}|{readyCount}|{loadingCount}|{failedCount}";
    }
}
