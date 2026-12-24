using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Security;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class AdaptiveMarkdownCompilerAndInteractiveTests
{
    [Fact]
    public void AdaptiveMarkdownCompiler_CompilesHeadingsListsQuotesTablesAndSafeLinks_WithoutTextBlockDoubleParsing()
    {
        using var scope = AppLocalization.BeginScope(AppLanguage.EnUs);
        const string md = """
            ## Heading Without Separator

            Literal test a\*b\*c with **bold**, *italic*, ~~strike~~, `code()`, [Docs](https://learn.microsoft.com/), and [Bad](javascript:alert(1)).

            - Parent item
              - Child item
            - [x] Done task
            - [ ] Open task

            > Quote with nested code:
            > ```csharp
            > var nested = 42;
            > ```

            | Module | Score |
            |:---|---:|
            | Core | 100 |
            | UI | 99 |

            ---
            """;

        var compiled = AdaptiveMarkdownCompiler.Compile(md);
        Assert.Equal(1, compiled.AdaptiveCardCount);
        Assert.Equal(0, compiled.FallbackBlockCount);
        Assert.Single(compiled.Segments);

        var card = compiled.Segments[0];
        Assert.Equal(CompiledSegmentKind.AdaptiveProseCard, card.Kind);
        Assert.NotNull(card.TemplateJson);
        Assert.NotNull(card.DataJson);

        // Spec #8: NO TextBlock elements emitted for user prose (all text goes in RichTextBlock/TextRun)
        Assert.DoesNotContain("\"type\":\"TextBlock\"", card.TemplateJson, StringComparison.Ordinal);
        // Must NEVER emit TextRun.highlight=true (Command Palette omits highlightColors -> fluorescent #FFFF00 background)
        Assert.DoesNotContain("\"highlight\":true", card.TemplateJson, StringComparison.Ordinal);
        // SafeLinkPolicy enforced on links inside AC compiler
        Assert.Contains("\"Action.OpenUrl\"", card.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:alert(1)", card.TemplateJson, StringComparison.Ordinal);
        Assert.Contains(compiled.LinkDiagnostics, d => d.Decision == SafeLinkDecision.Blocked);

        // Nested code block inside blockquote receives copy_nested action & block ID
        Assert.NotNull(card.NestedCodeBlocks);
        Assert.Single(card.NestedCodeBlocks!);
        Assert.Contains("var nested = 42;", card.NestedCodeBlocks!.Values.First(), StringComparison.Ordinal);
        Assert.Contains("\"copy_nested\"", card.TemplateJson, StringComparison.Ordinal);

        // Both template & data are strictly valid JSON
        using var tDoc = JsonDocument.Parse(card.TemplateJson!);
        using var dDoc = JsonDocument.Parse(card.DataJson!);
        Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal("1.5", tDoc.RootElement.GetProperty("version").GetString());
        Assert.Contains("a*b*c", card.DataJson, StringComparison.Ordinal);
        Assert.Contains("☑", card.DataJson, StringComparison.Ordinal);
        Assert.Contains("☐", card.DataJson, StringComparison.Ordinal);
    }

    [Fact]
    public void AdaptiveMarkdownCompiler_FallsBackOnWideTablesAndDeepNesting_AndRendersInlineCitationPills()
    {
        const string md = """
            See overview[1] and specs【2】 plus out-of-range[99].

            | C1 | C2 | C3 | C4 | C5 | C6 | C7 | C8 | C9 |
            |---|---|---|---|---|---|---|---|---|
            | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 |
            """;

        IReadOnlyList<CitationSource> sources =
        [
            new(1, "Learn Docs", "https://learn.microsoft.com/a", "learn.microsoft.com"),
            new(2, "Adaptive Cards", "https://adaptivecards.io/b", "adaptivecards.io"),
        ];

        var compiled = AdaptiveMarkdownCompiler.Compile(
            md,
            new ChatGptAdaptiveStyle(EnableInlineCitationPills: true),
            sources);

        Assert.Equal(1, compiled.AdaptiveCardCount);
        Assert.Equal(1, compiled.FallbackBlockCount);
        var proseCard = compiled.Segments.Single(s => s.Kind == CompiledSegmentKind.AdaptiveProseCard);
        Assert.DoesNotContain("\"highlight\":true", proseCard.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("learn.microsoft.com", proseCard.DataJson, StringComparison.Ordinal);
        Assert.Contains("adaptivecards.io", proseCard.DataJson, StringComparison.Ordinal);
        Assert.Contains("[99]", proseCard.DataJson, StringComparison.Ordinal);

        var wideFallback = compiled.Segments.Single(s => s.Kind == CompiledSegmentKind.FallbackMarkdown);
        Assert.Equal("table_exceeds_max_columns", wideFallback.FallbackReason);
    }

    [Fact]
    public void StreamingBlockSplitter_SplitsClosedBlocksAndKeepsIncompleteFencesInTail()
    {
        const string md = """
            Paragraph one finished.

            ```csharp
            var ok = true;
            ```

            ```python
            def still_streaming():
            """;

        var split = StreamingBlockSplitter.SplitClosedPrefixAndActiveTail(md);
        Assert.Equal(2, split.ClosedBlockCount);
        Assert.Contains("Paragraph one finished.", split.FrozenPrefixMarkdown, StringComparison.Ordinal);
        Assert.Contains("var ok = true;", split.FrozenPrefixMarkdown, StringComparison.Ordinal);
        Assert.Contains("def still_streaming():", split.ActiveTailMarkdown, StringComparison.Ordinal);
        Assert.DoesNotContain("still_streaming", split.FrozenPrefixMarkdown, StringComparison.Ordinal);
    }

    [Fact]
    public void FluentReasoningCardBuilder_HandlesCollapsedExpandedTruncatedAndStreamingPreview()
    {
        using var scope = AppLocalization.BeginScope(AppLanguage.EnUs);
        var collapsed = FluentReasoningCardBuilder.Build(
            "Step 1\nStep 2",
            new FluentReasoningCardOptions(IsExpanded: false, ElapsedSeconds: 8.2));
        Assert.False(collapsed.IsExpanded);
        Assert.False(collapsed.IsTruncated);
        Assert.Contains("Thought for 8s", collapsed.DataJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"text\":\"${body}\"", collapsed.TemplateJson, StringComparison.Ordinal);

        var longReasoning = new string('x', 500);
        var truncated = FluentReasoningCardBuilder.Build(
            longReasoning,
            new FluentReasoningCardOptions(IsExpanded: true, ElapsedSeconds: 12, MaxBodyChars: 100));
        Assert.True(truncated.IsExpanded);
        Assert.True(truncated.IsTruncated);
        Assert.Contains("\"copy_reasoning\"", truncated.TemplateJson, StringComparison.Ordinal);

        var preview = FluentReasoningCardBuilder.FormatStreamingReasoningPreview(
            "L1\nL2\nL3\nL4\nL5\nL6\nL7\nL8",
            elapsedSeconds: 4.0);
        Assert.DoesNotContain("L1", preview, StringComparison.Ordinal);
        Assert.Contains("L3", preview, StringComparison.Ordinal);
        Assert.Contains("L8", preview, StringComparison.Ordinal);
    }

    [Fact]
    public void CitationSourceExtractorAndCardBuilder_NumberSearchThenFetch_EnforceWhitelist_AndFoldOverflow()
    {
        using var scope = AppLocalization.BeginScope(AppLanguage.EnUs);
        var messages = new List<ChatMessage>
        {
            new()
            {
                TurnIndex = 2,
                Role = ChatMessageRole.Tool,
                Content = """
                    {
                      "ok": true,
                      "results": [
                        {"title": "Doc 1", "url": "https://learn.microsoft.com/1"},
                        {"title": "Bad JS", "url": "javascript:alert(1)"},
                        {"title": "Doc 2", "url": "https://example.org/2"},
                        {"title": "Doc 3", "url": "https://docs.github.com/3"},
                        {"title": "Doc 4", "url": "https://mermaid.js.org/4"}
                      ]
                    }
                    """,
            },
            new()
            {
                TurnIndex = 2,
                Role = ChatMessageRole.Tool,
                Content = """{"ok": true, "title": "Fetched Page", "url": "https://www.fluent2.microsoft.design/5"}""",
            },
        };

        var sources = CitationSourceExtractor.ExtractForTurn(messages, turnIndex: 2);
        Assert.Equal(5, sources.Count);
        Assert.Equal("learn.microsoft.com", sources[0].Host);
        Assert.Equal("fluent2.microsoft.design", sources[4].Host);
        Assert.True(sources[4].IsWebFetch);
        Assert.DoesNotContain(sources, s => s.Url.Contains("javascript:", StringComparison.OrdinalIgnoreCase));

        // Privacy off: must NOT use remote favicon URLs
        var privateCard = CitationSourcesCardBuilder.Build(
            sources,
            allowRemoteFavicons: false,
            fallbackGlobeIconUrl: "file:///C:/icons/globe.png");
        Assert.NotNull(privateCard);
        Assert.True(privateCard!.HasCollapsedOverflow);
        Assert.Contains("\"Action.ToggleVisibility\"", privateCard.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("favicon.ico", privateCard.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("file:///C:/icons/globe.png", privateCard.TemplateJson, StringComparison.Ordinal);

        // Fallback Markdown list works cleanly
        var fallbackMd = CitationSourceExtractor.BuildFallbackMarkdownList(sources);
        Assert.Contains("Sources (5)", fallbackMd, StringComparison.Ordinal);
        Assert.Contains("https://learn.microsoft.com/1", fallbackMd, StringComparison.Ordinal);
    }

    [Fact]
    public void AdaptiveMarkdownCompiler_EmitsMathBlock_AndNormalizerPreservesOrderedSublistIndent()
    {
        const string md = """
            1. Outer item
               1. Nested ordered child
               2. Second child

            $$
            \operatorname{Attention}(Q, K, V) = \operatorname{softmax}\left(\frac{Q K^T}{\sqrt{d_k}}\right) V
            $$
            """;

        var norm = MarkdownNormalizer.Normalize(md);
        Assert.Contains("   1. Nested ordered child", norm.NormalizedMarkdown, StringComparison.Ordinal);

        var compiled = AdaptiveMarkdownCompiler.Compile(norm.NormalizedMarkdown);
        Assert.Contains(compiled.Segments, static s => s.Kind == CompiledSegmentKind.MathBlock);
        Assert.DoesNotContain(compiled.Segments, static s => s.Kind == CompiledSegmentKind.CodeBlock);
    }
}
