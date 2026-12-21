using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class MarkdownImageProcessorTests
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
    public void NormalizeForCmdPal_RemoteHttpAndHttps_AppendsFitHintsPreservingQueryFragmentAndParens()
    {
        const string input = """
            ![Plain](https://example.com/pic.png)
            ![WithQuery](http://cdn.example.com/a.jpg?token=abc&sig=1#top)
            ![Wiki](https://upload.wikimedia.org/wikipedia/commons/a/a9/Example_(1).png "维基示例")
            ![AlreadyHinted](https://example.com/ready.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=400)
            """;

        var result = MarkdownImageProcessor.NormalizeForCmdPal(input);

        Assert.Contains("![Plain](https://example.com/pic.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);
        Assert.Contains("![WithQuery](http://cdn.example.com/a.jpg?token=abc&sig=1&--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680#top)", result, StringComparison.Ordinal);
        Assert.Contains("![Wiki](https://upload.wikimedia.org/wikipedia/commons/a/a9/Example_(1).png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680 \"维基示例\")", result, StringComparison.Ordinal);
        Assert.Contains("![AlreadyHinted](https://example.com/ready.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=400)", result, StringComparison.Ordinal);

        // Idempotent on second pass
        Assert.Equal(result, MarkdownImageProcessor.NormalizeForCmdPal(result));
    }

    [Fact]
    public void NormalizeForCmdPal_WikimediaTableWithParentheses_PreservesLiteralParensAndLoadsCleanly()
    {
        const string input = """
            | 视角 | 图片 |
            |---|---|
            | 正立面 | ![](https://commons.wikimedia.org/wiki/Special:FilePath/Citt%C3%A0%20proibita,%20porta%20della%20pace%20celestiale%20(Tiananmen)%2001.jpg?width=200) |
            | 近景 | ![](https://commons.wikimedia.org/wiki/Special:FilePath/Close%20to%20Tiananmen%20in%202026.jpg?width=200) |
            """;

        var result = MarkdownImageProcessor.NormalizeForCmdPal(input);

        Assert.Contains("(Tiananmen)%2001.jpg?width=200&--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);
        Assert.DoesNotContain("%28Tiananmen%29", result, StringComparison.Ordinal);
        Assert.Contains("Close%20to%20Tiananmen%20in%202026.jpg?width=200&--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);
    }

    [Fact]
    public void HideDuplicateMarkdownSourceBlocks_HidesImmediateDuplicateSource_PreservesNonDuplicateAndExport()
    {
        const string reply = """
            ## 1. 标准语法

            ```markdown
            ![天安门城楼](https://commons.wikimedia.org/wiki/Special:FilePath/Tiananmen.jpg)
            ```

            ![天安门城楼](https://commons.wikimedia.org/wiki/Special:FilePath/Tiananmen.jpg)

            ## 3. 非完全重复示例（保留源码）

            ```markdown
            ![图A](https://example.com/a.jpg)

            ![图B](https://example.com/b.jpg)
            ```

            实际渲染：

            ![图A](https://example.com/a.jpg)

            ## 5. 表格内嵌图片

            ```markdown
            | 视角 | 图片 |
            |---|---|
            | 正立面 | ![](https://example.com/front.jpg?width=200) |
            | 近景 | ![](https://example.com/near.jpg?width=200) |
            ```

            | 视角 | 图片 |
            |---|---|
            | 正立面 | ![](https://example.com/front.jpg?width=200) |
            | 近景 | ![](https://example.com/near.jpg?width=200) |

            ## 6. 仅语法示例（下方无重复渲染，保留源码）

            ```markdown
            ![教学示例](https://example.com/tutorial.png)
            ```
            """;

        var cleaned = MarkdownConversationFormatter.HideDuplicateMarkdownSourceBlocks(reply);
        var segments = MarkdownConversationFormatter.SplitIntoRichSegments(
            MarkdownImageProcessor.NormalizeForCmdPal(cleaned));
        var codeBlocks = segments.Where(static s => s.Kind == MarkdownSegmentKind.CodeBlock).ToList();

        // Sections 1 and 5 redundant markdown source fences are hidden; Sections 3 and 6 are preserved
        Assert.Equal(2, codeBlocks.Count);
        Assert.Contains("![图B]", codeBlocks[0].Content, StringComparison.Ordinal);
        Assert.Contains("教学示例", codeBlocks[1].Content, StringComparison.Ordinal);
        Assert.Contains("| 正立面 |", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("```markdown\n| 视角 | 图片 |", cleaned.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);

        // Export still retains full original message verbatim (independent of source file LF/CRLF line endings)
        var session = new ChatSession { Id = "s-dup", Title = "测试", ProviderId = AiProviderMetadata.DeepSeekId, Model = "deepseek-flash" };
        var msgs = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s-dup", TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = reply, Status = MessageStatus.Complete },
        };
        var exported = MarkdownConversationFormatter.BuildExportMarkdown(session, msgs);
        Assert.Contains(reply, exported, StringComparison.Ordinal);
        Assert.Contains("```markdown\n| 视角 | 图片 |", exported.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);

        // Also verify CRLF inputs explicitly so both LF and CRLF checkouts are covered locally and in CI
        var crlfReply = reply.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        Assert.Equal(cleaned, MarkdownConversationFormatter.HideDuplicateMarkdownSourceBlocks(crlfReply));
        var crlfExported = MarkdownConversationFormatter.BuildExportMarkdown(
            session,
            [new() { Id = 2, SessionId = "s-dup", TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = crlfReply, Status = MessageStatus.Complete }]);
        Assert.Contains(crlfReply, crlfExported, StringComparison.Ordinal);
        Assert.Contains("```markdown\n| 视角 | 图片 |", crlfExported.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void NormalizeForCmdPal_LocalWindowsPathsWithSpacesAndChinese_ConvertsToEncodedFileUri()
    {
        const string input = """
            ![截图](C:\Users\张三\My Pictures\test (1).png)
            ![角度](<D:\work docs\chart 2026.webp>)
            ![已有FileUri](file:///C:/Temp/logo.svg)
            """;

        var result = MarkdownImageProcessor.NormalizeForCmdPal(input);

        Assert.Contains("![截图](file:///C:/Users/", result, StringComparison.Ordinal);
        Assert.Contains("My%20Pictures/test%20%281%29.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);
        Assert.Contains("![角度](file:///D:/work%20docs/chart%202026.webp?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);
        Assert.Contains("![已有FileUri](file:///C:/Temp/logo.svg?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);

        var extracted = MarkdownImageProcessor.ExtractAllImages(result);
        Assert.Equal(3, extracted.Count);
        Assert.All(extracted, img => Assert.Equal(MarkdownImageSourceKind.LocalFile, img.SourceKind));
        Assert.Equal(@"C:\Temp\logo.svg", extracted[2].LocalFilePath);
    }

    [Fact]
    public void NormalizeForCmdPal_HtmlImgAndPictureTags_ConvertsToMarkdownWithClampedDimensions()
    {
        const string input = """
            <img src="https://example.com/a.png?v=1&amp;size=lg" alt="架构 &amp; 流程" width="320" height="200" />
            <img
              src='https://example.com/wide.jpg'
              width="2000px"
              title="超宽图"
            >
            <img src="https://example.com/percent.png" width="100%" alt="百分比宽度" />
            <picture>
              <source media="(prefers-color-scheme: dark)" srcset="https://example.com/dark.svg" />
              <img alt="Logo" src="https://example.com/light.svg" width="96" />
            </picture>
            """;

        var result = MarkdownImageProcessor.NormalizeForCmdPal(input);

        Assert.Contains("![架构 & 流程](https://example.com/a.png?v=1&size=lg&--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=320&--x-cmdpal-maxheight=200)", result, StringComparison.Ordinal);
        Assert.Contains("![超宽图](https://example.com/wide.jpg?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680 \"超宽图\")", result, StringComparison.Ordinal);
        Assert.Contains("![百分比宽度](https://example.com/percent.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", result, StringComparison.Ordinal);
        Assert.Contains("![Logo](https://example.com/light.svg?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=96)", result, StringComparison.Ordinal);
        Assert.DoesNotContain("<picture>", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<source", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NormalizeForCmdPal_ReferenceImagesAndLinkedImages_ResolveCleanly()
    {
        const string input = """
            ![架构图][arch]

            [![点击查看大图](https://example.com/thumb.png)](https://example.com/full)

            [arch]: https://example.com/arch.png "核心架构"
            """;

        var result = MarkdownImageProcessor.NormalizeForCmdPal(input);

        Assert.Contains("![架构图](https://example.com/arch.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680 \"核心架构\")", result, StringComparison.Ordinal);
        Assert.Contains("[![点击查看大图](https://example.com/thumb.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)](https://example.com/full)", result, StringComparison.Ordinal);

        var extracted = MarkdownImageProcessor.ExtractAllImages(result);
        Assert.Equal(2, extracted.Count);
        Assert.Equal("https://example.com/full", extracted[1].LinkHref);
    }

    [Fact]
    public void NormalizeForCmdPal_ProtectsFencedCodeInlineCodeEscapesAndStreamingFragments()
    {
        const string input = """
            说明：使用 `![inline](https://example.com/code.png)` 或 `<img src="https://example.com/tag.png" />` 嵌入图片。

            ```markdown
            ![fenced](https://example.com/fenced.png)
            <img src="https://example.com/fenced.jpg" />
            ```

            ~~~html
            <img src="https://example.com/tilde.png" />
            ~~~

            转义示例：\![escaped](https://example.com/escaped.png)

            流式未闭合：![partial](https://example.com/streaming
            流式标签：<img src="https://example.com/unclosed
            """;

        var result = MarkdownImageProcessor.NormalizeForCmdPal(input);

        Assert.DoesNotContain("--x-cmdpal-fit", result, StringComparison.Ordinal);
        Assert.Empty(MarkdownImageProcessor.ExtractAllImages(input));
    }

    [Fact]
    public void DataUriImageCache_MaterializesBase64PngAndUrlEncodedSvg_AndFallsBackSafely()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_imgcache_{Guid.NewGuid():N}");
        try
        {
            var cache = new DataUriImageCache(tempDir);
            var pngDataUri = $"data:image/png;base64,{Convert.ToBase64String(MinimalValidPng)}";
            var svgDataUri = "data:image/svg+xml,%3Csvg%20xmlns%3D%22http%3A//www.w3.org/2000/svg%22%20width%3D%2216%22%20height%3D%2216%22%3E%3C/svg%3E";
            const string badDataUri = "data:image/png;base64,NOT_VALID_BASE64!!!";

            var md = $"![PNG图]({pngDataUri})\n\n![SVG图]({svgDataUri})\n\n![损坏图]({badDataUri})";
            var normalized = MarkdownImageProcessor.NormalizeForCmdPal(md, dataUriToLocalFile: cache.MaterializeDataUri);

            // Valid PNG and SVG are materialized to file:/// with fit hints
            Assert.Contains("![PNG图](file:///", normalized, StringComparison.Ordinal);
            Assert.Contains("![SVG图](file:///", normalized, StringComparison.Ordinal);
            Assert.Contains("--x-cmdpal-fit=fit", normalized, StringComparison.Ordinal);

            // Corrupt data URI is left intact WITHOUT appending ?--x-cmdpal-fit (never corrupt raw data URI)
            Assert.Contains($"![损坏图]({badDataUri})", normalized, StringComparison.Ordinal);

            // Deduplication: same data URI returns exact same cached file path
            var p1 = cache.MaterializeDataUri(pngDataUri);
            var p2 = cache.MaterializeDataUri(pngDataUri);
            Assert.NotNull(p1);
            Assert.Equal(p1, p2);
            Assert.True(File.Exists(p1));
            Assert.Equal(MinimalValidPng, File.ReadAllBytes(p1));

            // Extracted images reflect cached local paths
            var extracted = MarkdownImageProcessor.ExtractAllImages(normalized);
            Assert.Equal(3, extracted.Count);
            Assert.Equal(p1, extracted[0].LocalFilePath);
            Assert.True(File.Exists(extracted[1].LocalFilePath));
            Assert.Equal(MarkdownImageSourceKind.DataUriInline, extracted[2].SourceKind);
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
    public void SplitIntoRichSegments_EmitsActionBarsOnlyForStandaloneBlockImages_AndRespectsLimits()
    {
        const string markdown = """
            前文说明：

            ![系统架构图](https://example.com/arch.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)

            [![CI](https://img.shields.io/badge/CI-passing-green?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)](https://example.com/ci)

            ![小图标](https://example.com/icon.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=32)

            | 图标 | 说明 |
            | --- | --- |
            | ![表格图](https://example.com/cell.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680) | 表格内不拆分 |

            > ![引用图](https://example.com/quote.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)

            行内文本与 ![行内图](https://example.com/inline.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680) 混排。

            ```csharp
            var x = 1;
            ```

            ![本地图](file:///C:/Temp/demo.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)
            """;

        var segments = MarkdownConversationFormatter.SplitIntoRichSegments(markdown);
        var actionBars = segments.Where(static s => s.Kind == MarkdownSegmentKind.ImageActionBar).ToList();
        var codeBlocks = segments.Where(static s => s.Kind == MarkdownSegmentKind.CodeBlock).ToList();

        Assert.Equal(2, actionBars.Count);
        Assert.Equal("系统架构图", actionBars[0].Image?.AltText);
        Assert.Equal(MarkdownImageSourceKind.RemoteHttp, actionBars[0].Image?.SourceKind);
        Assert.Equal("本地图", actionBars[1].Image?.AltText);
        Assert.Equal(MarkdownImageSourceKind.LocalFile, actionBars[1].Image?.SourceKind);
        Assert.Single(codeBlocks);

        // Max action bars cap respected — prioritizes the MOST RECENT standalone image
        var capped = MarkdownConversationFormatter.SplitIntoRichSegments(markdown, maxImageActionBars: 1);
        var singleBar = Assert.Single(capped, static s => s.Kind == MarkdownSegmentKind.ImageActionBar);
        Assert.Equal("本地图", singleBar.Image?.AltText);
    }

    [Fact]
    public void ImageActionCardBuilder_GeneratesValidAdaptiveCardJson_AndPreventsTemplateInjection()
    {
        var remoteImg = new ExtractedMarkdownImage(
            Index: 1,
            AltText: "含注入风险 ${secret} \"引号\"",
            OriginalSource: "https://example.com/a.png",
            NormalizedMarkdownUri: "https://example.com/a.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680",
            LocalFilePath: null,
            CleanRemoteUrl: "https://example.com/a.png",
            SourceKind: MarkdownImageSourceKind.RemoteHttp);

        var remotePayload = ImageActionCardBuilder.Build(remoteImg);
        using var remoteTemplateDoc = JsonDocument.Parse(remotePayload.TemplateJson);
        using var remoteDataDoc = JsonDocument.Parse(remotePayload.DataJson);

        Assert.DoesNotContain("${secret}", remotePayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("${secret}", remoteDataDoc.RootElement.GetProperty("caption").GetString(), StringComparison.Ordinal);
        Assert.Contains("openUrl", remotePayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("copyUrl", remotePayload.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("copyImage", remotePayload.TemplateJson, StringComparison.Ordinal);

        var localImg = remoteImg with
        {
            LocalFilePath = @"C:\Temp\sample.png",
            CleanRemoteUrl = null,
            SourceKind = MarkdownImageSourceKind.LocalFile,
        };
        var localPayload = ImageActionCardBuilder.Build(localImg);
        using var localTemplateDoc = JsonDocument.Parse(localPayload.TemplateJson);
        Assert.Contains("\"open\"", localPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"copyImage\"", localPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"reveal\"", localPayload.TemplateJson, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatConversationAndExport_AppliesImageHintsOnlyForDisplay_NotExport()
    {
        var session = new ChatSession
        {
            Id = "s-img",
            Title = "图片测试",
            ProviderId = AiProviderMetadata.OpenAiId,
            Model = "gpt-4o",
            TurnCount = 1,
            MessageCount = 2,
            Status = SessionRunStatus.Completed,
        };
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s-img", TurnIndex = 1, Role = ChatMessageRole.User, Content = "看图：<img src=\"https://example.com/q.png\" width=\"300\" alt=\"问题图\" />" },
            new() { Id = 2, SessionId = "s-img", TurnIndex = 1, Role = ChatMessageRole.Assistant, Model = "gpt-4o", Content = "结论图：\n\n![答案图](https://example.com/a.png)", Status = MessageStatus.Complete },
        };
        var stats = new ContextWindowStats(1, 10, 2, 100, 50);

        var displayMd = MarkdownConversationFormatter.FormatConversation(session, messages, null, stats, 8);
        Assert.Contains("![问题图](https://example.com/q.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=300)", displayMd, StringComparison.Ordinal);
        Assert.Contains("![答案图](https://example.com/a.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", displayMd, StringComparison.Ordinal);

        var exportMd = MarkdownConversationFormatter.BuildExportMarkdown(session, messages);
        Assert.DoesNotContain("--x-cmdpal-fit", exportMd, StringComparison.Ordinal);
        Assert.Contains("![答案图](https://example.com/a.png)", exportMd, StringComparison.Ordinal);
    }

    [Fact]
    public void SecurityAndHintHelpers_ValidateExtensionsAndStripCmdPalQueryCleanly()
    {
        Assert.True(MarkdownImageProcessor.IsSafeImageFileExtension(@"C:\pics\photo.png"));
        Assert.True(MarkdownImageProcessor.IsSafeImageFileExtension(@"C:\pics\vector.SVG"));
        Assert.True(MarkdownImageProcessor.IsSafeImageFileExtension(@"C:\pics\anim.webp"));
        Assert.False(MarkdownImageProcessor.IsSafeImageFileExtension(@"C:\Windows\System32\cmd.exe"));
        Assert.False(MarkdownImageProcessor.IsSafeImageFileExtension(@"C:\scripts\evil.bat"));
        Assert.False(MarkdownImageProcessor.IsSafeImageFileExtension(@"C:\scripts\run.ps1"));
        Assert.False(MarkdownImageProcessor.IsSafeImageFileExtension(string.Empty));

        Assert.Equal(
            "https://example.com/img.png",
            MarkdownImageProcessor.StripCmdPalHints("https://example.com/img.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680"));
        Assert.Equal(
            "https://example.com/img.png?token=xyz#sec",
            MarkdownImageProcessor.StripCmdPalHints("https://example.com/img.png?token=xyz&--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680#sec"));
    }

    [Fact]
    public void SystemPrompt_ContainsImageOutputFormatGuidance()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        Assert.Contains("Markdown 图片语法", GlobalChatSettings.Default.DefaultSystemPrompt, StringComparison.Ordinal);
        Assert.Contains("![简短描述](图片直链URL)", MarkdownImageProcessor.ImageOutputSystemHint, StringComparison.Ordinal);
        Assert.Contains("<img", MarkdownImageProcessor.ImageOutputSystemHint, StringComparison.Ordinal);
        Assert.Contains("data:image", MarkdownImageProcessor.ImageOutputSystemHint, StringComparison.Ordinal);
        Assert.Contains("```markdown", MarkdownImageProcessor.ImageOutputSystemHint, StringComparison.Ordinal);
    }

    [Fact]
    public void BoundaryInputs_StreamingPictureAtEofAndMalformedPercentUrl_NeverThrow()
    {
        // Unclosed/EOF <picture> during streaming must not throw ArgumentOutOfRangeException
        const string eofPicture = "正文\n<picture>";
        Assert.Equal("正文\n<picture>", MarkdownImageProcessor.NormalizeForCmdPal(eofPicture));

        var hugeOpenTag = "<picture " + new string('a', 5000) + ">";
        Assert.Equal(hugeOpenTag, MarkdownImageProcessor.NormalizeForCmdPal(hugeOpenTag));

        // Malformed % sequence in remote URL path must not throw UriFormatException in card builder
        var badPercentImg = new ExtractedMarkdownImage(
            Index: 1,
            AltText: string.Empty,
            OriginalSource: "https://example.com/bad%ZZname.png",
            NormalizedMarkdownUri: "https://example.com/bad%ZZname.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680",
            LocalFilePath: null,
            CleanRemoteUrl: "https://example.com/bad%ZZname.png",
            SourceKind: MarkdownImageSourceKind.RemoteHttp);

        var card = ImageActionCardBuilder.Build(badPercentImg);
        Assert.False(string.IsNullOrWhiteSpace(card.TemplateJson));
        Assert.Contains("bad%ZZname.png", card.Caption, StringComparison.Ordinal);
    }
}
