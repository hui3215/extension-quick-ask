using System.Buffers.Binary;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class BrandIconAndFollowUpComposerTests
{
    private static string FindAppAssetsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ExtensionQuickAsk.sln")))
            {
                return Path.Combine(dir.FullName, "ExtensionQuickAsk");
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate ExtensionQuickAsk.sln.");
    }

    [Fact]
    public void BrandIconPngRenderer_RasterizesOfficialBrandSvgsToValidHiDpiPngs()
    {
        var appDir = FindAppAssetsRoot();
        var tempCache = Path.Combine(Path.GetTempPath(), $"quickask_brand_test_{Guid.NewGuid():N}");
        try
        {
            var darkRenderer = new BrandIconPngRenderer(tempCache, appDir, () => true);
            var lightRenderer = new BrandIconPngRenderer(tempCache, appDir, () => false);

            var testKeys = new[]
            {
                BrandIconKey.DeepSeek,
                BrandIconKey.OpenAI,
                BrandIconKey.Claude,
                BrandIconKey.Gemini,
                BrandIconKey.Qwen,
                BrandIconKey.AppBrand,
            };

            foreach (var key in testKeys)
            {
                var darkUri = darkRenderer.GetOrRenderBrandIconUri(key, logicalSize: 20, dpiScale: 3.0f);
                var lightUri = lightRenderer.GetOrRenderBrandIconUri(key, logicalSize: 20, dpiScale: 3.0f);

                Assert.NotNull(darkUri);
                Assert.NotNull(lightUri);
                Assert.StartsWith("file:///", darkUri!, StringComparison.OrdinalIgnoreCase);

                var darkPath = new Uri(darkUri!).LocalPath;
                var lightPath = new Uri(lightUri!).LocalPath;
                Assert.True(File.Exists(darkPath));
                Assert.True(File.Exists(lightPath));

                var bytes = File.ReadAllBytes(darkPath);
                AssertValidPng(bytes, expectedWidth: 60, expectedHeight: 60);
            }
        }
        finally
        {
            if (Directory.Exists(tempCache))
            {
                Directory.Delete(tempCache, recursive: true);
            }
        }
    }

    [Fact]
    public void AdaptiveMarkdownCompiler_PrependsAssistantLogoHeaderToProseAndCodeFirstReplies()
    {
        const string fakeIconUri = "file:///C:/cache/brand_deepseek_dark_60.png";
        var header = new AssistantHeaderInfo("deepseek-flash", fakeIconUri, "1.0s · 85 tok · 82 tok/s");

        // 1. Prose-first reply embeds header in the same card (zero extra gap)
        var proseCompiled = AdaptiveMarkdownCompiler.Compile("你好！有什么可以帮你的吗？", leadingHeader: header);
        Assert.Equal(1, proseCompiled.AdaptiveCardCount);
        Assert.Single(proseCompiled.Segments);

        var card = proseCompiled.Segments[0];
        Assert.Contains(fakeIconUri, card.TemplateJson!, StringComparison.Ordinal);
        Assert.Contains("\"width\":\"20px\"", card.TemplateJson!, StringComparison.Ordinal);
        Assert.Contains("deepseek-flash", card.DataJson!, StringComparison.Ordinal);
        Assert.Contains("1.0s · 85 tok · 82 tok/s", card.DataJson!, StringComparison.Ordinal);

        using var tDoc = JsonDocument.Parse(card.TemplateJson!);
        using var dDoc = JsonDocument.Parse(card.DataJson!);
        Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());

        // 2. Code-first reply flushes standalone header card before code block
        var codeCompiled = AdaptiveMarkdownCompiler.Compile("```csharp\nvar x = 1;\n```", leadingHeader: header);
        Assert.Equal(2, codeCompiled.Segments.Count);
        Assert.Equal(CompiledSegmentKind.AdaptiveProseCard, codeCompiled.Segments[0].Kind);
        Assert.Equal(CompiledSegmentKind.CodeBlock, codeCompiled.Segments[1].Kind);
        Assert.Contains(fakeIconUri, codeCompiled.Segments[0].TemplateJson!, StringComparison.Ordinal);

        // 3. Standalone header safely isolates template expressions in model names
        var trickyHeader = new AssistantHeaderInfo("my-${model}-v1", fakeIconUri, null);
        var standalone = AdaptiveMarkdownCompiler.BuildStandaloneAssistantHeaderCard(trickyHeader);
        Assert.DoesNotContain("my-${model}-v1", standalone.TemplateJson!, StringComparison.Ordinal);
        Assert.Contains("my-${model}-v1", standalone.DataJson!, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkdownConversationFormatter_SuppressesMarkdownHeaderWhenDisabled_AndFormatsMetrics()
    {
        var session = new ChatSession
        {
            Id = "s-hdr",
            ProviderId = AiProviderMetadata.DeepSeekId,
            Model = "deepseek-flash",
        };
        var msg = new ChatMessage
        {
            Id = 2,
            SessionId = "s-hdr",
            TurnIndex = 1,
            Role = ChatMessageRole.Assistant,
            Model = "deepseek-flash",
            Content = "Hello!",
            Status = MessageStatus.Complete,
            ElapsedMs = 1000,
            OutputTokens = 85,
        };

        var metrics = MarkdownConversationFormatter.FormatAssistantMetrics(1000, MessageStatus.Complete, 85);
        Assert.Equal("1.0s · 85 tok · 85 tok/s", metrics);
        Assert.Null(MarkdownConversationFormatter.FormatAssistantMetrics(1000, MessageStatus.Streaming, 85));

        var withoutHeader = MarkdownConversationFormatter.FormatMessagesSegment(
            session,
            [msg],
            liveSnapshot: null,
            mermaidResolver: null,
            ConversationFormatOptions.CleanCanvas with { IncludeAssistantHeader = false });
        Assert.DoesNotContain("### deepseek-flash", withoutHeader, StringComparison.Ordinal);
        Assert.Contains("Hello!", withoutHeader, StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteRepository_PersistsTriStateSessionUseReasoning()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"quickask_reasoning_db_{Guid.NewGuid():N}.db");
        try
        {
            using var repo = new SqliteChatRepository(dbPath);
            repo.Initialize();

            var session = new ChatSession
            {
                Id = "sess-reason",
                Title = "Reasoning Toggle Test",
                ProviderId = AiProviderMetadata.DeepSeekId,
                Model = "deepseek-flash",
                UseReasoning = null,
                CreatedAtUtc = 1000,
                UpdatedAtUtc = 1000,
            };
            repo.CreateSession(session);

            Assert.Null(repo.GetSession(session.Id)!.UseReasoning);

            repo.SetSessionUseReasoning(session.Id, false);
            Assert.False(repo.GetSession(session.Id)!.UseReasoning);

            repo.SetSessionUseReasoning(session.Id, true);
            Assert.True(repo.GetSession(session.Id)!.UseReasoning);

            repo.SetSessionUseReasoning(session.Id, null);
            Assert.Null(repo.GetSession(session.Id)!.UseReasoning);
        }
        finally
        {
            if (File.Exists(dbPath))
            {
                try
                {
                    File.Delete(dbPath);
                }
                catch
                {
                }
            }
        }
    }

    [Fact]
    public void ContextWindowBuilder_AppliesSessionUseReasoningOverrideAcrossModelTypes()
    {
        var catalog = ModelCatalogService.Default;
        var deepSeekCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        var openAiCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var settings = GlobalChatSettings.Default;

        // 1. DeepSeek Flash supports toggling off (default: high)
        var dsModel = catalog.ResolveModel(deepSeekCfg, "deepseek-flash", settings);
        var dsSession = new ChatSession { Id = "ds1", ProviderId = deepSeekCfg.ProviderId, Model = "deepseek-flash" };
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "ds1", TurnIndex = 1, Role = ChatMessageRole.User, Content = "hi" },
        };

        // Inherit default -> On, not explicit override
        var dsDefault = ContextWindowBuilder.ResolveSessionThinking(dsSession, dsModel);
        Assert.Equal(SessionThinkingMode.On, dsDefault.Mode);
        Assert.True(dsDefault.CanToggleOff);
        Assert.False(dsDefault.IsExplicitOverride);

        // Toggle Off -> explicitly sends "off"
        dsSession.UseReasoning = false;
        var dsOffBuild = ContextWindowBuilder.BuildRequest(dsSession, messages, settings, resolvedModel: dsModel);
        Assert.Equal("off", dsOffBuild.Request.ReasoningEffort);
        Assert.True(dsOffBuild.Request.IsReasoningEffortExplicit);

        // Toggle On -> explicitly sends non-off level
        dsSession.UseReasoning = true;
        var dsOnBuild = ContextWindowBuilder.BuildRequest(dsSession, messages, settings, resolvedModel: dsModel);
        Assert.Equal("high", dsOnBuild.Request.ReasoningEffort);
        Assert.True(dsOnBuild.Request.IsReasoningEffortExplicit);

        // 2. Non-reasoning model (gpt-4o) -> Unsupported
        var gpt4oModel = catalog.ResolveModel(openAiCfg, "gpt-4o", settings);
        var gpt4oSession = new ChatSession { Id = "oa1", ProviderId = openAiCfg.ProviderId, Model = "gpt-4o", UseReasoning = true };
        var gpt4oRes = ContextWindowBuilder.ResolveSessionThinking(gpt4oSession, gpt4oModel);
        Assert.Equal(SessionThinkingMode.Unsupported, gpt4oRes.Mode);
        Assert.False(gpt4oRes.SupportsReasoning);

        // 3. Always-on reasoning model (o3-mini has [low, medium, high], no "off") -> AlwaysOn
        var o3Model = catalog.ResolveModel(openAiCfg, "o3-mini", settings);
        var o3Session = new ChatSession { Id = "oa2", ProviderId = openAiCfg.ProviderId, Model = "o3-mini", UseReasoning = false };
        var o3Res = ContextWindowBuilder.ResolveSessionThinking(o3Session, o3Model);
        Assert.Equal(SessionThinkingMode.AlwaysOn, o3Res.Mode);
        Assert.False(o3Res.CanToggleOff);
        Assert.True(o3Res.IsEnabled);
    }

    [Fact]
    public void InlineFollowUpCardBuilder_BuildsAutoExpandingCapsuleWithThinkingToggleAndSafeDraftBinding()
    {
        var tempAssets = Path.Combine(Path.GetTempPath(), $"quickask_composer_test_{Guid.NewGuid():N}");
        try
        {
            var store = new FollowUpComposerAssetStore(tempAssets);

            // Verify generated PNG assets in Dark & Light, Zh & En
            foreach (var isDark in new[] { true, false })
            {
                foreach (var isZh in new[] { true, false })
                {
                    var palette = store.GetPalette(isDark, isZh);
                    AssertValidPng(File.ReadAllBytes(new Uri(palette.TopLeftCornerUri).LocalPath), 48, 48);
                    AssertValidPng(File.ReadAllBytes(new Uri(palette.SendButtonUri).LocalPath), 96, 96);
                    AssertValidPng(
                        File.ReadAllBytes(new Uri(palette.ThinkingOffPillUri).LocalPath),
                        palette.ThinkingPillWidthDip * 3,
                        FollowUpComposerAssetStore.ThinkingPillHeightDip * 3);
                    AssertValidPng(
                        File.ReadAllBytes(new Uri(palette.ThinkingOnPillUri).LocalPath),
                        palette.ThinkingPillWidthDip * 3,
                        FollowUpComposerAssetStore.ThinkingPillHeightDip * 3);
                }
            }

            // Card with thinking enabled + multiline draft containing template syntax
            var payload = InlineFollowUpCardBuilder.Build(new InlineFollowUpCardOptions(
                IsDark: true,
                IsZh: true,
                ThinkingMode: SessionThinkingMode.On,
                DraftText: "第一行 ${evil}\n第二行 \"quotes\"",
                AssetStore: store));

            using var tDoc = JsonDocument.Parse(payload.TemplateJson);
            using var dDoc = JsonDocument.Parse(payload.DataJson);
            Assert.Equal("AdaptiveCard", tDoc.RootElement.GetProperty("type").GetString());
            Assert.False(tDoc.RootElement.TryGetProperty("actions", out _));
            Assert.Contains("\"isMultiline\":true", payload.TemplateJson, StringComparison.Ordinal);
            Assert.Contains("\"associatedInputs\":\"auto\"", payload.TemplateJson, StringComparison.Ordinal);
            Assert.Contains("\"action\":\"toggle_thinking\"", payload.TemplateJson, StringComparison.Ordinal);
            Assert.Contains("\"action\":\"send\"", payload.TemplateJson, StringComparison.Ordinal);
            Assert.DoesNotContain("${evil}", payload.TemplateJson, StringComparison.Ordinal);
            Assert.Equal("第一行 ${evil}\n第二行 \"quotes\"", dDoc.RootElement.GetProperty("draft").GetString());

            // Card for non-reasoning model omits thinking toggle completely
            var noThinkPayload = InlineFollowUpCardBuilder.Build(new InlineFollowUpCardOptions(
                IsDark: false,
                IsZh: false,
                ThinkingMode: SessionThinkingMode.Unsupported,
                DraftText: string.Empty,
                AssetStore: store));
            Assert.DoesNotContain("toggle_thinking", noThinkPayload.TemplateJson, StringComparison.Ordinal);
            Assert.Contains("\"action\":\"send\"", noThinkPayload.TemplateJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"value\":\"${draft}\"", noThinkPayload.TemplateJson, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempAssets))
            {
                Directory.Delete(tempAssets, recursive: true);
            }
        }
    }

    [Fact]
    public void InlineEnterSubmitDetector_SubmitsOnPlainEnter_AndPreservesShiftEnterImeAndPaste()
    {
        var detector = new InlineEnterSubmitDetector();

        // 1. Initial focus never submits even if text already ends with newline
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "hello\r", true, false, false, false, 1000).Action);

        // 2. Typing normal text & CJK IME Enter commit (no newline inserted) -> None
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "你好", false, false, false, false, 1100).Action);
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "你好世界", true, false, false, false, 1150).Action);

        // 3. Plain Enter inserts single '\r' -> Submit cleaned prompt without trailing newline
        var submit1 = detector.Evaluate(1, "你好世界\r", true, false, false, false, 1200);
        Assert.Equal(InlineEnterActionKind.Submit, submit1.Action);
        Assert.Equal("你好世界", submit1.PromptToSend);

        // 4. Cooldown blocks accidental double-submit immediately after send
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "\r", true, false, false, false, 1300).Action);

        // 5. Shift+Enter inserts newline -> preserved, not submitted
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "第一行", false, false, false, false, 2000).Action);
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "第一行\r", true, shiftDown: true, false, false, 2050).Action);
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "第一行\r第二行", false, false, false, false, 2350).Action);

        // 6. Plain Enter after previous Shift+Enter submits full multiline text (stripping only the trigger Enter)
        var submit2 = detector.Evaluate(1, "第一行\r第二行\r", true, false, false, false, 2400);
        Assert.Equal(InlineEnterActionKind.Submit, submit2.Action);
        Assert.Equal("第一行\n第二行", submit2.PromptToSend);

        // 7. Multi-line paste (Ctrl+V) never triggers submit
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "", false, false, false, false, 3000).Action);
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(1, "line1\r\nline2\r\nline3", false, false, ctrlDown: true, false, 3050).Action);

        // 8. Mid-text Enter (caret in middle) still submits original clean text without splitting it
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(2, "abc def", false, false, false, false, 4000).Action);
        var submit3 = detector.Evaluate(2, "abc\r def", true, false, false, false, 4040);
        Assert.Equal(InlineEnterActionKind.Submit, submit3.Action);
        Assert.Equal("abc def", submit3.PromptToSend);

        // 9. Empty box + Enter -> ClearEmptyNewline (never submits empty message)
        Assert.Equal(InlineEnterActionKind.None, detector.Evaluate(3, "", false, false, false, false, 5000).Action);
        var emptyEnter = detector.Evaluate(3, "\r", true, false, false, false, 5040);
        Assert.Equal(InlineEnterActionKind.ClearEmptyNewline, emptyEnter.Action);
    }

    [Fact]
    public void FormatStreamingPlainText_AvoidsMarkdownBlockquotes_AndDeduplicatesCollapsedToolReasoning()
    {
        // 1. Waiting for first token
        var waiting = MarkdownConversationFormatter.FormatStreamingPlainText(null, null, 0, collapseCompletedReasoning: true);
        Assert.False(string.IsNullOrWhiteSpace(waiting));
        Assert.DoesNotContain("> ", waiting, StringComparison.Ordinal);

        // 2. Reasoning-only streaming emits last 6 lines without "> " blockquote prefix or "---"
        var reasoningLines = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"step {i}"));
        var thinking = MarkdownConversationFormatter.FormatStreamingPlainText(string.Empty, reasoningLines, 1200, collapseCompletedReasoning: true);
        Assert.DoesNotContain("\n> ", thinking, StringComparison.Ordinal);
        Assert.DoesNotContain("---", thinking, StringComparison.Ordinal);
        Assert.Contains("step 10", thinking, StringComparison.Ordinal);
        Assert.DoesNotContain("step 1\n", thinking, StringComparison.Ordinal);

        // 3. Tool-round with collapsed reasoning: growing reasoning text must NOT mutate output (zero UI churn)
        const string toolNotes = "> **Web Search** (Bing) · 6 results\n\n";
        var snap1 = MarkdownConversationFormatter.FormatStreamingPlainText(toolNotes, "thinking round 1...", 4000, collapseCompletedReasoning: true);
        var snap2 = MarkdownConversationFormatter.FormatStreamingPlainText(toolNotes, "thinking round 1... much longer reasoning trace 12345", 9000, collapseCompletedReasoning: true);
        Assert.Equal(snap1, snap2);
        Assert.DoesNotContain("> **", snap1, StringComparison.Ordinal);
        Assert.Contains("• Web Search (Bing) · 6 results", snap1, StringComparison.Ordinal);
    }

    private static void AssertValidPng(byte[] bytes, int expectedWidth, int expectedHeight)
    {
        Assert.True(bytes.Length > 40, $"PNG payload too small ({bytes.Length} bytes).");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);

        var width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4));
        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
    }
}
