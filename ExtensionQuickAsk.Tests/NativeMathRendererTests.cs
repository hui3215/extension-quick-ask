using System.Diagnostics;
using ExtensionQuickAsk.Core.Rendering;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class NativeMathRendererTests
{
    private static void AssertValidPng(byte[]? bytes)
    {
        Assert.NotNull(bytes);
        Assert.True(bytes!.Length > 80, $"Math PNG too small: {bytes.Length} bytes");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);
    }

    [Fact]
    public void NativeMathRenderer_MeetsM4AcceptanceCriteria_CoverageSpeedCjkAndErrorResilience()
    {
        string[] corpusFormulas =
        [
            @"E = mc^2",
            @"\alpha + \beta = \gamma",
            @"\frac{-b \pm \sqrt{b^2 - 4ac}}{2a}",
            @"\int_0^\infty e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}",
            @"\sum_{k=1}^{n} k^2 = \frac{n(n+1)(2n+1)}{6}",
            @"\prod_{i=1}^{n} x_i",
            @"\lim_{x \to 0} \frac{\sin x}{x} = 1",
            @"\operatorname{Attention}(Q, K, V) = \operatorname{softmax}\left(\frac{Q K^T}{\sqrt{d_k}}\right) V",
            @"\begin{pmatrix} 1 & 2 \\ 3 & 4 \end{pmatrix}",
            @"\begin{bmatrix} a & b \\ c & d \end{bmatrix}",
            @"\begin{cases} x^2 + 1, & x \ge 0 \\ -x, & x < 0 \end{cases}",
            @"\begin{aligned} a &= b + c \\ d &= e + f \end{aligned}",
            @"\text{其中 } x \in \mathbb{R}, \quad \boldsymbol{A} = I",
            @"\underbrace{a + b + \cdots + z}_{26 \text{ 个变量}} = \sum_{k=1}^{n} x_k",
            @"\nabla \cdot \mathbf{E} = \frac{\rho}{\varepsilon_0}",
            @"P(A \mid B) = \frac{P(B \mid A) P(A)}{P(B)}",
            @"\forall x \in \mathbb{N}, \exists y > x",
            @"\|x\|_2 = \sqrt{\sum_{i=1}^d |x_i|^2}",
            @"f'(x) = \frac{df}{dx}",
            @"A \cup B = B \cup A \iff A \cap B = B \cap A",
        ];

        // Warm up static CSharpMath + CJK font loading
        var warmup = NativeMathRenderer.RenderToPng("x^2 + 1");
        AssertValidPng(warmup.PngBytes);

        var cleanRenderCount = 0;
        var sw = Stopwatch.StartNew();
        foreach (var formula in corpusFormulas)
        {
            var res = NativeMathRenderer.RenderToPng(formula, isDisplayMode: true, isDark: true);
            Assert.True(res.Success);
            AssertValidPng(res.PngBytes);
            if (!res.UsedErrorFallback)
            {
                cleanRenderCount++;
            }
        }

        sw.Stop();
        var successRate = (double)cleanRenderCount / corpusFormulas.Length;
        var avgMs = sw.Elapsed.TotalMilliseconds / corpusFormulas.Length;

        Assert.True(successRate >= 0.95, $"Expected >= 95% clean math render rate, got {successRate:P1} ({cleanRenderCount}/{corpusFormulas.Length})");
        Assert.True(avgMs < 50.0, $"Expected fast math rendering, average was {avgMs:F1}ms/formula");
    }

    [Fact]
    public void NativeMathRenderer_RendersUnsupportedCommandGracefullyAndCachesByTheme()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_math_cache_{Guid.NewGuid():N}");
        try
        {
            var darkRenderer = new NativeMathRenderer(tempDir, () => true);
            var lightRenderer = new NativeMathRenderer(tempDir, () => false);

            // Unsupported command -> throwOnError: false fallback PNG (never crashes)
            var bad = NativeMathRenderer.RenderToPng(@"\totallyUnknownMacro{x}", isDark: true);
            Assert.True(bad.Success);
            Assert.True(bad.UsedErrorFallback);
            AssertValidPng(bad.PngBytes);

            // Dark vs Light disk caching
            var d1 = darkRenderer.RenderOrGetCached(@"\frac{1}{2}");
            var l1 = lightRenderer.RenderOrGetCached(@"\frac{1}{2}");
            Assert.True(d1.Success && File.Exists(d1.CachedFilePath));
            Assert.True(l1.Success && File.Exists(l1.CachedFilePath));
            Assert.NotEqual(d1.CachedFilePath, l1.CachedFilePath);

            // Cache hit reuses same file
            var d2 = darkRenderer.RenderOrGetCached(@"\frac{1}{2}");
            Assert.Equal(d1.CachedFilePath, d2.CachedFilePath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
