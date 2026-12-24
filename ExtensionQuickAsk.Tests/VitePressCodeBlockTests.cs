using System.Globalization;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class VitePressCodeBlockTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void ParseFenceInfo_ParsesLineHighlightTitleLineNumbersAndImageTab()
    {
        var f1 = VitePressCodeParser.ParseFenceInfo("ts{3,8-9}:line-numbers=10 [config.mts]");
        Assert.Equal("ts", f1.NormalizedLanguage);
        Assert.Equal("ts", f1.DisplayLangBadge);
        Assert.Equal("config.mts", f1.Title);
        Assert.Equal(true, f1.ShowLineNumbersOverride);
        Assert.Equal(10, f1.StartLineNumber);
        Assert.Contains(3, f1.HighlightedLines);
        Assert.Contains(8, f1.HighlightedLines);
        Assert.Contains(9, f1.HighlightedLines);
        Assert.DoesNotContain(4, f1.HighlightedLines);
        Assert.False(f1.IsMarkdownImageTab);

        var f2 = VitePressCodeParser.ParseFenceInfo("sh:no-line-numbers");
        Assert.Equal("sh", f2.NormalizedLanguage);
        Assert.Equal(false, f2.ShowLineNumbersOverride);
        Assert.Null(f2.Title);

        var f3 = VitePressCodeParser.ParseFenceInfo("css [marker.css]");
        Assert.Equal("css", f3.NormalizedLanguage);
        Assert.Equal("marker.css", f3.Title);
        Assert.Null(f3.ShowLineNumbersOverride);

        var f4 = VitePressCodeParser.ParseFenceInfo("md:img [cmd console]");
        Assert.True(f4.IsMarkdownImageTab);
        Assert.Equal("cmd console", f4.Title);
    }

    [Fact]
    public void ParseCodeDocument_ParsesAndStripsAllMagicCommentsWhilePreservingNormalComments()
    {
        const string source = """
            // Regular comment should remain intact
            const a = 1 // [!code hl]
            const b = 2 // [!code focus]
            const c = 3 // [!code --]
            const d = 4 // [!code ++]
            const e = 5 // [!code warning]
            const f = 6 // [!code error]
            // [!code focus:2]
            const g = 7
            const h = 8
            """;

        var doc = VitePressCodeParser.ParseCodeDocument(source, "ts{1}");

        Assert.True(doc.HasFocusedLines);
        Assert.Equal(9, doc.LineCount);
        Assert.Equal(CodeLineEffect.Highlighted, doc.Lines[0].Effect);
        Assert.Equal(CodeLineEffect.Highlighted, doc.Lines[1].Effect);
        Assert.Equal(CodeLineEffect.Focused, doc.Lines[2].Effect);
        Assert.Equal(CodeLineEffect.DiffRemove, doc.Lines[3].Effect);
        Assert.Equal(CodeLineEffect.DiffAdd, doc.Lines[4].Effect);
        Assert.Equal(CodeLineEffect.Warning, doc.Lines[5].Effect);
        Assert.Equal(CodeLineEffect.Error, doc.Lines[6].Effect);
        Assert.Equal(CodeLineEffect.Focused, doc.Lines[7].Effect);
        Assert.Equal(CodeLineEffect.Focused, doc.Lines[8].Effect);

        Assert.Contains("// Regular comment should remain intact", doc.CleanCode, StringComparison.Ordinal);
        Assert.DoesNotContain("[!code", doc.CleanCode, StringComparison.OrdinalIgnoreCase);

        var md = $"```ts\n{source}\n```";
        var extracted = MarkdownConversationFormatter.ExtractAllCodeBlocks(md);
        Assert.Single(extracted);
        Assert.DoesNotContain("[!code", extracted[0].Code, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("// Regular comment should remain intact", extracted[0].Code, StringComparison.Ordinal);
    }

    [Fact]
    public void AdaptiveMarkdownCompiler_CompilesCodeGroupAndPreservesFullFenceInfo()
    {
        const string markdown = """
            Intro paragraph.

            ```css [marker.css]
            .vp-code { border-radius: 8px; }
            ```

            ::: code-group

            ```sh [pnpm]
            pnpm add -D vitepress
            ```

            ```sh [yarn]
            yarn add -D vitepress
            ```

            ```md:img [cmd console]
            ![Console](https://example.com/console.png)
            ```

            :::
            """;

        var normalized = MarkdownNormalizer.Normalize(markdown).NormalizedMarkdown;
        Assert.Contains("::: code-group", normalized, StringComparison.Ordinal);

        var compiled = AdaptiveMarkdownCompiler.Compile(normalized);

        var singleCode = compiled.Segments.Single(s => s.Kind == CompiledSegmentKind.CodeBlock);
        Assert.Equal("css [marker.css]", singleCode.FullInfoString);
        Assert.Equal("css", singleCode.Language);

        var group = compiled.Segments.Single(s => s.Kind == CompiledSegmentKind.CodeGroup);
        Assert.NotNull(group.CodeGroupTabs);
        Assert.Equal(3, group.CodeGroupTabs!.Count);
        Assert.Equal("pnpm", group.CodeGroupTabs[0].TabTitle);
        Assert.Equal("pnpm", group.CodeGroupTabs[0].IconKey);
        Assert.Equal("yarn", group.CodeGroupTabs[1].TabTitle);
        Assert.Equal("yarn", group.CodeGroupTabs[1].IconKey);
        Assert.True(group.CodeGroupTabs[2].IsImageTab);
        Assert.Equal("https://example.com/console.png", group.CodeGroupTabs[2].ImageUrl);
        Assert.Equal("cmd", group.CodeGroupTabs[2].IconKey);
    }

    [Fact]
    public void NativeAssetStore_GeneratesValidZeroDirect2DPngsForCornersSwatchesAndIcons()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"quickask_vp_assets_test_{Guid.NewGuid():N}");
        try
        {
            var store = new VitePressNativeAssetStore(dir);
            var dark = store.GetPalette(isDark: true);
            var light = store.GetPalette(isDark: false);

            foreach (var uri in new[]
            {
                dark.TransparentUri, dark.BorderUri, dark.BodyFillUri, dark.HeaderFillUri,
                dark.TopLeftBodyCornerUri, dark.BottomRightBodyCornerUri, dark.CopyButtonUri,
                light.BodyFillUri, light.TopLeftHeaderCornerUri, light.CopyButtonUri,
                store.GetFileIconUri("pnpm"), store.GetFileIconUri("yarn"), store.GetFileIconUri("css"),
                store.GetFileIconUri("ts"), store.GetFileIconUri("cmd"), store.GetFileIconUri("java"),
            })
            {
                Assert.StartsWith("file:///", uri, StringComparison.OrdinalIgnoreCase);
                var localPath = new Uri(uri).LocalPath;
                Assert.True(File.Exists(localPath), $"Missing generated PNG: {localPath}");
                var bytes = File.ReadAllBytes(localPath);
                Assert.True(bytes.Length >= 67);
                for (var i = 0; i < PngSignature.Length; i++)
                {
                    Assert.Equal(PngSignature[i], bytes[i]);
                }
            }
            Assert.All(
                new[] { dark.TopLeftBodyCornerUri, dark.TopRightBodyCornerUri, dark.BottomLeftBodyCornerUri, dark.BottomRightBodyCornerUri },
                uri =>
                {
                    var png = File.ReadAllBytes(new Uri(uri).LocalPath);
                    AssertCornerPixelsBounded(png, minRgb: 0x16, maxRgb: 0x32);
                });
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static void AssertCornerPixelsBounded(byte[] pngBytes, byte minRgb, byte maxRgb)
    {
        // Locate IDAT chunk and inflate raw RGBA scanlines to guard against channel underflow artifacts
        var offset = 8;
        byte[]? idat = null;
        while (offset + 12 <= pngBytes.Length)
        {
            var len = (pngBytes[offset] << 24) | (pngBytes[offset + 1] << 16) | (pngBytes[offset + 2] << 8) | pngBytes[offset + 3];
            var type = System.Text.Encoding.ASCII.GetString(pngBytes, offset + 4, 4);
            if (type == "IDAT")
            {
                idat = pngBytes[(offset + 8)..(offset + 8 + len)];
                break;
            }

            offset += 12 + len;
        }

        Assert.NotNull(idat);
        using var ms = new MemoryStream(idat!);
        using var zlib = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        var buf = raw.ToArray();
        const int size = 40;
        const int rowStride = 1 + (size * 4);
        Assert.Equal(size * rowStride, buf.Length);

        var nonTransparentCount = 0;
        for (var y = 0; y < size; y++)
        {
            var rowStart = y * rowStride + 1;
            for (var x = 0; x < size; x++)
            {
                var p = rowStart + (x * 4);
                var a = buf[p + 3];
                if (a == 0)
                {
                    continue;
                }

                nonTransparentCount++;
                Assert.InRange(buf[p], minRgb, maxRgb);
                Assert.InRange(buf[p + 1], minRgb, maxRgb);
                Assert.InRange(buf[p + 2], minRgb, maxRgb);
            }
        }

        Assert.True(nonTransparentCount > 100);
    }

    [Fact]
    public void BuildSingle_UsesNativeMacEllipses9SliceRoundedFrame1pxDividerAndHighContrastSyntax()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);
        const string code = """
            // Regular comment
            public class Demo {
                String url = `https://host/${env.SECRET}`
                return 42
            }
            """;
        var doc = VitePressCodeParser.ParseCodeDocument(code, "java:line-numbers=10");

        var payload = VitePressCodeCardBuilder.BuildSingle(
            doc,
            new VitePressCodeCardOptions(IsDark: true, DefaultShowLineNumbers: true, CollapseThresholdLines: 24));

        Assert.False(payload.IsCollapsible);
        Assert.Equal(1, payload.BandCount);
        Assert.DoesNotContain("${env.SECRET}", payload.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("vp_select_drawer", payload.TemplateJson, StringComparison.Ordinal);
        // Must NEVER use low-contrast accent+isSubtle on dark surfaces
        Assert.DoesNotContain("\"color\":\"accent\",\"isSubtle\":true", payload.TemplateJson, StringComparison.Ordinal);
        // Must NOT emit ugly ASCII pipe vertical dividers
        Assert.DoesNotContain("\u2502", payload.DataJson, StringComparison.Ordinal);

        using var tDoc = JsonDocument.Parse(payload.TemplateJson);
        using var dDoc = JsonDocument.Parse(payload.DataJson);
        Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal("1.5", tDoc.RootElement.GetProperty("version").GetString());

        // Exact 12x12px native XAML Ellipse Mac traffic-light colors (#FF5F56 / #FFBD2E / #27C93F)
        Assert.Contains("\"style\":\"person\",\"backgroundColor\":\"#FF5F56\",\"width\":\"12px\",\"height\":\"12px\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"style\":\"person\",\"backgroundColor\":\"#FFBD2E\",\"width\":\"12px\",\"height\":\"12px\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"style\":\"person\",\"backgroundColor\":\"#27C93F\",\"width\":\"12px\",\"height\":\"12px\"", payload.TemplateJson, StringComparison.Ordinal);

        // Continuous 1px vertical divider Column (height="stretch") + 14px (size="medium") code font + Shiki coral keywords ("attention")
        Assert.Contains("\"width\":\"1px\",\"height\":\"stretch\",\"spacing\":\"default\",\"backgroundImage\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"fontType\":\"monospace\",\"size\":\"medium\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"color\":\"attention\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"bleed\":true", payload.TemplateJson, StringComparison.Ordinal);
        // Copy button selectAction must sit on the enclosing Column (spacing="none"), not directly on the Image
        Assert.Contains($"\"altText\":\"{CoreStrings.CodeBlockCopyTooltip}\"}}],\"selectAction\"", payload.TemplateJson, StringComparison.Ordinal);

        // Light mode avoids low-contrast yellow "warning" (#C3AB23) on #F6F6F7 for TypeName tokens
        var lightPayload = VitePressCodeCardBuilder.BuildSingle(
            doc,
            new VitePressCodeCardOptions(IsDark: false, DefaultShowLineNumbers: true, CollapseThresholdLines: 24));
        Assert.DoesNotContain("\"color\":\"warning\"", lightPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"color\":\"accent\"", lightPayload.TemplateJson, StringComparison.Ordinal);

        // Pure right-aligned line numbers 10..14 in isolated gutter column
        var gutter = dDoc.RootElement.GetProperty("g0").GetString();
        Assert.Equal("10\n11\n12\n13\n14", gutter);

        // Template isolation verified
        var reconstructed = string.Concat(
            dDoc.RootElement.EnumerateObject()
                .Where(p => p.Name.StartsWith('t') && p.Name.Length > 1 && char.IsDigit(p.Name[1]))
                .OrderBy(p => int.Parse(p.Name[1..], CultureInfo.InvariantCulture))
                .Select(p => p.Value.GetString()));
        Assert.Contains("${env.SECRET}", reconstructed, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildSingle_NoLineNumbers_OmitsGutterAndTitledBlockUsesChromeDotsAndFileIcon()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);

        var noLnDoc = VitePressCodeParser.ParseCodeDocument("pnpm run docs:dev", "sh:no-line-numbers");
        var noLn = VitePressCodeCardBuilder.BuildSingle(noLnDoc, new VitePressCodeCardOptions(IsDark: true, DefaultShowLineNumbers: true));
        Assert.DoesNotContain("\"horizontalAlignment\":\"right\",\"spacing\":\"none\"", noLn.TemplateJson, StringComparison.Ordinal);
        Assert.Equal(1, noLn.BandCount);

        var titledDoc = VitePressCodeParser.ParseCodeDocument(".box { display: flex; }", "css [marker.css]");
        var titled = VitePressCodeCardBuilder.BuildSingle(titledDoc, new VitePressCodeCardOptions(IsDark: false));
        using var dDoc = JsonDocument.Parse(titled.DataJson);
        Assert.Equal("marker.css", dDoc.RootElement.GetProperty("title").GetString());
        Assert.Contains("#FC625D", titled.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("ico_css.png", titled.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("tl_hdr_l.png", titled.TemplateJson, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildSingle_LineEffects_EmitExactBackgroundSwatches3pxAccentBarsAndUnbrokenFocusBand()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);

        // 1. Focus-only block stays ONE continuous RichTextBlock band with isSubtle on unfocused lines
        const string focusCode = """
            const a = 1
            const b = 2 // [!code focus]
            const c = 3
            """;
        var focusDoc = VitePressCodeParser.ParseCodeDocument(focusCode, "ts");
        var focusPayload = VitePressCodeCardBuilder.BuildSingle(focusDoc, VitePressCodeCardOptions.Default);
        Assert.Equal(1, focusPayload.BandCount);
        Assert.Contains("\"isSubtle\":true", focusPayload.TemplateJson, StringComparison.Ordinal);

        // 2. Highlight / Diff / Warning / Error bands emit exact swatch PNG backgrounds + 3px left accent bars
        const string effectsCode = """
            const intro = 0
            const oldVal = 1 // [!code --]
            const newVal = 2 // [!code ++]
            warnUser() // [!code warning]
            throw new Error('fail') // [!code error]
            const highlighted = 3 // [!code hl]
            """;
        var effDoc = VitePressCodeParser.ParseCodeDocument(effectsCode, "ts");
        var effPayload = VitePressCodeCardBuilder.BuildSingle(effDoc, new VitePressCodeCardOptions(IsDark: true));
        Assert.Equal(6, effPayload.BandCount);
        Assert.Contains("rem_d.png", effPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("add_d.png", effPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("warn_d.png", effPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("err_d.png", effPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("hl_d.png", effPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"width\":\"3px\"", effPayload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("+", effPayload.DataJson, StringComparison.Ordinal);
        Assert.Contains("-", effPayload.DataJson, StringComparison.Ordinal);
        Assert.Contains("!", effPayload.DataJson, StringComparison.Ordinal);
        Assert.Contains("\u00D7", effPayload.DataJson, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildSingle_LongCode_UsesBorderlessToggleVisibilityExpandAndCollapseBars()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var longCode = string.Join("\n", Enumerable.Range(1, 32).Select(i => $"const line{i} = {i};"));
        var doc = VitePressCodeParser.ParseCodeDocument(longCode, "ts");

        var payload = VitePressCodeCardBuilder.BuildSingle(
            doc,
            new VitePressCodeCardOptions(IsDark: true, DefaultShowLineNumbers: true, CollapseThresholdLines: 24));

        Assert.True(payload.IsCollapsible);
        Assert.Equal(32, payload.LineCount);
        Assert.Contains("\"type\":\"Action.ToggleVisibility\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"code_tail\",\"isVisible\":false", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"code_expand_bar\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"code_collapse_bar\",\"isVisible\":false", payload.TemplateJson, StringComparison.Ordinal);
        // Both TextRun AND enclosing Container carry explicit idempotent targetElements so clicking text OR blank area works
        Assert.Contains("\"weight\":\"bolder\",\"selectAction\":{\"type\":\"Action.ToggleVisibility\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("{\"elementId\":\"code_tail\",\"isVisible\":true}", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("{\"elementId\":\"code_tail\",\"isVisible\":false}", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("32", payload.DataJson, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildCodeGroup_RendersVitePressUnderlineTabsGreenActiveBarToolIconsAndNativeImageTab()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);
        var tabs = new List<CodeGroupTabItem>
        {
            VitePressCodeParser.ParseCodeGroupTab("pnpm add -D vitepress", "sh [pnpm]", 0),
            VitePressCodeParser.ParseCodeGroupTab("yarn add -D vitepress", "sh [yarn]", 1),
            VitePressCodeParser.ParseCodeGroupTab("![Console Preview](https://example.com/console.png)", "md:img [cmd console]", 2),
        };

        var tab1 = VitePressCodeCardBuilder.BuildCodeGroup(tabs, activeTabIndex: 1, new VitePressCodeCardOptions(IsDark: true));
        Assert.True(tab1.IsCodeGroup);
        Assert.Equal(1, tab1.ActiveTabIndex);
        Assert.Equal("yarn add -D vitepress", tab1.CleanCode);

        // Must be valid JSON with VitePress underline tabs (Column.selectAction + brand_green + tool icons)
        using (var tDoc = JsonDocument.Parse(tab1.TemplateJson))
        {
            Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
        }

        Assert.Contains("\"action\":\"select_tab\"", tab1.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"associatedInputs\":\"none\"", tab1.TemplateJson, StringComparison.Ordinal);
        // Tab TextRuns must carry selectAction + explicit non-default color so clicking text works without hyperlink-blue tint
        Assert.Contains("\"text\":\"${tab0}\",\"size\":\"default\",\"color\":\"light\",\"isSubtle\":true,\"selectAction\":{\"type\":\"Action.Submit\"", tab1.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"text\":\"${tab1}\",\"size\":\"default\",\"color\":\"light\",\"weight\":\"bolder\",\"selectAction\":{\"type\":\"Action.Submit\"", tab1.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("brand_green.png", tab1.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("ico_pnpm.png", tab1.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("ico_yarn.png", tab1.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("ico_cmd.png", tab1.TemplateJson, StringComparison.Ordinal);

        // Light theme tabs use explicit "dark" foreground color on clickable TextRuns
        var tabLight = VitePressCodeCardBuilder.BuildCodeGroup(tabs, activeTabIndex: 0, new VitePressCodeCardOptions(IsDark: false));
        Assert.Contains("\"text\":\"${tab0}\",\"size\":\"default\",\"color\":\"dark\",\"weight\":\"bolder\",\"selectAction\":{\"type\":\"Action.Submit\"", tabLight.TemplateJson, StringComparison.Ordinal);

        // md:img tab with resolved local file URI renders native Adaptive Card Image element
        var imgTab = VitePressCodeCardBuilder.BuildCodeGroup(
            tabs,
            activeTabIndex: 2,
            new VitePressCodeCardOptions(IsDark: true),
            resolvedImageFileUri: "file:///C:/cache/console.png");
        Assert.Equal(2, imgTab.ActiveTabIndex);
        Assert.Contains("\"url\":\"${imgUrl}\"", imgTab.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"action\":\"open_image\"", imgTab.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"color\":\"good\",\"selectAction\":{\"type\":\"Action.Submit\",\"title\":\"Open Image\",\"associatedInputs\":\"none\",\"data\":{\"action\":\"open_image\"}}", imgTab.TemplateJson, StringComparison.Ordinal);
        using (var dDoc = JsonDocument.Parse(imgTab.DataJson))
        {
            Assert.Equal("file:///C:/cache/console.png", dDoc.RootElement.GetProperty("imgUrl").GetString());
            Assert.Equal("Console Preview", dDoc.RootElement.GetProperty("imgAlt").GetString());
        }

        // md:img tab without resolved file falls back cleanly to subtle text
        var imgFallback = VitePressCodeCardBuilder.BuildCodeGroup(
            tabs,
            activeTabIndex: 2,
            new VitePressCodeCardOptions(IsDark: true),
            resolvedImageFileUri: null);
        Assert.DoesNotContain("\"url\":\"${imgUrl}\"", imgFallback.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("imgFallback", imgFallback.DataJson, StringComparison.Ordinal);
    }
}
