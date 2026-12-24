using System.Runtime.CompilerServices;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Skills;
using ExtensionQuickAsk.Core.Storage;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class BuiltInSkillSystemTests
{
    [Fact]
    public void BuiltInSkillRegistry_LoadsEmbeddedQuickAskNativeRenderingSkillAndAllFourReferences()
    {
        var registry = BuiltInSkillRegistry.Default;
        Assert.NotEmpty(registry.AllSkills);

        var skill = registry.GetSkill("quickask-native-rendering");
        Assert.NotNull(skill);
        Assert.Equal("1.0.0", skill!.Version);
        Assert.Equal(SkillActivationMode.Always, skill.Activation);
        Assert.False(string.IsNullOrWhiteSpace(skill.CoreBodyMarkdown));
        Assert.Equal(4, skill.Topics.Count);

        Assert.Equal(
            ["vitepress-code-blocks", "mermaid-diagrams", "math-and-tables", "images-and-citations"],
            skill.Topics.Select(static t => t.Id).ToArray());

        var mermaidTopic = registry.GetTopic("QUICKASK-NATIVE-RENDERING", "MERMAID-DIAGRAMS");
        Assert.NotNull(mermaidTopic);
        Assert.Contains("sequenceDiagram", mermaidTopic!.BodyMarkdown, StringComparison.Ordinal);
        Assert.Contains("zenuml", mermaidTopic.BodyMarkdown, StringComparison.Ordinal);
    }

    [Fact]
    public void SkillFrontmatterParser_ParsesScalarsListsEscapesAndNestedConditionals()
    {
        const string sample = """
            ---
            id: custom-widget
            name: "Custom Widget Guide"
            priority: 42
            activation: conditional
            requires_flags: [AdaptiveProse, VitePressMac]
            triggers_substrings: ["$$", "\\frac", ":::"]
            triggers_en:
              - widget
              - card
            ---
            Header line.
            <!-- @if flag:Alpha && !Beta -->
            Keep Alpha
            <!-- @if flag:Gamma || Delta -->
            Keep Nested
            <!-- @endif -->
            <!-- @endif -->
            <!-- @if flag:Beta -->
            Drop Beta
            <!-- @endif -->
            Footer line.
            """;

        var parsed = SkillFrontmatterParser.Parse(sample);
        Assert.Equal("custom-widget", parsed.Scalars["id"]);
        Assert.Equal("Custom Widget Guide", parsed.Scalars["name"]);
        Assert.Equal("42", parsed.Scalars["priority"]);
        Assert.Equal(["AdaptiveProse", "VitePressMac"], parsed.Lists["requires_flags"]);
        Assert.Equal(["$$", "\\frac", ":::"], parsed.Lists["triggers_substrings"]);
        Assert.Equal(["widget", "card"], parsed.Lists["triggers_en"]);

        var evaluated = SkillFrontmatterParser.EvaluateConditionalBlocks(
            parsed.Body,
            flag => flag is "Alpha" or "Delta");
        Assert.Contains("Header line.", evaluated, StringComparison.Ordinal);
        Assert.Contains("Keep Alpha", evaluated, StringComparison.Ordinal);
        Assert.Contains("Keep Nested", evaluated, StringComparison.Ordinal);
        Assert.DoesNotContain("Drop Beta", evaluated, StringComparison.Ordinal);
        Assert.Contains("Footer line.", evaluated, StringComparison.Ordinal);
    }

    [Fact]
    public void BuiltInSkillComposer_PrunesDisabledSyntaxByRenderFeatureFlags()
    {
        // 1. All enabled + web tools active -> all capabilities present
        var allOn = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: true,
            LatestUserPrompt: "Draw a flowchart and compare pnpm vs yarn with $$x^2$$"));

        Assert.NotNull(allOn.StableCoreBlock);
        Assert.Contains("[!code hl]", allOn.StableCoreBlock, StringComparison.Ordinal);
        Assert.Contains("::: code-group", allOn.StableCoreBlock, StringComparison.Ordinal);
        Assert.Contains("```mermaid", allOn.StableCoreBlock, StringComparison.Ordinal);
        Assert.Contains("CSharpMath", allOn.StableCoreBlock, StringComparison.Ordinal);
        Assert.Contains("Web Citations", allOn.StableCoreBlock, StringComparison.Ordinal);

        // 2. VitePressMac disabled (Legacy code block) -> no VitePress magic comments or code-group taught
        var legacyCode = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled with { CodeBlockStyle = CodeBlockStyle.Legacy },
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "Compare pnpm and yarn install commands in TypeScript"));

        Assert.NotNull(legacyCode.StableCoreBlock);
        Assert.DoesNotContain("[!code hl]", legacyCode.StableCoreBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("::: code-group", legacyCode.StableCoreBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("quickask-native-rendering/vitepress-code-blocks", legacyCode.ActiveTopicIds);

        // 3. Mermaid disabled -> no Mermaid rules or mermaid-diagrams reference injected
        var noMermaid = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.Off,
            HasActiveWebTools: false,
            LatestUserPrompt: "画一个微服务架构流程图 flowchart"));

        Assert.NotNull(noMermaid.StableCoreBlock);
        Assert.DoesNotContain("```mermaid", noMermaid.StableCoreBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("quickask-native-rendering/mermaid-diagrams", noMermaid.ActiveTopicIds);

        // 4. NativeMath disabled but AdaptiveProse enabled -> table rules remain, CSharpMath block omitted
        var noMath = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled with { EnableNativeMathRendering = false },
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "Summarize the comparison in a markdown table"));

        Assert.NotNull(noMath.StableCoreBlock);
        Assert.DoesNotContain("CSharpMath", noMath.StableCoreBlock, StringComparison.Ordinal);
        Assert.Contains("quickask-native-rendering/math-and-tables", noMath.ActiveTopicIds);
        Assert.NotNull(noMath.DynamicReferenceBlock);
        Assert.DoesNotContain("CSharpMath", noMath.DynamicReferenceBlock, StringComparison.Ordinal);
        Assert.Contains("Tables", noMath.DynamicReferenceBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void BuiltInSkillComposer_MatchesIntentsWithoutFalseTriggersAndEnforcesTokenBudget()
    {
        // 1. Casual chat -> ONLY compact Layer 1 Core, zero dynamic references
        var casualZh = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "你好，今天天气真不错"));
        Assert.Empty(casualZh.ActiveTopicIds);
        Assert.Null(casualZh.DynamicReferenceBlock);
        Assert.NotNull(casualZh.StableCoreBlock);
        Assert.True(casualZh.StableCoreBlock!.Length <= 1_800, $"Core skill grew too large: {casualZh.StableCoreBlock.Length} chars");

        // 2. Short English words inside ordinary sentences must not false-trigger
        var casualEn = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "Let's go home and grab dinner together"));
        Assert.Empty(casualEn.ActiveTopicIds);
        Assert.Null(casualEn.DynamicReferenceBlock);

        // 3. Coding / multi-tool prompt -> triggers vitepress-code-blocks
        var codePrompt = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "对比 pnpm 和 yarn 安装命令，并展示 TypeScript 配置修改"));
        Assert.Contains("quickask-native-rendering/vitepress-code-blocks", codePrompt.ActiveTopicIds);
        Assert.Contains("code-group", codePrompt.DynamicReferenceBlock ?? string.Empty, StringComparison.Ordinal);

        // 4. Diagram prompt -> triggers mermaid-diagrams
        var diagramPrompt = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "画一个 OAuth2 授权码模式的时序图"));
        Assert.Contains("quickask-native-rendering/mermaid-diagrams", diagramPrompt.ActiveTopicIds);
        Assert.Contains("sequenceDiagram", diagramPrompt.DynamicReferenceBlock ?? string.Empty, StringComparison.Ordinal);

        // 5. Math prompt -> triggers math-and-tables
        var mathPrompt = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "推导 Transformer 的 Attention 数学公式"));
        Assert.Contains("quickask-native-rendering/math-and-tables", mathPrompt.ActiveTopicIds);
        Assert.Contains("CSharpMath", mathPrompt.DynamicReferenceBlock ?? string.Empty, StringComparison.Ordinal);

        // 6. Tight model context window (<= 8192 tokens) -> skips Layer 2 to preserve history budget
        var smallWindow = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: true,
            LatestUserPrompt: "Draw a flowchart and write TypeScript code with math formulas",
            ModelContextWindowTokens: 4_096));
        Assert.NotNull(smallWindow.StableCoreBlock);
        Assert.Null(smallWindow.DynamicReferenceBlock);
        Assert.Empty(smallWindow.ActiveTopicIds);

        // 7. Strict MaxDynamicChars budget drops overflow topics cleanly instead of mid-block truncation
        var tightBudget = BuiltInSkillComposer.Compose(
            new SkillResolutionContext(
                RenderFlags: RenderFeatureFlags.AllEnabled,
                MermaidMode: MermaidRenderMode.LocalOnly,
                HasActiveWebTools: true,
                LatestUserPrompt: "Draw flowchart, write TypeScript code, derive math formula, and show image"),
            budget: new SkillBudgetOptions(MaxCoreChars: 2_400, MaxDynamicChars: 1_500, MinContextWindowForDynamicTokens: 8_192));
        Assert.NotNull(tightBudget.DynamicReferenceBlock);
        Assert.True(tightBudget.DynamicReferenceBlock!.Length <= 1_500);
        Assert.True(tightBudget.ActiveTopicIds.Count < 4);
    }

    [Fact]
    public void ContextWindowBuilder_PlacesStableSkillCoreBeforeMemoryAndDynamicReferencesAfterMemory()
    {
        var session = new ChatSession
        {
            Id = "s1",
            Title = "Test",
            ProviderId = AiProviderMetadata.OpenAiId,
            Model = "gpt-4o",
            SystemPrompt = "BASE_SYSTEM_PROMPT",
        };
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s1", TurnIndex = 0, Role = ChatMessageRole.ContextSummary, Content = "SUMMARY_BLOCK", Status = MessageStatus.Complete },
            new() { Id = 2, SessionId = "s1", TurnIndex = 1, Role = ChatMessageRole.User, Content = "Draw a sequence diagram", Status = MessageStatus.Complete },
        };

        var turn1Skill = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "Draw a sequence diagram"));
        var turn2Skill = BuiltInSkillComposer.Compose(new SkillResolutionContext(
            RenderFlags: RenderFeatureFlags.AllEnabled,
            MermaidMode: MermaidRenderMode.LocalOnly,
            HasActiveWebTools: false,
            LatestUserPrompt: "你好"));

        // StableCoreBlock must be byte-identical across turns for optimal LLM prompt caching
        Assert.Equal(turn1Skill.StableCoreBlock, turn2Skill.StableCoreBlock);

        var res = ContextWindowBuilder.BuildRequest(
            session,
            messages,
            GlobalChatSettings.Default,
            injectedMemoryBlock: "MEMORY_BLOCK",
            injectedMemoryCount: 1,
            injectedSkillCoreBlock: turn1Skill.StableCoreBlock,
            injectedSkillDynamicBlock: turn1Skill.DynamicReferenceBlock);

        var sys = res.Request.SystemPrompt!;
        var baseIdx = sys.IndexOf("BASE_SYSTEM_PROMPT", StringComparison.Ordinal);
        var coreIdx = sys.IndexOf("## Response Formatting Capabilities", StringComparison.Ordinal);
        var sumIdx = sys.IndexOf("SUMMARY_BLOCK", StringComparison.Ordinal);
        var memIdx = sys.IndexOf("MEMORY_BLOCK", StringComparison.Ordinal);
        var dynIdx = sys.IndexOf("### Reference: Native Mermaid Diagrams", StringComparison.Ordinal);

        Assert.True(baseIdx >= 0 && coreIdx > baseIdx && memIdx > coreIdx && sumIdx > memIdx && dynIdx > sumIdx,
            $"Unexpected system prompt ordering: base={baseIdx}, core={coreIdx}, mem={memIdx}, sum={sumIdx}, dyn={dynIdx}");
        Assert.True(res.Stats.EstimatedChars >= sys.Length);
    }

    [Fact]
    public async Task ChatTaskManager_InjectsBuiltInSkillInChat_AndExcludesAuxiliaryExtractAndSummaryCalls()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"quickask_skill_test_{Guid.NewGuid():N}.db");
        try
        {
            using var repo = new SqliteChatRepository(dbPath);
            repo.Initialize();
            var protector = new DpapiSecretProtector();
            var cfg = repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
            cfg.EncryptedApiKey = protector.Protect("sk-unit-test");
            repo.SaveProviderConfig(cfg);

            var capturedRequests = new List<AiChatRequest>();
            var fakeProvider = new CapturingFakeProvider(capturedRequests);
            var factory = new AiProviderFactory([fakeProvider]);

            using var manager = new ChatTaskManager(
                repo,
                protector,
                factory,
                () => GlobalChatSettings.Default with
                {
                    StreamThrottleMs = 50,
                    EnableWebSearchToolsInChat = false,
                    EnableTodoToolsInChat = false,
                    EnableLongTermMemory = false,
                },
                isHostForegroundChecker: () => true,
                modelCatalog: ModelCatalogService.Default);

            var session = manager.CreateSession(useWebSearch: false);
            manager.StartPrompt(session.Id, "请用 Mermaid 画一个系统流程图并附 TypeScript 示例");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (manager.IsSessionRunning(session.Id) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            Assert.Single(capturedRequests);
            var chatSystem = capturedRequests[0].SystemPrompt ?? string.Empty;
            Assert.Contains("## Response Formatting Capabilities", chatSystem, StringComparison.Ordinal);
            Assert.Contains("### Reference: VitePress Native Code Blocks", chatSystem, StringComparison.Ordinal);
            Assert.Contains("### Reference: Native Mermaid Diagrams", chatSystem, StringComparison.Ordinal);

            // Auxiliary calls (memory extraction, todo extraction, context compression) must stay clean without rendering skill
            await manager.ExtractMemoriesFromSessionAsync(session.Id);
            await manager.ExtractTodosFromSessionAsync(session.Id);
            await manager.CompressContextWithSummaryAsync(session.Id);

            Assert.Equal(4, capturedRequests.Count);
            for (var i = 1; i < capturedRequests.Count; i++)
            {
                var auxSystem = capturedRequests[i].SystemPrompt ?? string.Empty;
                Assert.DoesNotContain("## Response Formatting Capabilities", auxSystem, StringComparison.Ordinal);
                Assert.DoesNotContain("### Reference:", auxSystem, StringComparison.Ordinal);
            }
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
    public void RenderDebugExporter_WritesBuiltInSkillSnapshotFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"quickask_skill_export_{Guid.NewGuid():N}");
        try
        {
            var sample = new RenderCorpusSample("01-min", "Prose", "Minimal", "Desc", "Hello **world**", IsCustom: false);
            var res = RenderDebugExporter.ExportSamples([sample], tempDir);
            var snapshotPath = Path.Combine(res.OutputDirectory, "builtin_skill_snapshot.md");
            Assert.True(File.Exists(snapshotPath));
            var content = File.ReadAllText(snapshotPath);
            Assert.Contains("quickask-native-rendering", content, StringComparison.Ordinal);
            Assert.Contains("Layer 1", content, StringComparison.Ordinal);
            Assert.Contains("Layer 2", content, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class CapturingFakeProvider(List<AiChatRequest> captured) : IAiChatProvider
    {
        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            captured.Add(request);
            await Task.Yield();
            yield return new AiStreamChunk(AiChunkKind.Content, "[]");
        }

        public Task<ModelFetchResult> FetchModelsAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelFetchResult(true, [], "OK"));

        public Task<ConnectionTestResult> TestConnectionAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings settings,
            CancellationToken cancellationToken,
            string? overrideModel = null) =>
            Task.FromResult(new ConnectionTestResult(true, "OK", 10, 200));
    }
}
