using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class RemoteImageCacheAndPlaceholderTests
{
    private static readonly byte[] MinimalValidPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    ];

    [Fact]
    public void PlaceholderRenderer_ResolvesContextAwareDimensionsAndProducesValidPngs()
    {
        Assert.Equal(
            (ImagePlaceholderRenderer.DefaultBlockWidth, ImagePlaceholderRenderer.DefaultBlockHeight),
            ImagePlaceholderRenderer.ResolveDimensions(null, null, isCompactContext: false));

        Assert.Equal(
            (ImagePlaceholderRenderer.DefaultCompactWidth, ImagePlaceholderRenderer.DefaultCompactHeight),
            ImagePlaceholderRenderer.ResolveDimensions(null, null, isCompactContext: true));

        var (wikiW, wikiH) = ImagePlaceholderRenderer.ResolveDimensions(
            null,
            null,
            isCompactContext: false,
            "https://commons.wikimedia.org/wiki/Special:FilePath/Tiananmen.jpg?width=400");
        Assert.Equal(400, wikiW);
        Assert.InRange(wikiH, 160, 240);

        var (tableW, tableH) = ImagePlaceholderRenderer.ResolveDimensions(
            null,
            null,
            isCompactContext: true,
            "https://commons.wikimedia.org/wiki/Special:FilePath/Tiananmen.jpg?width=200");
        Assert.Equal(200, tableW);
        Assert.InRange(tableH, 100, 140);

        foreach (var isDark in new[] { true, false })
        {
            foreach (var isError in new[] { false, true })
            {
                var png = ImagePlaceholderRenderer.RenderPng(
                    logicalWidth: isError ? 220 : 560,
                    logicalHeight: isError ? 130 : 240,
                    isDark: isDark,
                    isError: isError,
                    altText: "天安门城楼正立面",
                    host: "commons.wikimedia.org",
                    errorMessage: isError ? "图片不存在 (HTTP 404)" : null);

                Assert.True(png.Length > 200);
                Assert.Equal(0x89, png[0]);
                Assert.Equal(0x50, png[1]);
                Assert.Equal(0x4E, png[2]);
                Assert.Equal(0x47, png[3]);
            }
        }

        // Loading spinner size resolution & canonical SVG + animated GIF89a synthesis
        Assert.Equal(ImagePlaceholderRenderer.DefaultSpinnerBlockSize, ImagePlaceholderRenderer.ResolveLoadingSpinnerSize(null, null, isCompactContext: false));
        Assert.Equal(ImagePlaceholderRenderer.DefaultSpinnerCompactSize, ImagePlaceholderRenderer.ResolveLoadingSpinnerSize(null, null, isCompactContext: true));
        Assert.Equal(80, ImagePlaceholderRenderer.ResolveLoadingSpinnerSize(80, null, isCompactContext: false));

        var svg = ImagePlaceholderRenderer.RenderLoadingSvg();
        Assert.Contains("viewBox=\"0 0 160 160\"", svg, StringComparison.Ordinal);
        Assert.Contains("#60A5FA", svg, StringComparison.Ordinal);
        Assert.Contains("#818CF8", svg, StringComparison.Ordinal);
        Assert.Contains("#22D3EE", svg, StringComparison.Ordinal);
        Assert.Contains("animateTransform", svg, StringComparison.Ordinal);

        var darkGif = ImagePlaceholderRenderer.RenderLoadingSpinnerGif(160, isDark: true);
        var lightGif = ImagePlaceholderRenderer.RenderLoadingSpinnerGif(160, isDark: false);
        Assert.Same(darkGif, ImagePlaceholderRenderer.RenderLoadingSpinnerGif(160, isDark: true)); // memoized
        Assert.NotEqual(darkGif, lightGif); // theme-calibrated matte differs
        AssertValidAnimatedSpinnerGif(darkGif, expectedSize: 160, expectedFrames: ImagePlaceholderRenderer.SpinnerFrameCount);
        AssertValidAnimatedSpinnerGif(lightGif, expectedSize: 160, expectedFrames: ImagePlaceholderRenderer.SpinnerFrameCount);
    }

    [Fact]
    public async Task RemoteImageCacheService_EmitsPlaceholderWhileLoading_ThenCachesAndPersistsAcrossInstances()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_rem_test_{Guid.NewGuid():N}");
        var releaseDownload = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestCount = 0;

        using var handler = new StubHttpHandler(async (req, ct) =>
        {
            Interlocked.Increment(ref requestCount);
            await releaseDownload.Task.WaitAsync(ct);
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(MinimalValidPng),
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return resp;
        });

        try
        {
            const string url = "https://images.example.com/slow-photo.png";
            string cachedFilePath;

            using (var cache = new RemoteImageCacheService(
                       cacheDirectory: tempDir,
                       overrideHandler: handler,
                       notifyDebounceMs: 0))
            {
                cache.ImageUpdated += () => updated.TrySetResult(true);

                var initial = cache.ResolveOrQueue(new RemoteImageRequest(url, "慢速图片", null, null, IsCompactContext: false));
                Assert.Equal(RemoteImageLoadState.Loading, initial.State);
                Assert.Null(initial.LocalFilePath);
                Assert.False(string.IsNullOrWhiteSpace(initial.PlaceholderFilePath));
                Assert.True(File.Exists(initial.PlaceholderFilePath));
                Assert.EndsWith(".gif", initial.PlaceholderFilePath, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(ImagePlaceholderRenderer.DefaultSpinnerBlockSize, initial.PlaceholderLogicalWidth);
                Assert.Equal(ImagePlaceholderRenderer.DefaultSpinnerBlockSize, initial.PlaceholderLogicalHeight);

                // Reverse metadata lookup for placeholder returns Loading + original CleanRemoteUrl
                Assert.True(cache.TryGetPathMetadata(initial.PlaceholderFilePath, out var loadMeta));
                Assert.NotNull(loadMeta);
                Assert.Equal(RemoteImageLoadState.Loading, loadMeta!.State);
                Assert.Equal(url, loadMeta.CleanRemoteUrl);
                Assert.Null(loadMeta.CachedImagePath);

                // Release slow network response
                releaseDownload.SetResult(true);
                await updated.Task.WaitAsync(TimeSpan.FromSeconds(5));

                var ready = cache.ResolveOrQueue(new RemoteImageRequest(url, "慢速图片", null, null, IsCompactContext: false));
                Assert.Equal(RemoteImageLoadState.Ready, ready.State);
                Assert.False(string.IsNullOrWhiteSpace(ready.LocalFilePath));
                Assert.True(File.Exists(ready.LocalFilePath));
                Assert.EndsWith(".png", ready.LocalFilePath, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(1, requestCount);
                cachedFilePath = ready.LocalFilePath!;

                Assert.True(cache.TryGetPathMetadata(cachedFilePath, out var readyMeta));
                Assert.Equal(RemoteImageLoadState.Ready, readyMeta!.State);
                Assert.Equal(url, readyMeta.CleanRemoteUrl);
            }

            // Brand new cache instance (simulating app restart) hits disk cache immediately with zero HTTP calls
            using var restartedCache = new RemoteImageCacheService(
                cacheDirectory: tempDir,
                overrideHandler: handler,
                notifyDebounceMs: 0);
            var diskHit = restartedCache.ResolveOrQueue(new RemoteImageRequest(url, "慢速图片", null, null, IsCompactContext: false));
            Assert.Equal(RemoteImageLoadState.Ready, diskHit.State);
            Assert.Equal(cachedFilePath, diskHit.LocalFilePath);
            Assert.Equal(1, requestCount);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RemoteImageCacheService_HandlesFailuresTiffHtmlAndSupportsRetryRecovery()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_rem_err_{Guid.NewGuid():N}");
        var flakyAttempt = 0;

        using var handler = new StubHttpHandler((req, _) =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/flaky.png", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref flakyAttempt) == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }

                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(MinimalValidPng),
                };
                ok.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                return Task.FromResult(ok);
            }

            if (path.EndsWith("/scan.tif", StringComparison.Ordinal))
            {
                var tiff = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00]),
                };
                return Task.FromResult(tiff);
            }

            var html = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<!DOCTYPE html><html><body>Login</body></html>", Encoding.UTF8, "text/html"),
            };
            return Task.FromResult(html);
        });

        try
        {
            using var cache = new RemoteImageCacheService(tempDir, overrideHandler: handler, notifyDebounceMs: 0);

            // 1. 404 failure -> error placeholder -> retry -> Ready
            const string flakyUrl = "https://images.example.com/flaky.png";
            var failedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var recoveredSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                if (!failedSignal.Task.IsCompleted)
                {
                    failedSignal.TrySetResult(true);
                }
                else
                {
                    var probe = cache.ResolveOrQueue(new RemoteImageRequest(flakyUrl, "波动图", null, null, false));
                    if (probe.State == RemoteImageLoadState.Ready)
                    {
                        recoveredSignal.TrySetResult(true);
                    }
                }
            };

            _ = cache.ResolveOrQueue(new RemoteImageRequest(flakyUrl, "波动图", null, null, false));
            await failedSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var failedRes = cache.ResolveOrQueue(new RemoteImageRequest(flakyUrl, "波动图", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, failedRes.State);
            Assert.Contains("404", failedRes.ErrorMessage, StringComparison.Ordinal);
            Assert.True(File.Exists(failedRes.PlaceholderFilePath));

            Assert.True(cache.Retry(flakyUrl));
            await recoveredSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var recovered = cache.ResolveOrQueue(new RemoteImageRequest(flakyUrl, "波动图", null, null, false));
            Assert.Equal(RemoteImageLoadState.Ready, recovered.State);
            Assert.True(File.Exists(recovered.LocalFilePath));

            // 2. TIFF rejected cleanly with helpful message
            const string tiffUrl = "https://images.example.com/scan.tif";
            var tiffDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                var p = cache.ResolveOrQueue(new RemoteImageRequest(tiffUrl, "TIF", null, null, false));
                if (p.State == RemoteImageLoadState.Failed)
                {
                    tiffDone.TrySetResult(true);
                }
            };
            _ = cache.ResolveOrQueue(new RemoteImageRequest(tiffUrl, "TIF", null, null, false));
            await tiffDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var tiffRes = cache.ResolveOrQueue(new RemoteImageRequest(tiffUrl, "TIF", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, tiffRes.State);
            Assert.Contains("TIFF", tiffRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);

            // 3. HTML login wall rejected cleanly
            const string htmlUrl = "https://images.example.com/private.jpg";
            var htmlDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                var p = cache.ResolveOrQueue(new RemoteImageRequest(htmlUrl, "网页", null, null, false));
                if (p.State == RemoteImageLoadState.Failed)
                {
                    htmlDone.TrySetResult(true);
                }
            };
            _ = cache.ResolveOrQueue(new RemoteImageRequest(htmlUrl, "网页", null, null, false));
            await htmlDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var htmlRes = cache.ResolveOrQueue(new RemoteImageRequest(htmlUrl, "网页", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, htmlRes.State);
            Assert.Contains("网页", htmlRes.ErrorMessage, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task MarkdownPipeline_ReservesPlaceholdersForBlockAndTableImages_UpgradesActionCardsAndKeepsExportClean()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_md_ph_{Guid.NewGuid():N}");
        var releaseGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloadedCount = 0;
        var allDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var handler = new StubHttpHandler(async (req, ct) =>
        {
            await releaseGate.Task.WaitAsync(ct);
            if (req.RequestUri!.AbsolutePath.EndsWith("/broken.jpg", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            var ok = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(MinimalValidPng),
            };
            ok.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return ok;
        });

        try
        {
            using var cache = new RemoteImageCacheService(tempDir, overrideHandler: handler, notifyDebounceMs: 0);
            cache.ImageUpdated += () =>
            {
                if (Interlocked.Increment(ref downloadedCount) >= 3)
                {
                    allDone.TrySetResult(true);
                }
            };

            const string rawReply = """
                ![天安门城楼](https://commons.wikimedia.org/wiki/Special:FilePath/Gate.jpg)

                | 视角 | 图片 |
                |---|---|
                | 正立面 | ![](https://commons.wikimedia.org/wiki/Special:FilePath/Cell.jpg?width=200) |

                ![损坏图](https://commons.wikimedia.org/wiki/Special:FilePath/broken.jpg)

                ![Build](https://img.shields.io/badge/build-passing-brightgreen)
                """;

            RemoteImagePathMetadata? Lookup(string p) => cache.TryGetPathMetadata(p, out var m) ? m : null;

            // Phase 1: While downloading, block & table images emit fixed-size animated SVG-style spinner GIFs; badge stays direct pass-through
            var loadingMd = MarkdownImageProcessor.NormalizeForCmdPal(rawReply, remoteImageResolver: cache.ResolveOrQueue);
            Assert.Contains("ph_load_", loadingMd, StringComparison.Ordinal);
            Assert.Contains(".gif", loadingMd, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("--x-cmdpal-fit=none&--x-cmdpal-width=160&--x-cmdpal-height=160", loadingMd, StringComparison.Ordinal);
            Assert.Contains("--x-cmdpal-fit=none&--x-cmdpal-width=96&--x-cmdpal-height=96", loadingMd, StringComparison.Ordinal);
            Assert.Contains("https://img.shields.io/badge/build-passing-brightgreen?--x-cmdpal-fit=fit", loadingMd, StringComparison.Ordinal);

            var loadingSegments = MarkdownConversationFormatter.SplitIntoRichSegments(loadingMd, localPathMetadataLookup: Lookup);
            var loadingBars = loadingSegments.Where(s => s.Kind == MarkdownSegmentKind.ImageActionBar).ToList();
            Assert.Equal(2, loadingBars.Count); // standalone block + broken; table cell & badge excluded
            Assert.All(loadingBars, seg =>
            {
                Assert.Equal(RemoteImageLoadState.Loading, seg.Image!.LoadState);
                Assert.Null(seg.Image.LocalFilePath);
                Assert.NotNull(seg.Image.CleanRemoteUrl);
                var card = ImageActionCardBuilder.Build(seg.Image);
                Assert.Contains("加载中", card.Caption, StringComparison.Ordinal);
                Assert.Contains("\"openUrl\"", card.TemplateJson, StringComparison.Ordinal);
                Assert.DoesNotContain("\"open\"", card.TemplateJson, StringComparison.Ordinal);
            });

            // Phase 2: Release responses -> Ready image upgrades to RemoteCached; 404 image gets Retry button
            releaseGate.SetResult(true);
            await allDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var settledMd = MarkdownImageProcessor.NormalizeForCmdPal(rawReply, remoteImageResolver: cache.ResolveOrQueue);
            Assert.Contains("rem_", settledMd, StringComparison.Ordinal);
            Assert.Contains("ph_err_", settledMd, StringComparison.Ordinal);

            var settledSegments = MarkdownConversationFormatter.SplitIntoRichSegments(settledMd, localPathMetadataLookup: Lookup);
            var settledBars = settledSegments.Where(s => s.Kind == MarkdownSegmentKind.ImageActionBar).ToList();
            Assert.Equal(2, settledBars.Count);

            var readyBar = settledBars[0].Image!;
            Assert.Equal(MarkdownImageSourceKind.RemoteCached, readyBar.SourceKind);
            Assert.Equal(RemoteImageLoadState.Ready, readyBar.LoadState);
            Assert.True(File.Exists(readyBar.LocalFilePath));
            Assert.Equal("https://commons.wikimedia.org/wiki/Special:FilePath/Gate.jpg", readyBar.CleanRemoteUrl);
            var readyCard = ImageActionCardBuilder.Build(readyBar);
            using (JsonDocument.Parse(readyCard.TemplateJson))
            {
                Assert.Contains("已缓存", readyCard.Caption, StringComparison.Ordinal);
                Assert.Contains("\"open\"", readyCard.TemplateJson, StringComparison.Ordinal);
                Assert.Contains("\"copyImage\"", readyCard.TemplateJson, StringComparison.Ordinal);
                Assert.Contains("\"copyUrl\"", readyCard.TemplateJson, StringComparison.Ordinal);
            }

            var failedBar = settledBars[1].Image!;
            Assert.Equal(RemoteImageLoadState.Failed, failedBar.LoadState);
            Assert.Null(failedBar.LocalFilePath);
            var failedCard = ImageActionCardBuilder.Build(failedBar);
            using (JsonDocument.Parse(failedCard.TemplateJson))
            {
                Assert.Contains("404", failedCard.Caption, StringComparison.Ordinal);
                Assert.Contains("\"retry\"", failedCard.TemplateJson, StringComparison.Ordinal);
                Assert.Contains("\"openUrl\"", failedCard.TemplateJson, StringComparison.Ordinal);
                Assert.Contains("\"copyUrl\"", failedCard.TemplateJson, StringComparison.Ordinal);
            }

            // Phase 3: Exported Markdown remains completely free of placeholder or cached file URIs
            var session = new ChatSession
            {
                Id = "s-export",
                Title = "导出验证",
                ProviderId = AiProviderMetadata.OpenAiId,
                Model = "gpt-4o",
            };
            var exportMd = MarkdownConversationFormatter.BuildExportMarkdown(
                session,
                [new ChatMessage { Id = 1, SessionId = "s-export", TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = rawReply, Status = MessageStatus.Complete }]);
            Assert.DoesNotContain("ph_load_", exportMd, StringComparison.Ordinal);
            Assert.DoesNotContain("rem_", exportMd, StringComparison.Ordinal);
            Assert.Contains("https://commons.wikimedia.org/wiki/Special:FilePath/Gate.jpg", exportMd, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RemoteImageCacheService_BlocksDirectPrivateUrlsDnsPrivateIpsAnd302LoopbackRedirects()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_rem_ssrf_{Guid.NewGuid():N}");
        var requestedUris = new List<string>();

        using var handler = new StubHttpHandler((req, _) =>
        {
            lock (requestedUris)
            {
                requestedUris.Add(req.RequestUri!.AbsoluteUri);
            }

            if (req.RequestUri!.AbsoluteUri == "https://public.example.com/redirect-to-loopback.png")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("http://127.0.0.1:8080/secret.png");
                return Task.FromResult(redirect);
            }

            if (req.RequestUri.AbsoluteUri == "https://public.example.com/redirect-to-cdn.png")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                redirect.Headers.Location = new Uri("https://cdn.example.com/final.png");
                return Task.FromResult(redirect);
            }

            var ok = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(MinimalValidPng),
            };
            ok.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return Task.FromResult(ok);
        });

        Task<IPAddress[]> OfflineDns(string host, CancellationToken _) =>
            host.Equals("rebind.evil.test", StringComparison.OrdinalIgnoreCase)
                ? Task.FromResult(new[] { IPAddress.Parse("10.0.0.8") })
                : Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });

        try
        {
            using var cache = new RemoteImageCacheService(
                cacheDirectory: tempDir,
                overrideHandler: handler,
                notifyDebounceMs: 0,
                dnsResolver: OfflineDns);

            // 1. Direct loopback / private / metadata URLs are rejected synchronously with zero HTTP calls
            foreach (var blockedUrl in new[]
                     {
                         "http://127.0.0.1/secret.png",
                         "http://localhost:8080/a.png",
                         "http://169.254.169.254/latest/meta-data/",
                         "http://[::1]:5000/img.png",
                         "http://printer.local/logo.png",
                     })
            {
                var res = cache.ResolveOrQueue(new RemoteImageRequest(blockedUrl, "内网图", null, null, false));
                Assert.Equal(RemoteImageLoadState.Failed, res.State);
                Assert.Null(res.LocalFilePath);
                Assert.False(string.IsNullOrWhiteSpace(res.PlaceholderFilePath));
                Assert.True(File.Exists(res.PlaceholderFilePath));
                Assert.Contains("安全限制", res.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
                Assert.False(cache.Retry(blockedUrl));
            }

            Assert.Empty(requestedUris);

            // 2. Host whose DNS resolves to private IP is blocked before any HTTP request is dispatched
            const string dnsPrivateUrl = "https://rebind.evil.test/pic.png";
            var dnsBlockedDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                var p = cache.ResolveOrQueue(new RemoteImageRequest(dnsPrivateUrl, "DNS内网", null, null, false));
                if (p.State == RemoteImageLoadState.Failed)
                {
                    dnsBlockedDone.TrySetResult(true);
                }
            };
            _ = cache.ResolveOrQueue(new RemoteImageRequest(dnsPrivateUrl, "DNS内网", null, null, false));
            await dnsBlockedDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var dnsRes = cache.ResolveOrQueue(new RemoteImageRequest(dnsPrivateUrl, "DNS内网", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, dnsRes.State);
            Assert.Contains("内网", dnsRes.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
            Assert.Empty(requestedUris);

            // 3. 302 redirect from public URL to 127.0.0.1 is intercepted BEFORE sending second hop
            const string redirectSsrfUrl = "https://public.example.com/redirect-to-loopback.png";
            var redirectBlockedDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                var p = cache.ResolveOrQueue(new RemoteImageRequest(redirectSsrfUrl, "重定向拦截", null, null, false));
                if (p.State == RemoteImageLoadState.Failed)
                {
                    redirectBlockedDone.TrySetResult(true);
                }
            };
            _ = cache.ResolveOrQueue(new RemoteImageRequest(redirectSsrfUrl, "重定向拦截", null, null, false));
            await redirectBlockedDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var redirectRes = cache.ResolveOrQueue(new RemoteImageRequest(redirectSsrfUrl, "重定向拦截", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, redirectRes.State);
            Assert.Contains("重定向", redirectRes.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(requestedUris, u => u.Contains("127.0.0.1", StringComparison.Ordinal));
            Assert.Contains(redirectSsrfUrl, requestedUris);

            // 4. Legitimate public redirect succeeds and caches image
            const string validRedirectUrl = "https://public.example.com/redirect-to-cdn.png";
            var validRedirectDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                var p = cache.ResolveOrQueue(new RemoteImageRequest(validRedirectUrl, "正常重定向", null, null, false));
                if (p.State == RemoteImageLoadState.Ready)
                {
                    validRedirectDone.TrySetResult(true);
                }
            };
            _ = cache.ResolveOrQueue(new RemoteImageRequest(validRedirectUrl, "正常重定向", null, null, false));
            await validRedirectDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var validRes = cache.ResolveOrQueue(new RemoteImageRequest(validRedirectUrl, "正常重定向", null, null, false));
            Assert.Equal(RemoteImageLoadState.Ready, validRes.State);
            Assert.True(File.Exists(validRes.LocalFilePath));
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RemoteImageCacheService_WhenRemoteLoadingDisabled_SkipsDownloadReturnsPlaceholderAndCanReEnable()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_rem_priv_{Guid.NewGuid():N}");
        var requestCount = 0;
        var enabledBySetting = false;

        using var handler = new StubHttpHandler((_, _) =>
        {
            Interlocked.Increment(ref requestCount);
            var ok = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(MinimalValidPng),
            };
            ok.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return Task.FromResult(ok);
        });

        try
        {
            const string url = "https://images.example.com/privacy-check.png";
            using var cache = new RemoteImageCacheService(
                cacheDirectory: tempDir,
                overrideHandler: handler,
                notifyDebounceMs: 0,
                isRemoteLoadingEnabled: () => enabledBySetting);

            // Disabled via delegate: zero network calls, returns local placeholder, Retry returns false
            var disabledRes = cache.ResolveOrQueue(new RemoteImageRequest(url, "隐私测试图", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, disabledRes.State);
            Assert.Null(disabledRes.LocalFilePath);
            Assert.False(string.IsNullOrWhiteSpace(disabledRes.PlaceholderFilePath));
            Assert.True(File.Exists(disabledRes.PlaceholderFilePath));
            Assert.Contains("关闭", disabledRes.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
            Assert.False(cache.Retry(url));
            Assert.Equal(0, requestCount);

            // Markdown pipeline substitutes local placeholder instead of leaking raw https URL to host renderer
            var normalizedMd = MarkdownImageProcessor.NormalizeForCmdPal(
                $"![隐私测试图]({url})",
                remoteImageResolver: cache.ResolveOrQueue);
            Assert.Contains("ph_err_", normalizedMd, StringComparison.Ordinal);
            Assert.DoesNotContain(url, normalizedMd, StringComparison.Ordinal);

            // Also verify property switch independently blocks when delegate is true
            enabledBySetting = true;
            cache.AllowRemoteImageLoading = false;
            var propDisabledRes = cache.ResolveOrQueue(new RemoteImageRequest(url, "隐私测试图", null, null, false));
            Assert.Equal(RemoteImageLoadState.Failed, propDisabledRes.State);
            Assert.False(cache.Retry(url));
            Assert.Equal(0, requestCount);

            // Re-enable both switches: download proceeds normally and reaches Ready
            var readySignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            cache.ImageUpdated += () =>
            {
                var p = cache.ResolveOrQueue(new RemoteImageRequest(url, "隐私测试图", null, null, false));
                if (p.State == RemoteImageLoadState.Ready)
                {
                    readySignal.TrySetResult(true);
                }
            };

            cache.AllowRemoteImageLoading = true;
            var loadingRes = cache.ResolveOrQueue(new RemoteImageRequest(url, "隐私测试图", null, null, false));
            Assert.Equal(RemoteImageLoadState.Loading, loadingRes.State);
            await readySignal.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var readyRes = cache.ResolveOrQueue(new RemoteImageRequest(url, "隐私测试图", null, null, false));
            Assert.Equal(RemoteImageLoadState.Ready, readyRes.State);
            Assert.True(File.Exists(readyRes.LocalFilePath));
            Assert.Equal(1, requestCount);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    [Fact]
    public void MarkdownImageProcessor_EnforcesPrivacyAndSsrfOnTinyImagesAndBadges_AndNeverLeaksRawUrlWhenPlaceholderMissing()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_rem_tiny_{Guid.NewGuid():N}");
        var requestCount = 0;
        var enabledBySetting = false;

        using var handler = new StubHttpHandler((_, _) =>
        {
            Interlocked.Increment(ref requestCount);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        try
        {
            using var cache = new RemoteImageCacheService(
                cacheDirectory: tempDir,
                overrideHandler: handler,
                notifyDebounceMs: 0,
                isRemoteLoadingEnabled: () => enabledBySetting);

            // 1. Privacy disabled: tiny 16x16 tracker pixel AND shields.io badge must BOTH be intercepted (zero network requests, no raw https URL leaked)
            const string trackingAndBadgeMd = """
                <img src="https://evil.example/pixel.png" width="16" height="16" alt="tracker" />
                ![CI](https://img.shields.io/badge/build-passing-brightgreen)
                """;
            var disabledOut = MarkdownImageProcessor.NormalizeForCmdPal(trackingAndBadgeMd, remoteImageResolver: cache.ResolveOrQueue);
            Assert.DoesNotContain("https://evil.example", disabledOut, StringComparison.Ordinal);
            Assert.DoesNotContain("https://img.shields.io", disabledOut, StringComparison.Ordinal);
            Assert.Contains("ph_err_", disabledOut, StringComparison.Ordinal);
            Assert.Equal(0, requestCount);

            // 2. Privacy enabled: tiny localhost/metadata SSRF images MUST STILL be intercepted, while public badge still passes through
            enabledBySetting = true;
            const string ssrfAndPublicBadgeMd = """
                <img src="http://127.0.0.1:8080/admin" width="16" alt="local-ssrf" />
                <img src="http://169.254.169.254/latest/meta-data" height="24" alt="meta-ssrf" />
                ![CI](https://img.shields.io/badge/build-passing-brightgreen)
                """;
            var enabledOut = MarkdownImageProcessor.NormalizeForCmdPal(ssrfAndPublicBadgeMd, remoteImageResolver: cache.ResolveOrQueue);
            Assert.DoesNotContain("127.0.0.1", enabledOut, StringComparison.Ordinal);
            Assert.DoesNotContain("169.254.169.254", enabledOut, StringComparison.Ordinal);
            Assert.Contains("ph_err_", enabledOut, StringComparison.Ordinal);
            Assert.Contains("https://img.shields.io/badge/build-passing-brightgreen?--x-cmdpal-fit=fit", enabledOut, StringComparison.Ordinal);
            Assert.Equal(0, requestCount);

            // 3. Defense in depth: if resolver returns Failed WITHOUT a placeholder file path (e.g. disk failure),
            // MarkdownImageProcessor MUST degrade to plain text and NEVER emit raw ![...](http(s)://...)
            var noPlaceholderOut = MarkdownImageProcessor.NormalizeForCmdPal(
                """
                ![机密图](https://evil.example/secret.png)
                <img src="http://127.0.0.1/internal.png" width="16" alt="内网像素" />
                """,
                remoteImageResolver: _ => new RemoteImageResolution(
                    RemoteImageLoadState.Failed,
                    LocalFilePath: null,
                    PlaceholderFilePath: null,
                    PlaceholderLogicalWidth: 0,
                    PlaceholderLogicalHeight: 0,
                    ErrorMessage: "已拦截"));
            Assert.DoesNotContain("https://evil.example", noPlaceholderOut, StringComparison.Ordinal);
            Assert.DoesNotContain("127.0.0.1", noPlaceholderOut, StringComparison.Ordinal);
            Assert.DoesNotContain("![", noPlaceholderOut, StringComparison.Ordinal);
            Assert.Contains("[图片已拦截：机密图]", noPlaceholderOut, StringComparison.Ordinal);
            Assert.Contains("[图片已拦截：内网像素]", noPlaceholderOut, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private static void AssertValidAnimatedSpinnerGif(byte[] gif, int expectedSize, int expectedFrames)
    {
        Assert.True(gif.Length > 1000, $"Animated GIF too small ({gif.Length} bytes).");
        Assert.Equal("GIF89a", Encoding.ASCII.GetString(gif, 0, 6));

        var width = gif[6] | (gif[7] << 8);
        var height = gif[8] | (gif[9] << 8);
        Assert.Equal(expectedSize, width);
        Assert.Equal(expectedSize, height);
        Assert.Equal(0x3B, gif[^1]); // GIF trailer

        // Verify NETSCAPE2.0 infinite loop extension
        var pos = 13 + (256 * 3); // Header(6) + LSD(7) + GCT(768)
        Assert.Equal(0x21, gif[pos]);
        Assert.Equal(0xFF, gif[pos + 1]);
        Assert.Equal("NETSCAPE2.0", Encoding.ASCII.GetString(gif, pos + 3, 11));
        pos += 19;

        // Walk and LZW-decode every frame to prove 100% spec compliance and real inter-frame motion
        var frameCount = 0;
        byte[]? firstFrameDecoded = null;
        byte[]? quarterFrameDecoded = null;

        while (pos < gif.Length && gif[pos] != 0x3B)
        {
            Assert.Equal(0x21, gif[pos]);
            Assert.Equal(0xF9, gif[pos + 1]);
            Assert.Equal(ImagePlaceholderRenderer.SpinnerFrameDelayCentiseconds, gif[pos + 4] | (gif[pos + 5] << 8));
            pos += 8;

            Assert.Equal(0x2C, gif[pos]);
            var fw = gif[pos + 5] | (gif[pos + 6] << 8);
            var fh = gif[pos + 7] | (gif[pos + 8] << 8);
            Assert.Equal(expectedSize, fw);
            Assert.Equal(expectedSize, fh);
            pos += 10;

            var minCodeSize = gif[pos++];
            Assert.Equal(8, minCodeSize);

            using var compressed = new MemoryStream();
            while (true)
            {
                var blockLen = gif[pos++];
                if (blockLen == 0)
                {
                    break;
                }

                compressed.Write(gif, pos, blockLen);
                pos += blockLen;
            }

            var decoded = DecodeGifLzw(compressed.ToArray(), minCodeSize, fw * fh);
            Assert.Equal(fw * fh, decoded.Length);
            Assert.Contains(decoded, static b => b != 0); // has visible spinner pixels
            Assert.Contains(decoded, static b => b == 0); // preserves transparency

            if (frameCount == 0)
            {
                firstFrameDecoded = decoded;
            }
            else if (frameCount == 15)
            {
                quarterFrameDecoded = decoded;
            }

            frameCount++;
        }

        Assert.Equal(expectedFrames, frameCount);
        Assert.Equal(0x3B, gif[pos]);
        Assert.NotNull(firstFrameDecoded);
        Assert.NotNull(quarterFrameDecoded);
        Assert.False(firstFrameDecoded!.AsSpan().SequenceEqual(quarterFrameDecoded!), "Frames must animate over time.");
    }

    private static byte[] DecodeGifLzw(byte[] compressed, int minCodeSize, int expectedPixels)
    {
        var clearCode = 1 << minCodeSize;
        var eoiCode = clearCode + 1;
        var codeSize = minCodeSize + 1;
        var nextCode = eoiCode + 1;

        var prefix = new int[4096];
        var suffix = new byte[4096];
        var stack = new byte[4096];
        var output = new List<byte>(expectedPixels);

        var bitPos = 0;
        var totalBits = compressed.Length * 8;

        int ReadCode(int bits)
        {
            var val = 0;
            for (var b = 0; b < bits; b++)
            {
                if (bitPos >= totalBits)
                {
                    return eoiCode;
                }

                if ((compressed[bitPos >> 3] & (1 << (bitPos & 7))) != 0)
                {
                    val |= 1 << b;
                }

                bitPos++;
            }

            return val;
        }

        var prevCode = -1;
        var firstChar = (byte)0;

        while (true)
        {
            var code = ReadCode(codeSize);
            if (code == eoiCode)
            {
                break;
            }

            if (code == clearCode)
            {
                codeSize = minCodeSize + 1;
                nextCode = eoiCode + 1;
                prevCode = -1;
                continue;
            }

            int stackTop = 0;
            int cur = code;
            if (cur >= nextCode)
            {
                Assert.Equal(nextCode, cur);
                Assert.True(prevCode >= 0);
                stack[stackTop++] = firstChar;
                cur = prevCode;
            }

            while (cur >= clearCode)
            {
                stack[stackTop++] = suffix[cur];
                cur = prefix[cur];
            }

            firstChar = (byte)cur;
            stack[stackTop++] = firstChar;

            for (var i = stackTop - 1; i >= 0; i--)
            {
                output.Add(stack[i]);
            }

            if (prevCode >= 0 && nextCode < 4096)
            {
                prefix[nextCode] = prevCode;
                suffix[nextCode] = firstChar;
                nextCode++;
                if (nextCode == (1 << codeSize) && codeSize < 12)
                {
                    codeSize++;
                }
            }

            prevCode = code;
        }

        return [.. output];
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
