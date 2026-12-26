using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class StreamingMarkdownRenderingTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    [Fact]
    public void FormatStreamingMarkdown_PreservesLiveMarkdownSyntax_ClosesUnclosedTrailingFence_AndOmitsTrailingDivider()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);

        const string partialReply = """
            ### 访问第二个业务系统（已登录，体验核心）

            这是一个包含 **粗体** 和 `inline()` 的段落。

            ```mermaid
            sequenceDiagram
                autonumber
                participant U as 浏览器
                participant B as 业务系统B (SP)
            """;

        var rendered = MarkdownConversationFormatter.FormatStreamingMarkdown(
            partialReply,
            reasoning: null,
            elapsedMs: 4800,
            collapseCompletedReasoning: true,
            activeToolStatus: null);

        // Live Markdown structure stays intact (never stripped to raw plain text)
        Assert.Contains("### 访问第二个业务系统（已登录，体验核心）", rendered, StringComparison.Ordinal);
        Assert.Contains("**粗体**", rendered, StringComparison.Ordinal);
        Assert.Contains("`inline()`", rendered, StringComparison.Ordinal);

        // Unclosed trailing fence is stabilized so Markdig renders a clean fenced block
        Assert.EndsWith("\n```", rendered, StringComparison.Ordinal);
        // No trailing thematic break --- at stream tail
        Assert.DoesNotContain("\n---", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatStreamingMarkdown_ClosesUnclosedFenceBeforeToolStatusFooter_AndClosesDisplayMath()
    {
        const string openCode = "```csharp\nvar x = 1;";
        var withTool = MarkdownConversationFormatter.FormatStreamingMarkdown(
            openCode,
            reasoning: null,
            elapsedMs: 1200,
            collapseCompletedReasoning: true,
            activeToolStatus: "Web Search");

        Assert.Contains("var x = 1;\n```\n\n*⏳ Web Search*", withTool, StringComparison.Ordinal);

        const string openMath = "Formula:\n\n$$\nE = mc^2";
        var stabilizedMath = MarkdownConversationFormatter.StabilizeStreamingMarkdownTail(openMath);
        Assert.EndsWith("\n$$", stabilizedMath, StringComparison.Ordinal);

        // Already closed fence stays untouched
        const string closedCode = "```csharp\nvar ok = true;\n```";
        Assert.Equal(closedCode, MarkdownConversationFormatter.StabilizeStreamingMarkdownTail(closedCode));
    }

    [Fact]
    public async Task FormatStreamingMarkdown_PrewarmsClosedMermaidAndRemoteImagesWithoutInlineUiContainers_AndFinalViewShowsAnimatedSpinner()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var cacheDir = CreateTempDir();
        var releaseRender = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var diagramDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var renderer = new MermaidDiagramRenderer(
            cacheDirectory: cacheDir,
            localRenderer: async (_, _, ct) =>
            {
                await releaseRender.Task.WaitAsync(ct);
                return CreateMinimalValidPngBytes();
            },
            isDarkThemeDetector: () => true);
        renderer.DiagramRendered += () => diagramDone.TrySetResult(true);

        var settings = GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly };

        const string closedMermaidBlock = """
            ```mermaid
            sequenceDiagram
                A->>B: 1. Login
            ```
            """;
        const string streamingWithTwoMermaidBlocks = """
            ```mermaid
            sequenceDiagram
                A->>B: 1. Login
            ```

            ### 第二阶段

            ```mermaid
            sequenceDiagram
                participant U as 浏览器
            """;

        // Phase 1 (streaming): Closed Mermaid block queues background render immediately while emitting
        // zero-InlineUIContainer inline status text (preventing WinUI 3 LayoutCycleException during live ticks)
        var phase1 = MarkdownConversationFormatter.FormatStreamingMarkdown(
            streamingWithTwoMermaidBlocks,
            reasoning: null,
            elapsedMs: 2000,
            collapseCompletedReasoning: true,
            mermaidResolver: code => renderer.GetOrQueueRender(code, settings));

        Assert.DoesNotContain("![", phase1, StringComparison.Ordinal);
        Assert.Contains("正在渲染 Mermaid 图表", phase1, StringComparison.Ordinal);
        Assert.Contains("### 第二阶段", phase1, StringComparison.Ordinal);
        Assert.Contains("participant U as 浏览器", phase1, StringComparison.Ordinal);
        Assert.EndsWith("\n```", phase1, StringComparison.Ordinal);

        // Meanwhile, static TransformMermaidBlocks (finalized non-mutating view) emits fixed-size animated spinner GIF
        // and excludes ph_mermaid_load_ from ImageActionBar & Image Gallery
        var staticRendering = MarkdownConversationFormatter.TransformMermaidBlocks(
            closedMermaidBlock,
            code => renderer.GetOrQueueRender(code, settings));
        Assert.Contains("ph_mermaid_load_", staticRendering, StringComparison.Ordinal);
        Assert.Contains(".gif?--x-cmdpal-fit=none&--x-cmdpal-width=120&--x-cmdpal-height=120", staticRendering, StringComparison.Ordinal);
        var segmentsDuringRender = MarkdownConversationFormatter.SplitIntoRichSegments(staticRendering);
        Assert.DoesNotContain(segmentsDuringRender, static s => s.Kind == MarkdownSegmentKind.ImageActionBar);
        Assert.Empty(MarkdownImageProcessor.ExtractAllImages(staticRendering));

        // Phase 2: Render completes mid-stream -> streaming updates text to ready; static view emits cached PNG
        releaseRender.SetResult(true);
        await diagramDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var phase2Streaming = MarkdownConversationFormatter.FormatStreamingMarkdown(
            streamingWithTwoMermaidBlocks,
            reasoning: null,
            elapsedMs: 2500,
            collapseCompletedReasoning: true,
            mermaidResolver: code => renderer.GetOrQueueRender(code, settings));
        Assert.DoesNotContain("![", phase2Streaming, StringComparison.Ordinal);
        Assert.Contains("Mermaid 图表已就绪", phase2Streaming, StringComparison.Ordinal);

        var staticReady = MarkdownConversationFormatter.TransformMermaidBlocks(
            closedMermaidBlock,
            code => renderer.GetOrQueueRender(code, settings));
        Assert.DoesNotContain("ph_mermaid_load_", staticReady, StringComparison.Ordinal);
        Assert.Contains(".png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680", staticReady, StringComparison.Ordinal);
        Assert.Single(MarkdownImageProcessor.ExtractAllImages(staticReady));
    }

    [Fact]
    public void FormatStreamingMarkdown_FlattensBlockquotesTablesThematicBreaksAndPrewarmsRemoteImages()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var requestedUrls = new List<string>();

        const string toolAndImageReply = """
            > **联网搜索**（Bing RSS）· 命中 8 条结果

            > **网页读取** · 已提取 [ESO](https://www.eso.org/public/images/eso0932a/)

            ---

            # 银河系图片

            ![银河系全景](https://cdn.eso.org/images/screen/eso0932a.jpg)

            ![尚未输出完的图片](https://cdn.eso.org/images/partial

            | 来源 | 内容特点 |
            |---|---|
            | ESO 图库 | 银河全景、免费高分辨率 |
            | NASA 图库 | 哈勃星系图 |
            """;

        var rendered = MarkdownConversationFormatter.FormatStreamingMarkdown(
            toolAndImageReply,
            reasoning: null,
            elapsedMs: 5000,
            collapseCompletedReasoning: true,
            remoteImageResolver: req =>
            {
                requestedUrls.Add(req.CleanUrl);
                return new RemoteImageResolution(
                    RemoteImageLoadState.Loading,
                    LocalFilePath: null,
                    PlaceholderFilePath: @"C:\tmp\ph_load_demo_160x160_d_v2.gif",
                    PlaceholderLogicalWidth: 160,
                    PlaceholderLogicalHeight: 160,
                    ErrorMessage: null);
            });

        // Complete remote image WAS pre-warmed in background, while zero ![...](...) image InlineUIContainers enter streaming Body
        Assert.Single(requestedUrls);
        Assert.Equal("https://cdn.eso.org/images/screen/eso0932a.jpg", requestedUrls[0]);
        Assert.Contains("正在加载图片：银河系全景", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("ph_load_demo", rendered, StringComparison.Ordinal);
        // Incomplete streaming image fragment remains preserved
        Assert.Contains("![尚未输出完的图片](https://cdn.eso.org/images/partial", rendered, StringComparison.Ordinal);

        // Headings stay real Markdown; blockquotes, thematic breaks, and pipe tables are flattened away from InlineUIContainers
        Assert.Contains("# 银河系图片", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\n> ", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\n---", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("|---|", rendered, StringComparison.Ordinal);
        Assert.Contains("- **联网搜索**（Bing RSS）", rendered, StringComparison.Ordinal);
        Assert.Contains("- **ESO 图库** · 银河全景、免费高分辨率", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatStreamingMarkdown_DeduplicatesCollapsedReasoningDuringToolRounds_AndFormatsReasoningPreview()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);

        // Waiting for first token
        var waiting = MarkdownConversationFormatter.FormatStreamingMarkdown(null, null, 0, collapseCompletedReasoning: true);
        Assert.False(string.IsNullOrWhiteSpace(waiting));
        Assert.DoesNotContain("---", waiting, StringComparison.Ordinal);

        // Reasoning-only streaming emits last 6 lines without "> " blockquote prefixes
        var lines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"step {i}"));
        var thinking = MarkdownConversationFormatter.FormatStreamingMarkdown(string.Empty, lines, 2400, collapseCompletedReasoning: true);
        Assert.Contains("step 10", thinking, StringComparison.Ordinal);
        Assert.DoesNotContain("step 1  \n", thinking, StringComparison.Ordinal);
        Assert.DoesNotContain("\n> ", thinking, StringComparison.Ordinal);

        // Collapsed reasoning notice stays identical while reasoning grows during tool rounds
        const string body = "正在汇总结果…";
        var s1 = MarkdownConversationFormatter.FormatStreamingMarkdown(body, "thinking round 1", 3000, collapseCompletedReasoning: true);
        var s2 = MarkdownConversationFormatter.FormatStreamingMarkdown(body, "thinking round 1 + much longer trace 123456", 9500, collapseCompletedReasoning: true);
        Assert.Equal(s1, s2);
    }

    [Fact]
    public void StreamingMarkdownCadence_AdaptsIntervalsByLength_AndFlushesImmediatelyOnSemanticBoundaries()
    {
        var cadence = new StreamingMarkdownCadence();

        // 1. First render is always immediate
        var first = cadence.Evaluate(contentLength: 10, closedFenceCount: 0, activeToolStatus: null, nowTickMs: 1000);
        Assert.True(first.ShouldRenderNow);
        Assert.Equal(0, first.RetryAfterMs);
        cadence.MarkRendered(closedFenceCount: 0, activeToolStatus: null, nowTickMs: 1000);

        // 2. Short content (< 2000 chars) throttles to 180ms and returns exact remaining delay
        var shortThrottled = cadence.Evaluate(contentLength: 500, closedFenceCount: 0, activeToolStatus: null, nowTickMs: 1060);
        Assert.False(shortThrottled.ShouldRenderNow);
        Assert.Equal(120, shortThrottled.RetryAfterMs);

        var shortReady = cadence.Evaluate(contentLength: 500, closedFenceCount: 0, activeToolStatus: null, nowTickMs: 1180);
        Assert.True(shortReady.ShouldRenderNow);
        cadence.MarkRendered(closedFenceCount: 0, activeToolStatus: null, nowTickMs: 1180);

        // 3. Newly closed code fence bypasses throttle immediately
        var fenceClosed = cadence.Evaluate(contentLength: 1200, closedFenceCount: 1, activeToolStatus: null, nowTickMs: 1200);
        Assert.True(fenceClosed.ShouldRenderNow);
        cadence.MarkRendered(closedFenceCount: 1, activeToolStatus: null, nowTickMs: 1200);

        // 4. Tool status change bypasses throttle immediately
        var toolChanged = cadence.Evaluate(contentLength: 1200, closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1215);
        Assert.True(toolChanged.ShouldRenderNow);
        cadence.MarkRendered(closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1215);

        // 5. Medium (2000-6000) -> 260ms, Long (>6000) -> 360ms
        Assert.False(cadence.Evaluate(contentLength: 3500, closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1455).ShouldRenderNow);
        Assert.True(cadence.Evaluate(contentLength: 3500, closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1475).ShouldRenderNow);
        cadence.MarkRendered(closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1475);

        var longThrottled = cadence.Evaluate(contentLength: 8500, closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1675);
        Assert.False(longThrottled.ShouldRenderNow);
        Assert.Equal(160, longThrottled.RetryAfterMs);

        Assert.True(cadence.Evaluate(contentLength: 8500, closedFenceCount: 1, activeToolStatus: "Searching", nowTickMs: 1835).ShouldRenderNow);

        // 6. Fence counter counts only closed fences
        const string sample = "```csharp\na\n```\n\n```mermaid\nopen";
        Assert.Equal(1, StreamingMarkdownCadence.CountClosedFences(sample));
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"quickask_stream_md_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static byte[] CreateMinimalValidPngBytes()
    {
        var bytes = new byte[256];
        bytes[0] = 0x89;
        bytes[1] = 0x50;
        bytes[2] = 0x4E;
        bytes[3] = 0x47;
        bytes[4] = 0x0D;
        bytes[5] = 0x0A;
        bytes[6] = 0x1A;
        bytes[7] = 0x0A;
        return bytes;
    }
}
