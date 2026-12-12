using System.Collections.Generic;
using ExtensionQuickAsk.Core.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal static class RichContentBuilder
{
    public static List<IContent> BuildMarkdownWithHighlightedCode(AppServices services, string? markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return [];
        }

        var segments = MarkdownConversationFormatter.SplitIntoSegments(markdown);
        var result = new List<IContent>(segments.Count);

        foreach (var seg in segments)
        {
            if (seg.IsCodeBlock)
            {
                result.Add(new CodeBlockFormContent(services, seg.Content, seg.Language, seg.LineCount));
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
}
