using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class Direct2DCanvasAndIconsTests
{
    private static void AssertValidPng(byte[] bytes)
    {
        Assert.True(bytes.Length > 80, $"PNG too small: {bytes.Length} bytes");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);
    }

    [Fact]
    public void NativeDirect2DCanvas_RendersPathsTransformsCjkEmojiAndClipLayersToValidPng()
    {
        using var canvas = new NativeDirect2DCanvas(320, 180, dpiScale: 2.0f, fontFamilyOverride: "Segoe UI");
        canvas.Clear(ChartColor.FromHex("#202020"));

        // Rounded rect + gradient + clip layer + transforms
        canvas.Save();
        canvas.SetClipRoundedRect(new ChartRect(8, 8, 304, 164), ChartCornerRadius.Uniform(8));
        canvas.FillRoundedRectGradient(
            new ChartRect(8, 8, 304, 164),
            ChartCornerRadius.Uniform(8),
            new ChartLinearGradient(
                new ChartPoint(8, 8),
                new ChartPoint(312, 172),
                ChartColor.FromHex("#252932"),
                ChartColor.FromHex("#1B1F27")));

        canvas.Translate(16, 16);
        var path = new DiagramPath()
            .MoveTo(0, 40)
            .CubicTo(40, 0, 80, 80, 120, 40)
            .QuadTo(160, 10, 200, 40);
        canvas.StrokePath(path, new DiagramStrokeStyle(ChartColor.FromHex("#60CDFF"), 2.0f, DashPattern: [4f, 3f]));

        canvas.FillPolygon(
            [new ChartPoint(220, 20), new ChartPoint(260, 40), new ChartPoint(220, 60), new ChartPoint(180, 40)],
            ChartColor.FromHex("#0078D4"));
        canvas.DrawEllipse(new ChartPoint(250, 95), 24, 16, ChartColor.FromHex("#10893E"), new DiagramStrokeStyle(ChartColor.White, 1.5f));
        canvas.Restore();

        // DirectWrite multiline CJK + Emoji text layout & measurement
        var font = new ChartFont("Segoe UI", 12f, Bold: false);
        var layoutOpts = new DiagramTextLayoutOptions(
            MaxWidth: 260f,
            WordWrap: true,
            Spans: [new DiagramTextSpan(0, 6, Bold: true)]);
        var measured = canvas.MeasureTextLayout("Fluent 原生 DirectWrite 渲染测试 🚀✅", font, layoutOpts);
        Assert.True(measured.Width > 40f);
        Assert.True(measured.Height > 10f);
        canvas.DrawTextLayout("Fluent 原生 DirectWrite 渲染测试 🚀✅", new ChartRect(20, 110, 260, 50), font, ChartColor.White, layoutOpts);

        var png = canvas.EncodePng();
        AssertValidPng(png);
    }

    [Fact]
    public void NativeDirect2DCanvas_Enforces16MegapixelMemoryCap()
    {
        // 4000 x 4000 at 2.0x would be 64 MP; must auto-clamp DPI so total pixels <= 16 MP (with ceiling rounding margin)
        using var canvas = new NativeDirect2DCanvas(4000, 4000, dpiScale: 2.0f);
        Assert.True(canvas.DpiScale <= 1.01f, $"Expected DPI scale clamped to ~1.0, got {canvas.DpiScale}");
        Assert.True((long)canvas.PixelWidth * canvas.PixelHeight <= NativeDirect2DCanvas.MaxPixelCount + 10_000);
    }

    [Fact]
    public void FluentIconPngRenderer_RendersAllBuiltInFluentIconsInBothThemes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_fluent_icons_{Guid.NewGuid():N}");
        try
        {
            foreach (var isDark in new[] { true, false })
            {
                var renderer = new FluentIconPngRenderer(tempDir, () => isDark);
                foreach (var name in new[] { "copy", "bulb", "chevron_down", "chevron_up", "globe" })
                {
                    var uri = renderer.GetOrRenderIconUri(name);
                    Assert.False(string.IsNullOrWhiteSpace(uri));
                    var localPath = new Uri(uri!).LocalPath;
                    Assert.True(File.Exists(localPath));
                    AssertValidPng(File.ReadAllBytes(localPath));
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DiagramRenderScheduler_EnforcesConcurrencyCapLifoPriorityAndCancellation()
    {
        using var scheduler = new DiagramRenderScheduler(maxConcurrency: 1);
        var gate = new TaskCompletionSource();
        var order = new List<int>();

        var first = scheduler.EnqueueAsync(async _ =>
        {
            await gate.Task;
            lock (order)
            {
                order.Add(1);
            }

            return 1;
        });

        var second = scheduler.EnqueueAsync(_ =>
        {
            lock (order)
            {
                order.Add(2);
            }

            return Task.FromResult(2);
        });

        using var cts = new CancellationTokenSource();
        var cancelled = scheduler.EnqueueAsync(_ => Task.FromResult(99), cts.Token);
        await cts.CancelAsync();

        var thirdLatest = scheduler.EnqueueAsync(_ =>
        {
            lock (order)
            {
                order.Add(3);
            }

            return Task.FromResult(3);
        });

        gate.SetResult();
        await Task.WhenAll(first, second, thirdLatest);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        // LIFO priority: after #1 completes, #3 (newest) executes before #2
        Assert.Equal([1, 3, 2], order);
    }

    [Fact]
    public void MigratedEChartAndImagePlaceholder_RenderCleanPngsOnDirect2DBackend()
    {
        var control = new EChartCanvasControl();
        var option = TokenUsageChartFactory.CreateDistributionDonutOption(
            "Breakdown",
            [("OpenAI", 1200), ("Claude", 800)],
            2000,
            true);
        var chart = control.RenderToPng(option, EChartTheme.FluentDark, logicalWidth: 540);
        AssertValidPng(chart.PngBytes);

        var placeholder = ImagePlaceholderRenderer.RenderPng(
            logicalWidth: 320,
            logicalHeight: 160,
            isDark: true,
            isError: false,
            altText: "Diagram Preview",
            host: "example.com");
        AssertValidPng(placeholder);
    }
}
