using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class ModelCatalogTests
{
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public MockHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return _handler(request, cancellationToken);
        }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "QuickAskCatalogTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDeleteDir(string path)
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

    private static string BuildMinimalValidCatalogYaml(
        string catalogVersion = "2026.12.20",
        int schemaVersion = 1,
        string minAppVersion = "0.2.0",
        string extraModelBlock = "") => $$"""
        # Test catalog
        schemaVersion: {{schemaVersion}}
        catalogVersion: "{{catalogVersion}}"
        minAppVersion: "{{minAppVersion}}"

        providers:
          - id: openai
            displayName: "OpenAI Test"
            shortName: "OpenAI"
            protocol: openai
            defaultBaseUrl: "https://api.openai.com/v1"
            defaultModel: "gpt-6.2-sol"
            defaultMaxOutputTokensCap: 128000
            recommendedModels: [gpt-6.2-sol, gpt-6.4-preview]
            models:
              - id: gpt-6.2-sol
                displayName: "GPT-6.2 Sol"
                contextWindow: 1050000
                maxOutputTokens: 128000
                supportsTemperature: false
                capabilities:
                  vision: true
                  reasoning: true
                  toolCalling: true
                reasoning:
                  levels: [low, medium, high, xhigh, max]
                  defaultLevel: medium
                  strategy: openai_effort
                pricing:
                  input: 2.0
                  output: 10.0
                  cachedInput: 0.1
                deprecated: false
              - id: gpt-6.4-preview
                displayName: "GPT-6.4 Preview"
                contextWindow: 2000000
                maxOutputTokens: 128000
                supportsTemperature: false
                capabilities: { vision: true, reasoning: true, toolCalling: true }
                reasoning: { levels: [low, medium, high], defaultLevel: high, strategy: openai_effort }
                deprecated: false
              - id: gpt-legacy
                displayName: "GPT Legacy"
                contextWindow: 32000
                capabilities: { vision: false, reasoning: false, toolCalling: true }
                deprecated: true
                deprecatedNote: "请迁移至 gpt-6.2-sol"
        {{extraModelBlock}}
        customPresets:
          - presetId: ollama
            displayName: "Ollama"
            subtitle: "Local"
            protocol: openai
            defaultBaseUrl: "http://localhost:11434/v1"
            defaultModel: "qwen2.5-coder:7b"
            alias: ollama
            requiresApiKey: false

        inferenceRules:
          - name: "Custom VL rule"
            matchType: regex
            pattern: "-vl$"
            contextWindow: 256000
            capabilities: { vision: true, toolCalling: true }
          - name: "Prefix rule"
            matchType: prefix
            pattern: "myreason-"
            contextWindow: 512000
            maxOutputTokens: 64000
            supportsTemperature: false
            capabilities: { reasoning: true }
            reasoning: { levels: ["off", low, high], defaultLevel: high, strategy: openai_effort }
        """;

    [Fact]
    public void EmbeddedCatalog_ParsesAllBuiltInProvidersPresetsAndRulesCleanly()
    {
        var doc = ModelCatalogYamlLoader.LoadEmbeddedSnapshot();
        Assert.Equal(1, doc.SchemaVersion);
        Assert.False(string.IsNullOrWhiteSpace(doc.CatalogVersion));
        Assert.Equal(5, doc.Providers.Count);
        Assert.Equal(6, doc.CustomPresets.Count);
        Assert.True(doc.InferenceRules.Count >= 15);

        Assert.NotNull(doc.FindProvider("openai"));
        Assert.NotNull(doc.FindProvider("anthropic"));
        Assert.NotNull(doc.FindProvider("deepseek"));
        Assert.NotNull(doc.FindProvider("gemini"));
        Assert.NotNull(doc.FindProvider("zhipu"));

        // Verify quoted "off" was parsed as string "off" (not boolean false)
        var terra = doc.FindModel("openai", "gpt-6.1-terra");
        Assert.NotNull(terra);
        Assert.NotNull(terra!.Reasoning);
        Assert.Contains("off", terra.Reasoning!.Levels);
        Assert.Equal(1_050_000, terra.ContextWindow);
        Assert.Equal(128_000, terra.MaxOutputTokens);
        Assert.Equal(false, terra.SupportsTemperature);
    }

    [Fact]
    public void YamlParser_HandlesCommentsQuotesEscapesFlowStructures_AndRejectsInvalidOrOversized()
    {
        var yaml = """
            # leading comment
            title: "Hello \"World\" \nLine2" # trailing comment
            single: 'It''s fine # not a comment'
            flowList: [a, "b, c", 'd']
            flowMap: { vision: true, count: 42, empty: null }
            nested:
              - id: item-1
                tags:
                  - alpha
                  - beta
            """;

        var root = Assert.IsType<YamlMappingNode>(CatalogYamlParser.Parse(yaml));
        Assert.Equal("Hello \"World\" \nLine2", ((YamlScalarNode)root.Entries["title"]).Value);
        Assert.Equal("It's fine # not a comment", ((YamlScalarNode)root.Entries["single"]).Value);

        var flowList = Assert.IsType<YamlSequenceNode>(root.Entries["flowList"]);
        Assert.Equal(3, flowList.Items.Count);
        Assert.Equal("b, c", ((YamlScalarNode)flowList.Items[1]).Value);

        var flowMap = Assert.IsType<YamlMappingNode>(root.Entries["flowMap"]);
        Assert.True(((YamlScalarNode)flowMap.Entries["empty"]).IsNull);

        // Tab indentation rejected
        Assert.Throws<YamlParseException>(() => CatalogYamlParser.Parse("a:\n\tb: 1"));

        // Oversized (> 512 KB) rejected
        var oversized = "key: \"" + new string('x', CatalogYamlParser.MaxInputBytes + 16) + "\"";
        Assert.Throws<YamlParseException>(() => CatalogYamlParser.Parse(oversized));
    }

    [Fact]
    public async Task ModelCatalogService_TtlEtag304_MirrorFallback_AndCorruptCacheFallbackWork()
    {
        var tempDir = CreateTempDir();
        try
        {
            var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
            var remoteYamlV1 = BuildMinimalValidCatalogYaml(catalogVersion: "2026.12.20");
            var primaryShouldFail = true;
            var return304 = false;

            using var handler = new MockHttpHandler((req, _) =>
            {
                var uri = req.RequestUri!.ToString();
                if (primaryShouldFail && uri.Contains("raw.githubusercontent.com", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                }

                if (return304)
                {
                    Assert.Equal("\"etag-v1\"", req.Headers.IfNoneMatch.ToString());
                    Assert.NotNull(req.Headers.IfModifiedSince);
                    var notMod = new HttpResponseMessage(HttpStatusCode.NotModified);
                    notMod.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
                    return Task.FromResult(notMod);
                }

                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(remoteYamlV1, Encoding.UTF8, "text/yaml"),
                };
                ok.Headers.ETag = new EntityTagHeaderValue("\"etag-v1\"");
                ok.Content.Headers.LastModified = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
                return Task.FromResult(ok);
            });

            using var svc = new ModelCatalogService(
                cacheDirectory: tempDir,
                httpClientFactory: () => new HttpClient(handler, disposeHandler: false),
                currentAppVersion: new Version(0, 2, 0, 0),
                ttl: TimeSpan.FromHours(24),
                requestTimeout: TimeSpan.FromSeconds(5),
                utcNowProvider: () => now);

            // Initial load before any cache uses embedded snapshot
            Assert.Equal(CatalogLoadSource.EmbeddedSnapshot, svc.CurrentSource);

            // 1. Primary fails (503) -> automatically falls back to jsDelivr mirror and caches to disk
            var firstRefresh = await svc.RefreshAsync(force: true);
            Assert.True(firstRefresh.Success);
            Assert.True(firstRefresh.Updated);
            Assert.Equal("2026.12.20", firstRefresh.CatalogVersion);
            Assert.Equal(CatalogLoadSource.RemoteMirror, firstRefresh.Source);
            Assert.Equal(2, handler.Requests.Count); // primary + mirror
            Assert.True(File.Exists(Path.Combine(tempDir, "models.yaml")));
            Assert.True(File.Exists(Path.Combine(tempDir, "meta.json")));

            // 2. Within TTL (12h later): non-forced refresh sends ZERO HTTP requests
            now = now.AddHours(12);
            var cachedRefresh = await svc.RefreshAsync(force: false);
            Assert.True(cachedRefresh.Success);
            Assert.False(cachedRefresh.Updated);
            Assert.Equal(2, handler.Requests.Count);

            // 3. After TTL expires (25h total): conditional request gets 304 Not Modified and updates fetchedAtUtc only
            now = now.AddHours(13);
            primaryShouldFail = false;
            return304 = true;
            var condRefresh = await svc.RefreshAsync(force: false);
            Assert.True(condRefresh.Success);
            Assert.True(condRefresh.NotModified);
            Assert.False(condRefresh.Updated);
            Assert.Equal(3, handler.Requests.Count);
            Assert.Equal(now, svc.CurrentCacheMeta!.FetchedAtUtc);
            Assert.False(svc.IsCacheExpired());

            // 4. Reloading from disk picks up LocalCache immediately
            using var svcReloaded = new ModelCatalogService(
                cacheDirectory: tempDir,
                httpClientFactory: () => new HttpClient(handler, disposeHandler: false),
                currentAppVersion: new Version(0, 2, 0, 0),
                utcNowProvider: () => now);
            Assert.Equal(CatalogLoadSource.LocalCache, svcReloaded.CurrentSource);
            Assert.Equal("2026.12.20", svcReloaded.CurrentCatalog.CatalogVersion);

            // 5. Corrupt local cache falls back cleanly to embedded snapshot
            File.WriteAllText(Path.Combine(tempDir, "models.yaml"), ":\tbad: [yaml");
            using var svcCorrupt = new ModelCatalogService(
                cacheDirectory: tempDir,
                currentAppVersion: new Version(0, 2, 0, 0));
            Assert.Equal(CatalogLoadSource.EmbeddedSnapshot, svcCorrupt.CurrentSource);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task ModelCatalogService_RejectsIncompatibleSchemaOrMinAppVersion_AndFallsBack()
    {
        var tempDir = CreateTempDir();
        try
        {
            var badSchemaYaml = BuildMinimalValidCatalogYaml(catalogVersion: "2026.12.25", schemaVersion: 99);
            using var badSchemaHandler = new MockHttpHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(badSchemaYaml, Encoding.UTF8, "text/yaml"),
                }));

            using var svc1 = new ModelCatalogService(
                cacheDirectory: tempDir,
                httpClientFactory: () => new HttpClient(badSchemaHandler, disposeHandler: false),
                currentAppVersion: new Version(0, 2, 0, 0));

            var embeddedVer = svc1.CurrentCatalog.CatalogVersion;
            var res1 = await svc1.RefreshAsync(force: true);
            Assert.False(res1.Success);
            Assert.Equal(embeddedVer, svc1.CurrentCatalog.CatalogVersion);
            Assert.Equal(CatalogLoadSource.EmbeddedSnapshot, svc1.CurrentSource);

            var futureAppYaml = BuildMinimalValidCatalogYaml(catalogVersion: "2026.12.26", schemaVersion: 1, minAppVersion: "9.5.0");
            using var futureAppHandler = new MockHttpHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(futureAppYaml, Encoding.UTF8, "text/yaml"),
                }));

            using var svc2 = new ModelCatalogService(
                cacheDirectory: tempDir,
                httpClientFactory: () => new HttpClient(futureAppHandler, disposeHandler: false),
                currentAppVersion: new Version(0, 2, 0, 0));

            var res2 = await svc2.RefreshAsync(force: true);
            Assert.False(res2.Success);
            Assert.Equal(embeddedVer, svc2.CurrentCatalog.CatalogVersion);
            Assert.Equal(CatalogLoadSource.EmbeddedSnapshot, svc2.CurrentSource);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task ResolutionPriority_UserOverrideBeatsApiBeatsCatalogBeatsInferenceBeatsFallback_AndNewModelsStayUnenabled()
    {
        var tempDir = CreateTempDir();
        try
        {
            var remoteYaml = BuildMinimalValidCatalogYaml(catalogVersion: "2026.12.21");
            using var handler = new MockHttpHandler((_, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(remoteYaml, Encoding.UTF8, "text/yaml"),
                }));

            using var svc = new ModelCatalogService(
                cacheDirectory: tempDir,
                httpClientFactory: () => new HttpClient(handler, disposeHandler: false),
                currentAppVersion: new Version(0, 2, 0, 0));
            await svc.RefreshAsync(force: true);

            var providerCfg = new ProviderConfig
            {
                ProviderId = "openai",
                DisplayName = "OpenAI",
                Protocol = ProviderProtocols.OpenAi,
                BaseUrl = "https://api.openai.com/v1",
                DefaultModel = "gpt-legacy",
                Models =
                [
                    // User overrides contextWindow and vision; API provides maxOutput; catalog provides pricing
                    new AiModelInfo
                    {
                        Id = "gpt-6.2-sol",
                        ContextWindowTokens = 777_000,
                        SupportsVision = false,
                        ApiContextWindowTokens = 900_000,
                        ApiMaxOutputTokens = 99_000,
                        Enabled = true,
                        OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                    },
                    new AiModelInfo
                    {
                        Id = "gpt-legacy",
                        Enabled = true,
                        OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                    },
                ],
            };

            // 1. UserOverride > RemoteApi > Catalog
            var sol = svc.ResolveModel(providerCfg, "gpt-6.2-sol");
            Assert.Equal(777_000, sol.ContextWindowTokens.Value);
            Assert.Equal(ModelValueSource.UserOverride, sol.ContextWindowTokens.Source);
            Assert.Equal(900_000, sol.SmartDefaultContextWindowTokens.Value);
            Assert.Equal(ModelValueSource.RemoteApi, sol.SmartDefaultContextWindowTokens.Source);

            Assert.Equal(99_000, sol.MaxOutputTokens.Value);
            Assert.Equal(ModelValueSource.RemoteApi, sol.MaxOutputTokens.Source);

            Assert.False(sol.SupportsVision.Value);
            Assert.Equal(ModelValueSource.UserOverride, sol.SupportsVision.Source);
            Assert.True(sol.SmartDefaultSupportsVision.Value);
            Assert.Equal(ModelValueSource.Catalog, sol.SmartDefaultSupportsVision.Source);

            Assert.NotNull(sol.Pricing.Value);
            Assert.Equal(2.0, sol.Pricing.Value!.InputPricePerMillionUsd);
            Assert.Equal(ModelValueSource.Catalog, sol.Pricing.Source);

            // 2. Catalog updates never alter user's DefaultModel; new catalog models show as unenabled + recommended
            var allResolved = svc.ResolveProviderModels(providerCfg);
            Assert.Equal("gpt-legacy", providerCfg.DefaultModel);
            var legacy = allResolved.Single(m => m.Id == "gpt-legacy");
            Assert.True(legacy.IsDefault);
            Assert.True(legacy.IsDeprecated);
            Assert.Contains("gpt-6.2-sol", legacy.DeprecatedNote);

            var newModel = allResolved.Single(m => m.Id == "gpt-6.4-preview");
            Assert.False(newModel.IsEnabled);
            Assert.True(newModel.IsRecommended);
            Assert.True(newModel.IsBuiltInCatalogModel);

            // 3. InferenceRule > GlobalFallback
            var inferredVl = svc.ResolveModel(providerCfg, "vendor/qwen-super-vl");
            Assert.Equal(256_000, inferredVl.ContextWindowTokens.Value);
            Assert.Equal(ModelValueSource.InferenceRule, inferredVl.ContextWindowTokens.Source);
            Assert.True(inferredVl.SupportsVision.Value);
            Assert.Equal(ModelValueSource.InferenceRule, inferredVl.SupportsVision.Source);

            var inferredReason = svc.ResolveModel(providerCfg, "myreason-alpha");
            Assert.Equal(512_000, inferredReason.ContextWindowTokens.Value);
            Assert.Equal(64_000, inferredReason.MaxOutputTokens.Value);
            Assert.True(inferredReason.SupportsReasoning.Value);
            Assert.False(inferredReason.SupportsTemperature.Value);
            Assert.Equal(ModelValueSource.InferenceRule, inferredReason.SupportsReasoning.Source);

            var fallbackModel = svc.ResolveModel(providerCfg, "totally-unknown-xyz-123");
            Assert.Equal(ModelCatalogService.GlobalFallbackContextWindow, fallbackModel.ContextWindowTokens.Value);
            Assert.Equal(ModelValueSource.GlobalFallback, fallbackModel.ContextWindowTokens.Source);
            Assert.False(fallbackModel.SupportsVision.Value);
            Assert.False(fallbackModel.SupportsReasoning.Value);
            Assert.True(fallbackModel.SupportsToolCalling.Value);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public void LegacySqlitePresetModelsAndV1ModelsJson_MigrateLosslesslyToOverrides()
    {
        var tempDir = CreateTempDir();
        var dbPath = Path.Combine(tempDir, "legacy.db");
        try
        {
            // Seed a legacy v1 SQLite database manually before SqliteChatRepository.Initialize()
            using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE ProviderConfigs (
                        ProviderId TEXT PRIMARY KEY,
                        DisplayName TEXT NOT NULL,
                        Enabled INTEGER NOT NULL DEFAULT 1,
                        BaseUrl TEXT NOT NULL,
                        DefaultModel TEXT NOT NULL,
                        PresetModelsJson TEXT NOT NULL,
                        ModelsJson TEXT NULL,
                        EncryptedApiKey TEXT NULL,
                        ApiKeyHint TEXT NULL,
                        UpdatedAtUtc INTEGER NOT NULL
                    );
                    INSERT INTO ProviderConfigs
                        (ProviderId, DisplayName, Enabled, BaseUrl, DefaultModel, PresetModelsJson, ModelsJson, UpdatedAtUtc)
                    VALUES
                        (
                            'openai',
                            'OpenAI / 兼容接口',
                            1,
                            'https://api.openai.com/v1',
                            'gpt-4.1-mini',
                            '["gpt-4.1-mini","legacy-only-preset","my-custom-finetune"]',
                            '[{"id":"gpt-4.1-mini","contextWindowTokens":1000000,"supportsVision":true,"supportsReasoning":false,"enabled":true},{"id":"my-custom-finetune","displayName":"My Finetune","contextWindowTokens":300000,"supportsVision":true,"supportsReasoning":false,"enabled":false,"inputPricePerMillionUsd":0.5,"outputPricePerMillionUsd":1.5}]',
                            1700000000000
                        );
                    """;
                cmd.ExecuteNonQuery();
            }

            using var repo = new SqliteChatRepository(dbPath);
            repo.Initialize();

            var cfg = repo.GetProviderConfig("openai");
            Assert.Equal("gpt-4.1-mini", cfg.DefaultModel); // DefaultModel never altered

            // Legacy-only preset from PresetModelsJson was migrated without loss
            var legacyPreset = cfg.Models.SingleOrDefault(m => m.Id == "legacy-only-preset");
            Assert.NotNull(legacyPreset);
            Assert.Equal(true, legacyPreset!.Enabled);
            Assert.True(legacyPreset.IsUserAdded);
            Assert.Equal(AiModelInfo.CurrentOverrideSchemaVersion, legacyPreset.OverrideSchemaVersion);

            // gpt-4.1-mini matched v1 baseline (1_000_000 / vision=true / reasoning=false) -> cleared to null so catalog smart default applies
            var mini = cfg.Models.Single(m => m.Id == "gpt-4.1-mini");
            Assert.Null(mini.ContextWindowTokens);
            Assert.Null(mini.SupportsVision);
            Assert.Null(mini.SupportsReasoning);
            Assert.Equal(true, mini.Enabled);
            Assert.False(mini.IsUserAdded);

            // User-customized my-custom-finetune (300K != 128K baseline, vision=true != false baseline, disabled, prices) preserved verbatim
            var custom = cfg.Models.Single(m => m.Id == "my-custom-finetune");
            Assert.Equal("My Finetune", custom.DisplayName);
            Assert.Equal(300_000, custom.ContextWindowTokens);
            Assert.Equal(true, custom.SupportsVision);
            Assert.Equal(false, custom.Enabled);
            Assert.Equal(0.5, custom.InputPricePerMillionUsd);
            Assert.Equal(1.5, custom.OutputPricePerMillionUsd);
            Assert.True(custom.IsUserAdded);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public void MaxOutputTokensEstimation_AndContextWindowTruncation_EnforceContextBudget()
    {
        var svc = ModelCatalogService.Default;

        // 1. EstimateDefaultMaxOutputTokens: min(ctx * 0.25, providerCap)
        var estSmall = svc.EstimateDefaultMaxOutputTokens(32_000, "openai");
        Assert.Equal(8_000, estSmall); // 32000 * 0.25 = 8000 < 128000 cap

        var estLarge = svc.EstimateDefaultMaxOutputTokens(1_000_000, "gemini");
        Assert.Equal(65_536, estLarge); // 250000 capped at Gemini's 65536 cap

        // 2. ClampMaxOutputTokens enforces estimatedInput + maxOutput <= contextWindow
        var clamped = svc.ClampMaxOutputTokens(desiredMaxOutputTokens: 64_000, estimatedInputTokens: 100_000, contextWindowTokens: 128_000);
        Assert.Equal(28_000, clamped);
        Assert.True(100_000 + clamped <= 128_000);

        // 3. ContextWindowBuilder truncates old messages by effective contextWindow and preserves system prompt + latest user message
        var providerCfg = new ProviderConfig
        {
            ProviderId = "openai",
            BaseUrl = "https://api.openai.com/v1",
            DefaultModel = "tiny-ctx-model",
            Models =
            [
                new AiModelInfo
                {
                    Id = "tiny-ctx-model",
                    ContextWindowTokens = 4_000,
                    MaxOutputTokens = 2_000,
                    Enabled = true,
                    OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                },
            ],
        };
        var resolved = svc.ResolveModel(providerCfg, "tiny-ctx-model");
        var session = new ChatSession
        {
            Id = "s1",
            ProviderId = "openai",
            Model = "tiny-ctx-model",
            SystemPrompt = "System rules.",
        };

        var messages = new List<ChatMessage>();
        for (var i = 1; i <= 10; i++)
        {
            messages.Add(new ChatMessage
            {
                Id = i * 2 - 1,
                SessionId = "s1",
                TurnIndex = i,
                Role = ChatMessageRole.User,
                Content = $"Turn {i} user content: " + new string('A', 900),
                Status = MessageStatus.Complete,
            });
            messages.Add(new ChatMessage
            {
                Id = i * 2,
                SessionId = "s1",
                TurnIndex = i,
                Role = ChatMessageRole.Assistant,
                Content = $"Turn {i} assistant content: " + new string('B', 900),
                Status = MessageStatus.Complete,
            });
        }

        messages.Add(new ChatMessage
        {
            Id = 999,
            SessionId = "s1",
            TurnIndex = 11,
            Role = ChatMessageRole.User,
            Content = "Latest critical question",
            Status = MessageStatus.Complete,
        });

        var built = ContextWindowBuilder.BuildRequest(
            session,
            messages,
            GlobalChatSettings.Default,
            resolvedModel: resolved);

        Assert.True(built.Stats.TruncatedMessageCount > 0);
        Assert.Equal("Latest critical question", built.Request.Messages[^1].Content);
        Assert.Equal("System rules.", built.Request.SystemPrompt);
        Assert.NotNull(built.Request.MaxOutputTokens);
        Assert.True(built.Stats.EstimatedTokens + built.Request.MaxOutputTokens!.Value <= 4_000);
    }

    [Fact]
    public async Task Providers_MapReasoningEffortMaxOutputAndTemperatureCorrectly()
    {
        // 1. OpenAI Chat Completions (GPT-6.2 Sol: reasoning_effort + max_completion_tokens, NO temperature)
        string? captured = null;
        using var openaiHandler = new MockHttpHandler(async (req, ct) =>
        {
            captured = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream"),
            };
        });
        var openaiProvider = new OpenAiCompatibleProvider(_ => new HttpClient(openaiHandler, disposeHandler: false));
        var openaiCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var openaiReq = new AiChatRequest(
            Model: "gpt-6.2-sol",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: null,
            MaxOutputTokens: 32_000,
            ReasoningEffort: "high",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.OpenAiEffort,
            SupportsTemperature: false);

        await foreach (var _ in openaiProvider.StreamChatAsync(openaiReq, openaiCfg, "sk-test", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        Assert.NotNull(captured);
        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.Equal("high", doc.RootElement.GetProperty("reasoning_effort").GetString());
            Assert.Equal(32_000, doc.RootElement.GetProperty("max_completion_tokens").GetInt32());
            Assert.False(doc.RootElement.TryGetProperty("temperature", out _));
            Assert.False(doc.RootElement.TryGetProperty("max_tokens", out _));
        }

        // 2. Anthropic Adaptive (Claude Sonnet 5.5: thinking.type=adaptive + output_config.effort, dynamic max_tokens != 8192, NO temperature)
        captured = null;
        using var antHandler = new MockHttpHandler(async (req, ct) =>
        {
            captured = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"ok\"}}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        });
        var antProvider = new AnthropicProvider(_ => new HttpClient(antHandler, disposeHandler: false));
        var antCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic);
        var antAdaptiveReq = new AiChatRequest(
            Model: "claude-sonnet-5-5",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: null,
            MaxOutputTokens: 64_000,
            ReasoningEffort: "xhigh",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.AnthropicAdaptive,
            SupportsTemperature: false);

        await foreach (var _ in antProvider.StreamChatAsync(antAdaptiveReq, antCfg, "sk-ant", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.Equal(64_000, doc.RootElement.GetProperty("max_tokens").GetInt32());
            Assert.Equal("adaptive", doc.RootElement.GetProperty("thinking").GetProperty("type").GetString());
            Assert.Equal("xhigh", doc.RootElement.GetProperty("output_config").GetProperty("effort").GetString());
            Assert.False(doc.RootElement.TryGetProperty("temperature", out _));
        }

        // 3. Anthropic Legacy Budget (Claude 3.7: thinking.type=enabled + budget_tokens < max_tokens, NO temperature)
        captured = null;
        var antBudgetReq = new AiChatRequest(
            Model: "claude-3-7-sonnet-latest",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: 0.7,
            MaxOutputTokens: 16_000,
            ReasoningEffort: "medium",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.AnthropicBudget,
            SupportsTemperature: true);

        await foreach (var _ in antProvider.StreamChatAsync(antBudgetReq, antCfg, "sk-ant", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.Equal(16_000, doc.RootElement.GetProperty("max_tokens").GetInt32());
            Assert.Equal("enabled", doc.RootElement.GetProperty("thinking").GetProperty("type").GetString());
            var budget = doc.RootElement.GetProperty("thinking").GetProperty("budget_tokens").GetInt32();
            Assert.InRange(budget, 1024, 15_999);
            Assert.False(doc.RootElement.TryGetProperty("temperature", out _));
        }

        // 4. Gemini 4 (thinkingLevel + includeThoughts + maxOutputTokens)
        captured = null;
        using var gemHandler = new MockHttpHandler(async (req, ct) =>
        {
            captured = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"ok\"}]}}]}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        });
        var gemProvider = new GeminiProvider(_ => new HttpClient(gemHandler, disposeHandler: false));
        var gemCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        var gemReq = new AiChatRequest(
            Model: "gemini-4-hydrogen",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: 0.8,
            MaxOutputTokens: 32_768,
            ReasoningEffort: "xhigh",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.GeminiThinkingLevel,
            SupportsTemperature: true);

        await foreach (var _ in gemProvider.StreamChatAsync(gemReq, gemCfg, "gem-key", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            var genCfg = doc.RootElement.GetProperty("generationConfig");
            Assert.Equal(32_768, genCfg.GetProperty("maxOutputTokens").GetInt32());
            Assert.Equal("XHIGH", genCfg.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
            Assert.True(genCfg.GetProperty("thinkingConfig").GetProperty("includeThoughts").GetBoolean());
        }

        // 5. OpenAI Responses API (/responses: reasoning.effort + max_output_tokens)
        captured = null;
        var responsesCfg = new ProviderConfig
        {
            ProviderId = "openai",
            DisplayName = "OpenAI Responses",
            BaseUrl = "https://api.openai.com/v1/responses",
            DefaultModel = "gpt-6.2-sol",
        };
        using var respHandler = new MockHttpHandler(async (req, ct) =>
        {
            captured = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("event: response.output_text.delta\ndata: {\"delta\":\"ok\"}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        });
        var respProvider = new OpenAiCompatibleProvider(_ => new HttpClient(respHandler, disposeHandler: false));
        await foreach (var _ in respProvider.StreamChatAsync(openaiReq, responsesCfg, "sk-test", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.Equal("high", doc.RootElement.GetProperty("reasoning").GetProperty("effort").GetString());
            Assert.Equal(32_000, doc.RootElement.GetProperty("max_output_tokens").GetInt32());
            Assert.False(doc.RootElement.TryGetProperty("temperature", out _));
        }

        // 6. DeepSeek Thinking (thinking.type=enabled + reasoning_effort=low; off -> disabled)
        captured = null;
        var dsProvider = new DeepSeekProvider(_ => new HttpClient(openaiHandler, disposeHandler: false));
        var dsCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        var dsReq = new AiChatRequest(
            Model: "deepseek-flash",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: 0.7,
            MaxOutputTokens: 16_000,
            ReasoningEffort: "low",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.DeepSeekThinking,
            SupportsTemperature: true);
        await foreach (var _ in dsProvider.StreamChatAsync(dsReq, dsCfg, "ds-key", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.Equal("enabled", doc.RootElement.GetProperty("thinking").GetProperty("type").GetString());
            Assert.Equal("low", doc.RootElement.GetProperty("reasoning_effort").GetString());
            Assert.Equal(16_000, doc.RootElement.GetProperty("max_tokens").GetInt32());
        }

        // 7. Zhipu GLM-5.4 (thinking.type=enabled + reasoning_effort=max)
        captured = null;
        var glmProvider = new ZhipuGlmProvider(_ => new HttpClient(openaiHandler, disposeHandler: false));
        var glmCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Zhipu);
        var glmReq = new AiChatRequest(
            Model: "glm-5.4",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: 1.0,
            MaxOutputTokens: 32_000,
            ReasoningEffort: "max",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.ZhipuThinking,
            SupportsTemperature: true);
        await foreach (var _ in glmProvider.StreamChatAsync(glmReq, glmCfg, "glm-key", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.Equal("enabled", doc.RootElement.GetProperty("thinking").GetProperty("type").GetString());
            Assert.Equal("max", doc.RootElement.GetProperty("reasoning_effort").GetString());
            Assert.Equal(32_000, doc.RootElement.GetProperty("max_tokens").GetInt32());
        }

        // 8. Non-reasoning model sends ZERO reasoning fields
        captured = null;
        var plainReq = new AiChatRequest(
            Model: "gpt-4.1-mini",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: 0.5,
            MaxOutputTokens: 8_192,
            ReasoningEffort: null,
            IsReasoningEffortExplicit: false,
            ReasoningStrategy: ReasoningMappingStrategy.None,
            SupportsTemperature: true);

        await foreach (var _ in openaiProvider.StreamChatAsync(plainReq, openaiCfg, "sk-test", GlobalChatSettings.Default, CancellationToken.None))
        {
        }

        using (var doc = JsonDocument.Parse(captured!))
        {
            Assert.False(doc.RootElement.TryGetProperty("reasoning_effort", out _));
            Assert.False(doc.RootElement.TryGetProperty("thinking", out _));
            Assert.Equal(8_192, doc.RootElement.GetProperty("max_tokens").GetInt32());
            Assert.Equal(0.5, doc.RootElement.GetProperty("temperature").GetDouble(), precision: 2);
        }
    }

    [Fact]
    public void QuickPromptParser_ModelShortcutsExcludeDisabledModels()
    {
        var provider = new ProviderConfig
        {
            ProviderId = "openai",
            DisplayName = "OpenAI",
            Enabled = true,
            DefaultModel = "gpt-6.2-sol",
            Models =
            [
                new AiModelInfo { Id = "gpt-6.2-sol", Enabled = true, OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion },
                new AiModelInfo { Id = "gpt-4o-mini", Enabled = false, OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion },
            ],
        };

        var shortcuts = QuickPromptParser.BuildModelShortcuts([provider]);
        Assert.Contains(shortcuts, s => s.ModelId == "gpt-6.2-sol");
        Assert.DoesNotContain(shortcuts, s => s.ModelId == "gpt-4o-mini");

        var parsedEnabled = QuickPromptParser.Parse("@gpt-6.2-sol hello world", templates: null, providers: [provider]);
        Assert.Equal("openai", parsedEnabled.ProviderIdOverride);
        Assert.Equal("gpt-6.2-sol", parsedEnabled.ModelIdOverride);
        Assert.Equal("hello world", parsedEnabled.CleanPrompt);

        var parsedDisabled = QuickPromptParser.Parse("@gpt-4o-mini hello world", templates: null, providers: [provider]);
        Assert.Null(parsedDisabled.ModelIdOverride);
    }
}
