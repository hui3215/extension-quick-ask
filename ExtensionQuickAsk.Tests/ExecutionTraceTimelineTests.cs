using System.Buffers.Binary;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class ExecutionTraceTimelineTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    [Fact]
    public void ExecutionTraceHelper_MatchesDesignScreenshotGroupingHeaderAndMonograms()
    {
        using var zhScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var nodes = BuildDesignReferenceNodes();

        var header = ExecutionTraceHelper.BuildHeaderSummary(
            nodes,
            isRunning: true,
            MessageStatus.Streaming,
            totalElapsedMs: 95_500);

        Assert.Equal("正在思考与检索 · 2 次思考 · 1 次搜索 · 5 个网页", header.TitleText);
        Assert.Equal("95.5s", header.ElapsedText);
        Assert.True(header.IsRunning);
        Assert.Equal(2, header.ThinkingCount);
        Assert.Equal(1, header.SearchCount);
        Assert.Equal(5, header.WebpageCount);

        // Consecutive 3 timed-out webpages auto-group into 1 row => 6 total display rows matching screenshot!
        var rows = ExecutionTraceHelper.BuildDisplayRows(nodes);
        Assert.Equal(6, rows.Count);
        Assert.Equal(ExecutionTraceDisplayRowKind.Thinking, rows[0].Kind);
        Assert.Equal(ExecutionTraceDisplayRowKind.WebSearch, rows[1].Kind);
        Assert.Equal(ExecutionTraceDisplayRowKind.GroupedWebFetchFailure, rows[2].Kind);
        Assert.Equal(3, rows[2].GroupedNodes.Count);
        Assert.Equal(ExecutionTraceStatus.Timeout, rows[2].Status);
        Assert.Equal("(wikimedia / wikipedia)", ExecutionTraceHelper.FormatGroupedHostsLabel(rows[2].GroupedNodes));
        Assert.Equal(12, ExecutionTraceHelper.ResolveGroupedTimeoutSeconds(rows[2].GroupedNodes));
        Assert.Equal(ExecutionTraceDisplayRowKind.Thinking, rows[3].Kind);
        Assert.Equal(ExecutionTraceDisplayRowKind.WebFetch, rows[4].Kind);
        Assert.Equal(ExecutionTraceStatus.Completed, rows[4].Status);
        Assert.Equal(ExecutionTraceDisplayRowKind.WebFetch, rows[5].Kind);
        Assert.Equal(ExecutionTraceStatus.Running, rows[5].Status);

        // Monogram extraction matches screenshot: eso.org -> 'E', science.nasa.gov -> 'N'
        Assert.Equal('E', ExecutionTraceHelper.ExtractMonogramLetter("eso.org"));
        Assert.Equal('N', ExecutionTraceHelper.ExtractMonogramLetter("science.nasa.gov"));
        Assert.Equal('G', ExecutionTraceHelper.ExtractMonogramLetter("www.github.com"));
        Assert.Equal("wikimedia", ExecutionTraceHelper.ExtractShortHostBrand("upload.wikimedia.org"));
        Assert.Equal("wikipedia", ExecutionTraceHelper.ExtractShortHostBrand("en.wikipedia.org"));

        // English localization check (completed state with all nodes finished)
        var completedNodes = nodes.Select(static n => n.Clone()).ToList();
        completedNodes[^1].Status = ExecutionTraceStatus.Completed;
        completedNodes[^1].ElapsedMs = 2100;
        using var enScope = AppLocalization.BeginScope(AppLanguage.EnUs);
        var enHeader = ExecutionTraceHelper.BuildHeaderSummary(completedNodes, isRunning: false, MessageStatus.Complete, 95_500);
        Assert.Contains("Completed thinking & search", enHeader.TitleText, StringComparison.Ordinal);
        Assert.Contains("2 thoughts", enHeader.TitleText, StringComparison.Ordinal);
        Assert.Contains("1 search", enHeader.TitleText, StringComparison.Ordinal);
        Assert.Contains("5 webpages", enHeader.TitleText, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutionTraceAssetStore_GeneratesValidHiDpiPngsAndSmoothAnimatedGifsInDarkAndLightThemes()
    {
        var tempDir = CreateTempDir();
        var store = new ExecutionTraceAssetStore(tempDir);

        foreach (var isDark in new[] { true, false })
        {
            var palette = store.GetPalette(isDark);

            // Header animated spinner GIF (16x16 DIP @ 2x = 32x32, 30 frames)
            AssertValidAnimatedGif(ReadFileUriBytes(palette.HeaderSpinnerGifUri), expectedWidth: 32, expectedHeight: 32, minFrames: 24);
            // Active twinkling sparkle GIF (16x16 DIP @ 2x = 32x32)
            AssertValidAnimatedGif(ReadFileUriBytes(palette.SparkleActiveGifUri), expectedWidth: 32, expectedHeight: 32, minFrames: 20);

            // Static 3x HiDPI transparent icons (16x16 DIP @ 3x = 48x48, corner pixel transparent alpha == 0)
            var sparkleBytes = ReadFileUriBytes(palette.SparkleIconUri);
            AssertValidPng(sparkleBytes, 48, 48);
            Assert.Equal(0, SamplePngPixel(sparkleBytes, 0, 0).A);

            AssertValidPng(ReadFileUriBytes(palette.SearchIconUri), 48, 48);
            AssertValidPng(ReadFileUriBytes(palette.ClockIconUri), 48, 48);
            AssertValidPng(ReadFileUriBytes(palette.HeaderDoneCheckUri), 48, 48);
            AssertValidPng(ReadFileUriBytes(palette.HeaderChevronUpUri), 48, 48);
            AssertValidPng(ReadFileUriBytes(palette.RowChevronDownUri), 48, 48);

            // Timeline rail + dot sprites (16x28 DIP: static 3x = 48x84 transparent PNG, active glow 2x = 32x56 GIF)
            var purpleDotBytes = ReadFileUriBytes(store.GetTimelineDotUri(TraceDotColor.Purple, hasTopRail: false, hasBottomRail: true, isActivePulse: false, isDark));
            AssertValidPng(purpleDotBytes, 48, 84);
            Assert.Equal(0, SamplePngPixel(purpleDotBytes, 0, 0).A);
            if (isDark)
            {
                // Verify exact center pixel RGB matches #9B84E8 (155, 132, 232), guarding ARGB channel order
                var (r, g, b, a) = SamplePngPixel(purpleDotBytes, 24, 42);
                Assert.Equal(255, a);
                Assert.InRange(r, 152, 158);
                Assert.InRange(g, 129, 135);
                Assert.InRange(b, 229, 235);

                var emeraldDotBytes = ReadFileUriBytes(store.GetTimelineDotUri(TraceDotColor.Emerald, hasTopRail: true, hasBottomRail: true, isActivePulse: false, isDark: true));
                var (er, eg, eb, ea) = SamplePngPixel(emeraldDotBytes, 24, 42);
                Assert.Equal(255, ea);
                Assert.InRange(er, 49, 55);
                Assert.InRange(eg, 196, 202);
                Assert.InRange(eb, 143, 149);
            }

            AssertValidAnimatedGif(
                ReadFileUriBytes(store.GetTimelineDotUri(TraceDotColor.Blue, hasTopRail: true, hasBottomRail: false, isActivePulse: true, isDark)),
                32,
                56,
                minFrames: 20);

            // Unified 16x28 spine icon sprites (48x84 static 3x PNG, 32x56 animated/play-once 2x GIF)
            var globeSpineBytes = ReadFileUriBytes(store.GetSpineIconUri(TraceSpineIconKind.WebFetchDone, hasTopRail: true, hasBottomRail: true, isDark));
            AssertValidPng(globeSpineBytes, 48, 84);
            Assert.Equal(0, SamplePngPixel(globeSpineBytes, 0, 0).A);
            AssertValidPlayOnceGif(
                ReadFileUriBytes(store.GetSpineIconUri(TraceSpineIconKind.WebFetchDone, hasTopRail: true, hasBottomRail: true, isDark, animateCompletion: true)),
                32,
                56,
                minFrames: 12);
            AssertValidAnimatedGif(
                ReadFileUriBytes(store.GetSpineIconUri(TraceSpineIconKind.Thinking, hasTopRail: false, hasBottomRail: true, isDark, isActivePulse: true)),
                32,
                56,
                minFrames: 20);
            AssertValidAnimatedGif(
                ReadFileUriBytes(store.GetSpineIconUri(TraceSpineIconKind.WebFetchRunning, hasTopRail: true, hasBottomRail: false, isDark, isActivePulse: true)),
                32,
                56,
                minFrames: 20);

            // Transparent height struts guaranteeing full-height rounded WinUI 3 hover backgrounds (24px expanded header, 26px row)
            var headerStrutBytes = ReadFileUriBytes(palette.HeaderHeightStrutUri);
            AssertValidPng(headerStrutBytes, 1, 24);
            Assert.Equal(0, SamplePngPixel(headerStrutBytes, 0, 12).A);
            var rowStrutBytes = ReadFileUriBytes(palette.RowHeightStrutUri);
            AssertValidPng(rowStrutBytes, 1, 26);
            Assert.Equal(0, SamplePngPixel(rowStrutBytes, 0, 13).A);

            // Compact turn index badge (#2)
            var turnBadge = store.GetTurnIndexBadge(2, isDark);
            AssertValidPng(ReadFileUriBytes(turnBadge.Uri), turnBadge.WidthDip * 3, turnBadge.HeightDip * 3);

            // Play-once entrance & completion animations (NO NETSCAPE2.0 loop block -> plays once and holds final frame!)
            AssertValidPlayOnceGif(
                ReadFileUriBytes(store.GetTimelineDotUri(TraceDotColor.Emerald, hasTopRail: true, hasBottomRail: true, isActivePulse: false, isDark, animateEntrance: true)),
                32,
                56,
                minFrames: 12);
            AssertValidPlayOnceGif(
                ReadFileUriBytes(store.GetTimelineDotUri(TraceDotColor.Emerald, hasTopRail: true, hasBottomRail: true, isActivePulse: false, isDark, animateCompletion: true)),
                32,
                56,
                minFrames: 12);
            AssertValidPlayOnceGif(
                ReadFileUriBytes(palette.HeaderDoneCheckEnterGifUri),
                32,
                32,
                minFrames: 12);
            var enterPill = store.GetStaticPill("已读取", TracePillVariant.Emerald, isDark, animateEntrance: true);
            AssertValidPlayOnceGif(
                ReadFileUriBytes(enterPill.Uri),
                enterPill.WidthDip * 2,
                enterPill.HeightDip * 2,
                minFrames: 12);

            // Domain monogram badges ([E], [N]) @ 3x = 48x48 transparent PNG
            var monoEBytes = ReadFileUriBytes(store.GetDomainMonogramUri('E', "eso.org", isDark));
            AssertValidPng(monoEBytes, 48, 48);
            Assert.Equal(0, SamplePngPixel(monoEBytes, 0, 0).A);
            AssertValidPng(ReadFileUriBytes(store.GetDomainMonogramUri('N', "science.nasa.gov", isDark)), 48, 48);

            // Static outlined pills ([超时 12s], [已读取]) @ 3x transparent PNG
            var timeoutPill = store.GetStaticPill("超时 12s", TracePillVariant.Amber, isDark);
            var timeoutPillBytes = ReadFileUriBytes(timeoutPill.Uri);
            AssertValidPng(timeoutPillBytes, timeoutPill.WidthDip * 3, timeoutPill.HeightDip * 3);
            Assert.Equal(0, SamplePngPixel(timeoutPillBytes, 0, 0).A);

            var readPill = store.GetStaticPill("已读取", TracePillVariant.Emerald, isDark);
            AssertValidPng(ReadFileUriBytes(readPill.Uri), readPill.WidthDip * 3, readPill.HeightDip * 3);

            // Animated running pill ([⟳ 读取中]) @ 2x GIF89a
            var readingPill = store.GetRunningPill("读取中", TracePillVariant.Blue, isDark);
            AssertValidAnimatedGif(ReadFileUriBytes(readingPill.Uri), readingPill.WidthDip * 2, readingPill.HeightDip * 2, minFrames: 24);
        }
    }

    [Fact]
    public void ExecutionTraceCardBuilder_ProducesValidAdaptiveCard_IsolatesExpressions_EnforcesSafeLinks_AndSupportsExpandedDrawers()
    {
        using var zhScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var tempDir = CreateTempDir();
        var store = new ExecutionTraceAssetStore(tempDir);

        var nodes = BuildDesignReferenceNodes();
        // Inject tricky template expression + unsafe link to verify defense-in-depth
        nodes[1].Summary = "Milky Way ${evil_expr} panorama";
        nodes[1].SearchHits!.Add(new ExecutionTraceSearchHit
        {
            Title = "Unsafe JS Link",
            Url = "javascript:alert(1)",
            Host = "evil.invalid",
        });

        // 1. Collapsed card uses a 0-padding outer roundedCorners clip shell around the 36px bordered clickable
        // Header Container (spacing="large" -> Button Margin={-12,-12,-12,-12}) so BOTH hover AND WinUI 3
        // PointerDownThemeAnimation press stay 100% clipped to smooth 8px rounded corners with zero overflow!
        var collapsed = ExecutionTraceCardBuilder.Build(
            nodes,
            new ExecutionTraceCardOptions(
                IsDark: true,
                IsCardExpanded: false,
                IsRunning: true,
                MessageStatus: MessageStatus.Streaming,
                TotalElapsedMs: 95_500,
                AssetStore: store));

        using (var tDoc = JsonDocument.Parse(collapsed.TemplateJson))
        using (var dDoc = JsonDocument.Parse(collapsed.DataJson))
        {
            Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("1.5", tDoc.RootElement.GetProperty("version").GetString());
            var outerCard = tDoc.RootElement.GetProperty("body")[0];
            Assert.Equal("Container", outerCard.GetProperty("type").GetString());
            Assert.Equal("default", outerCard.GetProperty("style").GetString());
            Assert.True(outerCard.GetProperty("roundedCorners").GetBoolean());
            Assert.False(outerCard.TryGetProperty("showBorder", out _), "Collapsed outer clip Container must stay 0-padding (showBorder=false) so inner 12px button overhang stays rounded during PointerDownThemeAnimation.");
            Assert.False(outerCard.TryGetProperty("selectAction", out _), "Outer clip Container must NOT carry selectAction (WinUI 3 WrapInTouchTarget would overflow past border).");
            var headerItem = outerCard.GetProperty("items")[0];
            Assert.Equal("Container", headerItem.GetProperty("type").GetString());
            Assert.True(headerItem.GetProperty("roundedCorners").GetBoolean());
            Assert.True(headerItem.GetProperty("showBorder").GetBoolean());
            Assert.Equal("large", headerItem.GetProperty("spacing").GetString());
            Assert.True(headerItem.TryGetProperty("selectAction", out _));
            AssertNoRichTextBlockInsideSelectActionContainer(tDoc.RootElement, insideSelectAction: false);
        }

        Assert.DoesNotContain("toggle_trace_row", collapsed.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("strut_1x24.png", collapsed.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("正在思考与检索 · 2 次思考 · 1 次搜索 · 5 个网页", collapsed.DataJson, StringComparison.Ordinal);

        // 2. Expanded card with multiple row drawers open (Thinking, WebSearch, Grouped Timeout)
        var displayRows = ExecutionTraceHelper.BuildDisplayRows(nodes);
        var expandedSet = new HashSet<string>(StringComparer.Ordinal)
        {
            displayRows[0].RowId,
            displayRows[1].RowId,
            displayRows[2].RowId,
        };

        var expanded = ExecutionTraceCardBuilder.Build(
            nodes,
            new ExecutionTraceCardOptions(
                IsDark: true,
                IsCardExpanded: true,
                IsRunning: true,
                MessageStatus: MessageStatus.Streaming,
                TotalElapsedMs: 95_500,
                ExpandedRowIds: expandedSet,
                AssetStore: store));

        using (var tDoc = JsonDocument.Parse(expanded.TemplateJson))
        using (var dDoc = JsonDocument.Parse(expanded.DataJson))
        {
            Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
        }

        // Strict Adaptive Card invariants: native compact default rounded border shell, identical 36px header height
        // in collapsed & expanded, 0-padding rounded row clip shell + fullWidth Container(spacing="large") so both
        // hover AND PointerDownThemeAnimation press stay 100% rounded, zero backgroundImage tiles
        using (var expDoc = JsonDocument.Parse(expanded.TemplateJson))
        {
            var outerExpanded = expDoc.RootElement.GetProperty("body")[0];
            Assert.True(outerExpanded.GetProperty("showBorder").GetBoolean());
            Assert.False(outerExpanded.TryGetProperty("selectAction", out _));
            var expHeader = outerExpanded.GetProperty("items")[0];
            Assert.Equal("Container", expHeader.GetProperty("type").GetString());
            Assert.Equal("medium", expHeader.GetProperty("spacing").GetString());
            Assert.True(expHeader.TryGetProperty("selectAction", out _));
            var expBody = outerExpanded.GetProperty("items")[1];
            Assert.True(expBody.GetProperty("separator").GetBoolean());
            Assert.Equal("medium", expBody.GetProperty("spacing").GetString());

            // Verify first interactive timeline row uses 0-padding rounded Container -> Container(spacing="large", selectAction)
            var firstRow = expBody.GetProperty("items")[0];
            var rowPillClip = firstRow.GetProperty("columns")[3].GetProperty("items")[0];
            Assert.Equal("Container", rowPillClip.GetProperty("type").GetString());
            Assert.True(rowPillClip.GetProperty("roundedCorners").GetBoolean());
            Assert.False(rowPillClip.TryGetProperty("showBorder", out _));
            var rowClickable = rowPillClip.GetProperty("items")[0];
            Assert.Equal("Container", rowClickable.GetProperty("type").GetString());
            Assert.Equal("large", rowClickable.GetProperty("spacing").GetString());
            Assert.Equal("26px", rowClickable.GetProperty("minHeight").GetString());
            Assert.True(rowClickable.TryGetProperty("selectAction", out _));
        }

        Assert.Contains("\"style\":\"default\"", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"roundedCorners\":true", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"showBorder\":true", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"minHeight\":\"26px\"", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("strut_1x26.png", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"backgroundImage\"", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\":\"TextBlock\"", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"highlight\":true", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("${evil_expr}", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("${evil_expr}", expanded.DataJson, StringComparison.Ordinal);

        // Verify collapsed-row card has ZERO RichTextBlock inside any selectAction Container (prevents WinUI 3 RichTextBlock
        // from swallowing pointer clicks on header/row text!) and ZERO TextRun.selectAction underlines!
        var rowsClosed = ExecutionTraceCardBuilder.Build(
            nodes,
            new ExecutionTraceCardOptions(
                IsDark: true,
                IsCardExpanded: true,
                IsRunning: true,
                MessageStatus: MessageStatus.Streaming,
                TotalElapsedMs: 95_500,
                AssetStore: store,
                LeadingHeader: new AssistantHeaderInfo("deepseek-flash", "file:///C:/cache/ds.png", "4.2s · 286 tok · 112 tok/s")));
        using (var closedDoc = JsonDocument.Parse(rowsClosed.TemplateJson))
        {
            AssertNoTextRunHasSelectAction(closedDoc.RootElement);
            AssertNoRichTextBlockInsideSelectActionContainer(closedDoc.RootElement, insideSelectAction: false);
        }

        Assert.Contains("file:///C:/cache/ds.png", rowsClosed.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("deepseek-flash", rowsClosed.DataJson, StringComparison.Ordinal);
        Assert.Contains("4.2s · 286 tok · 112 tok/s", rowsClosed.DataJson, StringComparison.Ordinal);

        // Verify TrailingProse merges directly below the timeline card with spacing="medium" (≈18px) and disjoint DataJson bindings
        var compiledProse = AdaptiveMarkdownCompiler.Compile("第一段回复包含 ${safe_expr}。\n\n1. 要点一\n2. 要点二");
        var mergedCard = ExecutionTraceCardBuilder.Build(
            nodes,
            new ExecutionTraceCardOptions(
                IsDark: true,
                IsCardExpanded: false,
                IsRunning: false,
                MessageStatus: MessageStatus.Complete,
                TotalElapsedMs: 8700,
                AssetStore: store,
                LeadingHeader: new AssistantHeaderInfo("deepseek-flash", "file:///C:/cache/ds.png", "8.7s · 448 tok · 52 tok/s"),
                TrailingProse: compiledProse.Segments[0]));
        using (var mergedDoc = JsonDocument.Parse(mergedCard.TemplateJson))
        using (var mergedData = JsonDocument.Parse(mergedCard.DataJson))
        {
            var body = mergedDoc.RootElement.GetProperty("body");
            Assert.True(body.GetArrayLength() >= 3, "Merged card should contain header, timeline bar, and spliced prose blocks.");
            Assert.Equal("medium", body[2].GetProperty("spacing").GetString());
            AssertNoRichTextBlockInsideSelectActionContainer(mergedDoc.RootElement, insideSelectAction: false);
            Assert.Equal("第一段回复包含 ${safe_expr}。", mergedData.RootElement.GetProperty("t0").GetString());
        }

        Assert.DoesNotContain("${safe_expr}", mergedCard.TemplateJson, StringComparison.Ordinal);

        // Verify DirectWrite click-through label PNGs with inline badge are valid 3x transparent PNGs & cleanly ellipsize long strings
        var longLabel = store.GetTextLineAsset(
            [new TraceTextRun(new string('W', 160), ExtensionQuickAsk.Core.Charts.ChartColor.FromHex("#F0F0F4"), Bold: true)],
            isDark: true,
            maxWidthDip: 320,
            leadingBadge: new TraceInlineBadge("Bing RSS", TraceInlineBadgeVariant.Cyan));
        Assert.InRange(longLabel.WidthDip, 16, 320);
        Assert.Equal(ExecutionTraceAssetStore.LabelHeightDip, longLabel.HeightDip);
        var longLabelBytes = ReadFileUriBytes(longLabel.Uri);
        AssertValidPng(longLabelBytes, longLabel.WidthDip * 3, longLabel.HeightDip * 3);
        Assert.Equal(0, SamplePngPixel(longLabelBytes, 0, 0).A);

        // SafeLinkPolicy enforced: safe https links allowed, javascript: blocked
        Assert.Contains("https://www.eso.org/public/images/eso0932a/", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript:alert(1)", expanded.TemplateJson, StringComparison.Ordinal);

        // Expanded drawers include copy thinking action, grouped failed URLs, unified spine icons, and running pill GIF
        Assert.Contains(ExecutionTraceCardBuilder.ActionCopyThinking, expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("pill_anim_blue_d_", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("spn_web_run_", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("hdr_spin_d.gif", expanded.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("已跳过 3 个超时网页", expanded.DataJson, StringComparison.Ordinal);
        Assert.Contains("wikimedia / wikipedia", expanded.DataJson, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutionTraceHelper_ResolvesLegacyMessagesWithoutExecutionTraceJson_AndStripsDuplicateNotes()
    {
        using var zhScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var legacyMsg = new ChatMessage
        {
            Id = 42,
            Role = ChatMessageRole.Assistant,
            ReasoningContent = "先确认目标网页并分析要点。",
            Content = "> **联网搜索**（Bing RSS）· 「.NET 10」命中 6 条结果 · 1200 ms\n\n> **网页读取** · 已提取 [Official Docs](https://learn.microsoft.com/dotnet)（3,200 字）\n\n最终结论：性能显著提升。",
            ElapsedMs = 3500,
            Status = MessageStatus.Complete,
        };

        var nodes = ExecutionTraceHelper.ResolveForMessage(legacyMsg, out var cleanBody);
        Assert.Equal(3, nodes.Count);
        Assert.Equal(ExecutionTraceNodeKind.Thinking, nodes[0].Kind);
        Assert.Equal(ExecutionTraceNodeKind.WebSearch, nodes[1].Kind);
        Assert.Equal("Bing RSS", nodes[1].EngineName);
        Assert.Equal(6, nodes[1].ResultCount);
        Assert.Equal(ExecutionTraceNodeKind.WebFetch, nodes[2].Kind);
        Assert.Equal("learn.microsoft.com", nodes[2].Host);
        Assert.Equal("最终结论：性能显著提升。", cleanBody);
    }

    [Fact]
    public async Task ChatTaskManager_RecordsInterleavedThinkingSearchAndWebFetchTrace_AndPersistsToSqlite()
    {
        using var zhScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var dbPath = Path.Combine(CreateTempDir(), "trace.db");
        using var repo = new SqliteChatRepository(dbPath);
        repo.Initialize();

        using var searchHttpClient = new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    <rss version="2.0"><channel>
                      <item>
                        <title>ESO Milky Way</title>
                        <link>https://www.eso.org/public/images/eso0932a/</link>
                        <description>360 panorama from Paranal.</description>
                      </item>
                    </channel></rss>
                    """,
                    Encoding.UTF8,
                    "application/xml"),
            }));
        var searchService = new WebSearchService(_ => searchHttpClient);

        using var fetchClient = new HttpClient(new StubHandler((req, _) =>
        {
            if (req.RequestUri!.Host.Contains("eso.org", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html><head><title>ESO Panorama</title></head><body><p>High resolution panorama.</p></body></html>", Encoding.UTF8, "text/html"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
        }));

        var provider = new MultiStepTraceFakeProvider();
        var factory = new AiProviderFactory([provider]);
        var protector = new FakeSecretProtector();

        var observedLiveTraceNodeCounts = new List<int>();
        using var mgr = new ChatTaskManager(
            repo,
            protector,
            factory,
            () => GlobalChatSettings.Default with { EnableWebSearchToolsInChat = true, StreamThrottleMs = 10 },
            () => true,
            webSearchService: searchService,
            overrideWebFetchClient: fetchClient);

        mgr.SessionUpdated += info =>
        {
            var snap = mgr.GetLiveSnapshot(info.SessionId);
            if (snap?.TraceNodes is { Count: > 0 } tn)
            {
                observedLiveTraceNodeCounts.Add(tn.Count);
            }
        };

        var session = mgr.CreateQuickSessionAndSend("找一张高分辨率银河系全景图");
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (mgr.IsSessionRunning(session.Id) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        Assert.False(mgr.IsSessionRunning(session.Id));
        Assert.NotEmpty(observedLiveTraceNodeCounts);

        var persisted = repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, persisted.Status);
        Assert.Contains("银河系全景图如下", persisted.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **联网搜索**", persisted.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **网页读取**", persisted.Content, StringComparison.Ordinal);

        var trace = ExecutionTraceCodec.Deserialize(persisted.ExecutionTraceJson);
        Assert.Equal(4, trace.Count);
        Assert.Equal(ExecutionTraceNodeKind.Thinking, trace[0].Kind);
        Assert.Equal(ExecutionTraceStatus.Completed, trace[0].Status);
        Assert.Equal(ExecutionTraceNodeKind.WebSearch, trace[1].Kind);
        Assert.Equal(ExecutionTraceStatus.Completed, trace[1].Status);
        Assert.Equal(1, trace[1].ResultCount);
        Assert.Equal(ExecutionTraceNodeKind.Thinking, trace[2].Kind);
        Assert.Equal(ExecutionTraceNodeKind.WebFetch, trace[3].Kind);
        Assert.Equal("eso.org", trace[3].Host);
        Assert.Equal(ExecutionTraceStatus.Completed, trace[3].Status);
    }

    [Fact]
    public void FormatStreamingMarkdown_SuppressesReasoningAndToolStatusWhenLiveTracePanelActive()
    {
        var emptyWhileThinking = MarkdownConversationFormatter.FormatStreamingMarkdown(
            content: string.Empty,
            reasoning: "正在规划检索关键词",
            elapsedMs: 1200,
            collapseCompletedReasoning: false,
            activeToolStatus: "正在读取网页 science.nasa.gov…",
            suppressReasoningAndToolStatus: true);
        Assert.Equal(string.Empty, emptyWhileThinking);

        var proseOnly = MarkdownConversationFormatter.FormatStreamingMarkdown(
            content: "## 最终答案\n\n已完成核查。",
            reasoning: "正在规划检索关键词",
            elapsedMs: 4200,
            collapseCompletedReasoning: false,
            activeToolStatus: "正在读取网页 science.nasa.gov…",
            suppressReasoningAndToolStatus: true);
        Assert.Contains("## 最终答案", proseOnly, StringComparison.Ordinal);
        Assert.DoesNotContain("正在规划检索关键词", proseOnly, StringComparison.Ordinal);
        Assert.DoesNotContain("science.nasa.gov", proseOnly, StringComparison.Ordinal);
    }

    [Fact]
    public void TrySplitStreamingMessages_StaysOnStreamingFastPathWhenToolRowsAreInsertedAfterActiveAssistant()
    {
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, TurnIndex = 1, Role = ChatMessageRole.User, Content = "First question" },
            new() { Id = 2, TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = "First answer" },
            new() { Id = 3, TurnIndex = 1, Role = ChatMessageRole.Tool, Content = "{\"ok\":true}" },
            new() { Id = 4, TurnIndex = 2, Role = ChatMessageRole.User, Content = "Search Mercury images" },
            new() { Id = 5, TurnIndex = 2, Role = ChatMessageRole.Assistant, Content = string.Empty, Status = MessageStatus.Streaming },
            new() { Id = 6, TurnIndex = 2, Role = ChatMessageRole.Tool, Content = "{\"results\":[]}" },
            new() { Id = 7, TurnIndex = 2, Role = ChatMessageRole.Tool, Content = "{\"url\":\"https://science.nasa.gov\"}" },
        };

        var matched = ExecutionTraceHelper.TrySplitStreamingMessages(messages, activeMessageId: 5, out var activeMsg, out var stableMessages);

        Assert.True(matched);
        Assert.Equal(5, activeMsg.Id);
        // Stable slice preserves Turn 1 (including Turn 1 Tool row for historical citations) + Turn 2 User,
        // while excluding active Turn 2 Assistant (Id=5) and active Turn 2 Tool rows (Id=6, 7)!
        Assert.Equal([1L, 2L, 3L, 4L], stableMessages.Select(static m => m.Id).ToArray());
    }

    [Fact]
    public async Task ChatTaskManager_DoesNotChurnTraceRevisionPerReasoningToken()
    {
        using var zhScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var dbPath = Path.Combine(CreateTempDir(), "trace_rev_churn.db");
        using var repo = new SqliteChatRepository(dbPath);
        repo.Initialize();

        var provider = new TokenByTokenReasoningFakeProvider();
        var factory = new AiProviderFactory([provider]);
        var protector = new FakeSecretProtector();

        var distinctRevisions = new HashSet<int>();
        using var mgr = new ChatTaskManager(
            repo,
            protector,
            factory,
            () => GlobalChatSettings.Default with { EnableWebSearchToolsInChat = false, StreamThrottleMs = 1 },
            () => true);

        mgr.SessionUpdated += info =>
        {
            var snap = mgr.GetLiveSnapshot(info.SessionId);
            if (snap is not null)
            {
                distinctRevisions.Add(snap.TraceRevision);
            }
        };

        var session = mgr.CreateQuickSessionAndSend("Explain Mercury orbit");
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (mgr.IsSessionRunning(session.Id) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.False(mgr.IsSessionRunning(session.Id));
        // 60 reasoning token chunks must collapse into <= 4 TraceRevision transitions (start, locked headline, done), never 60!
        Assert.True(distinctRevisions.Count <= 4, $"Expected <= 4 TraceRevision updates across 60 reasoning tokens, observed {distinctRevisions.Count}.");
    }

    [Fact]
    public void ExecutionTraceAssetStore_RendersOfficialSearchEngineLogos_AndFallsBackToDefaultMagnifier()
    {
        var uiAssetsDir = ResolveUiProjectDirectory();
        Assert.True(Directory.Exists(Path.Combine(uiAssetsDir, "Assets", "Icons", "Brands")), $"UI brand assets not found at {uiAssetsDir}");

        var store = new ExecutionTraceAssetStore(CreateTempDir(), uiAssetsDir);

        var allPlatforms = new (string? Id, string? Name, string ExpectedBrand)[]
        {
            (WebSearchEngineIds.Bing, "Bing RSS", WebSearchEngineIds.Bing),
            (null, "Bing RSS", WebSearchEngineIds.Bing),
            (WebSearchEngineIds.DuckDuckGo, "DuckDuckGo", WebSearchEngineIds.DuckDuckGo),
            (WebSearchEngineIds.Tavily, "Tavily", WebSearchEngineIds.Tavily),
            (WebSearchEngineIds.Brave, "Brave Search", WebSearchEngineIds.Brave),
            (WebSearchEngineIds.Serper, "Serper (Google)", WebSearchEngineIds.Serper),
            (null, "Google", WebSearchEngineIds.Serper),
            (WebSearchEngineIds.Bocha, "Bocha", WebSearchEngineIds.Bocha),
            (WebSearchEngineIds.SearXng, "SearXNG", WebSearchEngineIds.SearXng),
        };

        foreach (var (id, name, expectedBrand) in allPlatforms)
        {
            Assert.Equal(expectedBrand, ExecutionTraceHelper.ResolveSearchEngineBrandId(id, name));

            foreach (var isDark in new[] { true, false })
            {
                var logoUri = store.GetSearchEngineIconUri(id, name, isDark, animateEntrance: false);
                Assert.Contains($"ico_eng_{expectedBrand}_", logoUri, StringComparison.Ordinal);
                var pngBytes = ReadFileUriBytes(logoUri);
                AssertValidPng(pngBytes, 48, 48);

                var enterUri = store.GetSearchEngineIconUri(id, name, isDark, animateEntrance: true);
                Assert.Contains($"ico_eng_{expectedBrand}_enter_", enterUri, StringComparison.Ordinal);
                AssertValidPlayOnceGif(ReadFileUriBytes(enterUri), 32, 32, minFrames: 12);
            }
        }

        // Unknown / custom / auto engine cleanly falls back to default magnifier icon!
        Assert.Null(ExecutionTraceHelper.ResolveSearchEngineBrandId(WebSearchEngineIds.Auto, "CustomUnknownSearch"));
        var fallbackUri = store.GetSearchEngineIconUri(WebSearchEngineIds.Auto, "CustomUnknownSearch", isDark: true);
        Assert.Contains("ico_srch_d.png", fallbackUri, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutionTraceCardBuilder_AnimatesOnlyEnteringAndJustCompletedRows_WhileKeepingExistingRowsStatic()
    {
        var uiAssetsDir = ResolveUiProjectDirectory();
        var store = new ExecutionTraceAssetStore(CreateTempDir(), uiAssetsDir);
        var nodes = BuildDesignReferenceNodes();
        nodes[^1].Status = ExecutionTraceStatus.Completed;
        nodes[^1].ElapsedMs = 1500;
        var rows = ExecutionTraceHelper.BuildDisplayRows(nodes);

        // Suppose Row 1 (WebSearch / Bing) is newly entered and Row 4 (eso.org WebFetch) just completed
        var payload = ExecutionTraceCardBuilder.Build(
            nodes,
            new ExecutionTraceCardOptions(
                IsDark: true,
                IsCardExpanded: true,
                IsRunning: false,
                MessageStatus: MessageStatus.Complete,
                TotalElapsedMs: 12_400,
                AssetStore: store,
                EnteringRowIds: new HashSet<string>(StringComparer.Ordinal) { rows[1].RowId },
                JustCompletedRowIds: new HashSet<string>(StringComparer.Ordinal) { rows[4].RowId },
                AnimateHeaderCompletion: true));

        // Entering search row uses Bing spine entrance GIF (official logo animated on unified spine!)
        Assert.Contains("spn_eng_bing_enter_11_d.gif", payload.TemplateJson, StringComparison.Ordinal);
        // Just-completed WebFetch row uses emerald globe completion ripple GIF on unified spine!
        Assert.Contains("spn_web_done_11_d.gif", payload.TemplateJson, StringComparison.Ordinal);
        // Header completion checkmark animates
        Assert.Contains("hdr_ok_enter_d.gif", payload.TemplateJson, StringComparison.Ordinal);
        // Already-settled Row 0 (Thinking) stays on static spine PNG!
        Assert.Contains("spn_think_01_d.png", payload.TemplateJson, StringComparison.Ordinal);
    }

    [Fact]
    public void CompactTurnCardBuilder_BuildsSafeUserPromptBar()
    {
        using var zhScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var store = new ExecutionTraceAssetStore(CreateTempDir());

        // Compact User Prompt Bar isolates ${expr} in DataJson and uses rounded bordered container
        var promptCard = CompactTurnCardBuilder.BuildUserPromptCard(
            turnIndex: 2,
            promptText: "帮我解释 Java 21 ${virtual_threads}",
            isDark: true,
            assetStore: store);

        using (var tDoc = JsonDocument.Parse(promptCard.TemplateJson))
        using (var dDoc = JsonDocument.Parse(promptCard.DataJson))
        {
            Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("#2", dDoc.RootElement.GetProperty("turnTag").GetString());
            Assert.Equal("帮我解释 Java 21 ${virtual_threads}", dDoc.RootElement.GetProperty("prompt").GetString());
        }

        Assert.Contains("\"roundedCorners\":true", promptCard.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"showBorder\":true", promptCard.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("turnidx_2_d.png", promptCard.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("${virtual_threads}", promptCard.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\":\"TextBlock\"", promptCard.TemplateJson, StringComparison.Ordinal);
    }

    private static string ResolveUiProjectDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "ExtensionQuickAsk");
            if (Directory.Exists(Path.Combine(candidate, "Assets", "Icons", "Brands")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException($"Could not locate ExtensionQuickAsk/Assets/Icons/Brands starting from {AppContext.BaseDirectory}");
    }

    private static void AssertNoTextRunHasSelectAction(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("type", out var typeProp) &&
                typeProp.ValueKind == JsonValueKind.String &&
                string.Equals(typeProp.GetString(), "TextRun", StringComparison.Ordinal))
            {
                Assert.False(element.TryGetProperty("selectAction", out _), "TextRun in header/timeline row must not have selectAction (causes WinUI 3 Hyperlink underline).");
            }

            foreach (var prop in element.EnumerateObject())
            {
                AssertNoTextRunHasSelectAction(prop.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertNoTextRunHasSelectAction(item);
            }
        }
    }

    private static void AssertNoRichTextBlockInsideSelectActionContainer(JsonElement element, bool insideSelectAction)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var hasSelectAction = element.TryGetProperty("selectAction", out _);
            var nextInside = insideSelectAction || hasSelectAction;
            if (insideSelectAction &&
                element.TryGetProperty("type", out var typeProp) &&
                typeProp.ValueKind == JsonValueKind.String &&
                string.Equals(typeProp.GetString(), "RichTextBlock", StringComparison.Ordinal))
            {
                Assert.Fail("RichTextBlock inside a selectAction Container swallows clicks in WinUI 3 AdaptiveCards; use DirectWrite Image labels instead.");
            }

            foreach (var prop in element.EnumerateObject())
            {
                if (string.Equals(prop.Name, "selectAction", StringComparison.Ordinal))
                {
                    continue;
                }

                AssertNoRichTextBlockInsideSelectActionContainer(prop.Value, nextInside);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertNoRichTextBlockInsideSelectActionContainer(item, insideSelectAction);
            }
        }
    }

    private static List<ExecutionTraceNode> BuildDesignReferenceNodes() =>
    [
        new ExecutionTraceNode
        {
            Id = "t1",
            Kind = ExecutionTraceNodeKind.Thinking,
            Status = ExecutionTraceStatus.Completed,
            Summary = "规划检索关键词与高分辨率图源",
            DetailText = "规划检索关键词与高分辨率图源。\n优先搜索 ESO 与 NASA 官方天文台图库。",
            ElapsedMs = 1400,
        },
        new ExecutionTraceNode
        {
            Id = "ws1",
            Kind = ExecutionTraceNodeKind.WebSearch,
            Status = ExecutionTraceStatus.Completed,
            ToolName = WebSearchAiToolExecutor.WebSearchToolName,
            EngineName = "Bing RSS",
            Summary = "Milky Way panorama 360 photo European Southern Observatory",
            ResultCount = 8,
            ElapsedMs = 2900,
            SearchHits =
            [
                new ExecutionTraceSearchHit
                {
                    Title = "ESO Gigapixel Milky Way Panorama",
                    Url = "https://www.eso.org/public/images/eso0932a/",
                    Host = "eso.org",
                    Snippet = "Full 360-degree panorama from Paranal.",
                },
            ],
        },
        new ExecutionTraceNode
        {
            Id = "wf1",
            Kind = ExecutionTraceNodeKind.WebFetch,
            Status = ExecutionTraceStatus.Timeout,
            ToolName = WebSearchAiToolExecutor.FetchWebPageToolName,
            Url = "https://upload.wikimedia.org/a",
            Host = "upload.wikimedia.org",
            TimeoutSeconds = 12,
            ElapsedMs = 12000,
            ErrorMessage = "请求超时（12s）",
        },
        new ExecutionTraceNode
        {
            Id = "wf2",
            Kind = ExecutionTraceNodeKind.WebFetch,
            Status = ExecutionTraceStatus.Timeout,
            ToolName = WebSearchAiToolExecutor.FetchWebPageToolName,
            Url = "https://en.wikipedia.org/wiki/Milky_Way",
            Host = "en.wikipedia.org",
            TimeoutSeconds = 12,
            ElapsedMs = 12000,
            ErrorMessage = "请求超时（12s）",
        },
        new ExecutionTraceNode
        {
            Id = "wf3",
            Kind = ExecutionTraceNodeKind.WebFetch,
            Status = ExecutionTraceStatus.Timeout,
            ToolName = WebSearchAiToolExecutor.FetchWebPageToolName,
            Url = "https://commons.wikimedia.org/wiki/File:Milky_Way.jpg",
            Host = "commons.wikimedia.org",
            TimeoutSeconds = 12,
            ElapsedMs = 12000,
            ErrorMessage = "请求超时（12s）",
        },
        new ExecutionTraceNode
        {
            Id = "t2",
            Kind = ExecutionTraceNodeKind.Thinking,
            Status = ExecutionTraceStatus.Completed,
            Summary = "跳过超时维基节点，切换官方天文台图源",
            DetailText = "跳过超时维基节点，切换官方天文台图源。",
            ElapsedMs = 1900,
        },
        new ExecutionTraceNode
        {
            Id = "wf4",
            Kind = ExecutionTraceNodeKind.WebFetch,
            Status = ExecutionTraceStatus.Completed,
            ToolName = WebSearchAiToolExecutor.FetchWebPageToolName,
            Url = "https://www.eso.org/public/images/eso0932a/",
            Host = "eso.org",
            PageTitle = "ESO Milky Way Panorama",
            CharCount = 5400,
            ElapsedMs = 1800,
        },
        new ExecutionTraceNode
        {
            Id = "wf5",
            Kind = ExecutionTraceNodeKind.WebFetch,
            Status = ExecutionTraceStatus.Running,
            ToolName = WebSearchAiToolExecutor.FetchWebPageToolName,
            Url = "https://science.nasa.gov/universe/galaxies/milky-way/",
            Host = "science.nasa.gov",
        },
    ];

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"quickask_trace_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempPaths.Add(dir);
        return dir;
    }

    private static byte[] ReadFileUriBytes(string uri) =>
        File.ReadAllBytes(new Uri(uri).LocalPath);

    private static void AssertValidPng(byte[] bytes, int expectedWidth, int expectedHeight)
    {
        Assert.True(bytes.Length > 40, $"PNG too small ({bytes.Length} bytes).");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);
        Assert.Equal(expectedWidth, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
        Assert.Equal(expectedHeight, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
    }

    private static (byte R, byte G, byte B, byte A) SamplePngPixel(byte[] pngBytes, int px, int py)
    {
        var width = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(20, 4));
        using var idat = new MemoryStream();
        var pos = 8;
        while (pos + 12 <= pngBytes.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(pos, 4));
            var type = Encoding.ASCII.GetString(pngBytes, pos + 4, 4);
            if (type == "IDAT" && len > 0)
            {
                idat.Write(pngBytes, pos + 8, len);
            }
            else if (type == "IEND")
            {
                break;
            }

            pos += 12 + len;
        }

        var stride = width * 4;
        var raw = new byte[(stride + 1) * height];
        idat.Position = 0;
        using (var zlib = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionMode.Decompress))
        {
            var total = 0;
            while (total < raw.Length)
            {
                var n = zlib.Read(raw, total, raw.Length - total);
                if (n <= 0)
                {
                    break;
                }

                total += n;
            }
        }

        var recon = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var dstRow = y * stride;
            var prevRow = (y - 1) * stride;
            for (var x = 0; x < stride; x++)
            {
                var cur = raw[(y * (stride + 1)) + 1 + x];
                var a = x >= 4 ? recon[dstRow + x - 4] : 0;
                var b = y > 0 ? recon[prevRow + x] : 0;
                var c = (x >= 4 && y > 0) ? recon[prevRow + x - 4] : 0;
                recon[dstRow + x] = filter switch
                {
                    0 => cur,
                    1 => unchecked((byte)(cur + a)),
                    2 => unchecked((byte)(cur + b)),
                    3 => unchecked((byte)(cur + ((a + b) >> 1))),
                    4 => unchecked((byte)(cur + Paeth(a, b, c))),
                    _ => cur,
                };
            }
        }

        var off = (py * stride) + (px * 4);
        return (recon[off], recon[off + 1], recon[off + 2], recon[off + 3]);

        static int Paeth(int a, int b, int c)
        {
            var p = a + b - c;
            var pa = Math.Abs(p - a);
            var pb = Math.Abs(p - b);
            var pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
        }
    }

    private static void AssertValidAnimatedGif(byte[] bytes, int expectedWidth, int expectedHeight, int minFrames)
    {
        Assert.True(bytes.Length > 100, $"GIF too small ({bytes.Length} bytes).");
        Assert.Equal("GIF89a", Encoding.ASCII.GetString(bytes, 0, 6));
        Assert.Equal(expectedWidth, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6, 2)));
        Assert.Equal(expectedHeight, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8, 2)));
        Assert.Contains("NETSCAPE2.0", Encoding.ASCII.GetString(bytes), StringComparison.Ordinal);
        Assert.Equal(0x3B, bytes[^1]);

        var frameCount = 0;
        for (var i = 0; i < bytes.Length - 7; i++)
        {
            if (bytes[i] == 0x21 && bytes[i + 1] == 0xF9 && bytes[i + 2] == 0x04)
            {
                frameCount++;
            }
        }

        Assert.True(frameCount >= minFrames, $"Expected >= {minFrames} GIF frames, got {frameCount}.");
    }

    private static void AssertValidPlayOnceGif(byte[] bytes, int expectedWidth, int expectedHeight, int minFrames)
    {
        Assert.True(bytes.Length > 100, $"Play-once GIF too small ({bytes.Length} bytes).");
        Assert.Equal("GIF89a", Encoding.ASCII.GetString(bytes, 0, 6));
        Assert.Equal(expectedWidth, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6, 2)));
        Assert.Equal(expectedHeight, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8, 2)));
        // Omitting NETSCAPE2.0 guarantees WIC / WinUI 3 plays the entrance animation once and holds the final frame
        Assert.DoesNotContain("NETSCAPE2.0", Encoding.ASCII.GetString(bytes), StringComparison.Ordinal);
        Assert.Equal(0x3B, bytes[^1]);

        var frameCount = 0;
        for (var i = 0; i < bytes.Length - 7; i++)
        {
            if (bytes[i] == 0x21 && bytes[i + 1] == 0xF9 && bytes[i + 2] == 0x04)
            {
                frameCount++;
            }
        }

        Assert.True(frameCount >= minFrames, $"Expected >= {minFrames} play-once GIF frames, got {frameCount}.");
    }

    public void Dispose()
    {
        foreach (var path in _tempPaths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plainText) => plainText;

        public string Unprotect(string protectedText) => protectedText;

        public string CreateDisplayHint(string plainText) => "****";
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request, cancellationToken));
    }

    private sealed class MultiStepTraceFakeProvider : IAiChatProvider
    {
        private int _round;

        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var r = _round++;
            await Task.Yield();
            if (r == 0)
            {
                yield return new AiStreamChunk(AiChunkKind.Reasoning, "规划检索关键词与高分辨率图源。");
                yield return new AiStreamChunk(
                    AiChunkKind.ToolCall,
                    string.Empty,
                    ToolCallId: "call_ws_1",
                    ToolName: WebSearchAiToolExecutor.WebSearchToolName,
                    ToolArgumentsJson: """{"query":"Milky Way panorama ESO","max_results":5}""");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 80, OutputTokens: 30);
                yield break;
            }

            if (r == 1)
            {
                yield return new AiStreamChunk(AiChunkKind.Reasoning, "筛选官方 ESO 天文台页面读取高分辨率原图。");
                yield return new AiStreamChunk(
                    AiChunkKind.ToolCall,
                    string.Empty,
                    ToolCallId: "call_wf_1",
                    ToolName: WebSearchAiToolExecutor.FetchWebPageToolName,
                    ToolArgumentsJson: """{"url":"https://www.eso.org/public/images/eso0932a/"}""");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 160, OutputTokens: 35);
                yield break;
            }

            yield return new AiStreamChunk(AiChunkKind.Content, "银河系全景图如下：来自 ESO 官方图库的高分辨率 360° 全景。");
            yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 240, OutputTokens: 45);
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            CancellationToken cancellationToken,
            string? overrideModel = null) =>
            Task.FromResult(new ConnectionTestResult(true, "OK", 10, 200));

        public Task<ModelFetchResult> FetchModelsAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelFetchResult(true, [], string.Empty));
    }

    private sealed class TokenByTokenReasoningFakeProvider : IAiChatProvider
    {
        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var words = new[]
            {
                "I ", "got ", "one ", "verified ", "orbital ", "period ", "value ", "for ", "Mercury ", "from ",
                "NASA ", "factsheet.\n", "Let ", "me ", "double ", "check ", "eccentricity ", "and ", "perihelion ", "precession ",
                "with ", "general ", "relativity ", "corrections ", "across ", "all ", "observed ", "centuries ", "before ", "writing ",
                "a ", "clear ", "concise ", "summary ", "in ", "Chinese ", "for ", "the ", "user ", "with ",
                "accurate ", "astronomical ", "units ", "and ", "no ", "extra ", "fluff ", "or ", "unverified ", "numbers ",
                "anywhere ", "in ", "the ", "final ", "answer ", "body ", "text ", "stream ", "output ", "now.",
            };
            foreach (var w in words)
            {
                await Task.Yield();
                yield return new AiStreamChunk(AiChunkKind.Reasoning, w);
            }

            yield return new AiStreamChunk(AiChunkKind.Content, "水星公转周期约为 87.97 地球日。");
            yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 50, OutputTokens: 20);
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            CancellationToken cancellationToken,
            string? overrideModel = null) =>
            Task.FromResult(new ConnectionTestResult(true, "OK", 10, 200));

        public Task<ModelFetchResult> FetchModelsAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelFetchResult(true, [], string.Empty));
    }
}
