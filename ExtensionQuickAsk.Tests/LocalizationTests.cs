using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class LocalizationTests
{
    private static readonly Regex CjkRegex = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    private static void AssertNoCjk(string? text, string context)
    {
        Assert.False(
            !string.IsNullOrEmpty(text) && CjkRegex.IsMatch(text),
            $"Expected zero CJK characters in en-US output for [{context}], but got: {text}");
    }

    private static void AssertHasCjk(string? text, string context)
    {
        Assert.True(
            !string.IsNullOrEmpty(text) && CjkRegex.IsMatch(text),
            $"Expected CJK characters in zh-CN output for [{context}], but got: {text}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ExtensionQuickAsk.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate ExtensionQuickAsk.sln from test base directory.");
    }

    [Theory]
    [InlineData(null, AppLanguagePreference.Auto)]
    [InlineData("", AppLanguagePreference.Auto)]
    [InlineData("auto", AppLanguagePreference.Auto)]
    [InlineData("SYSTEM", AppLanguagePreference.Auto)]
    [InlineData("zh", AppLanguagePreference.ZhCn)]
    [InlineData("zh-CN", AppLanguagePreference.ZhCn)]
    [InlineData("zh_TW", AppLanguagePreference.ZhCn)]
    [InlineData("zh-Hans", AppLanguagePreference.ZhCn)]
    [InlineData("en", AppLanguagePreference.EnUs)]
    [InlineData("en-US", AppLanguagePreference.EnUs)]
    [InlineData("en-GB", AppLanguagePreference.EnUs)]
    [InlineData("ja-JP", AppLanguagePreference.Auto)]
    public void ParsePreference_NormalizesBcp47AndAliases(string? raw, AppLanguagePreference expected)
    {
        Assert.Equal(expected, AppLanguageMetadata.ParsePreference(raw));
    }

    [Theory]
    [InlineData(AppLanguagePreference.Auto, "zh-CN", AppLanguage.ZhCn)]
    [InlineData(AppLanguagePreference.Auto, "zh-TW", AppLanguage.ZhCn)]
    [InlineData(AppLanguagePreference.Auto, "zh-HK", AppLanguage.ZhCn)]
    [InlineData(AppLanguagePreference.Auto, "zh-Hans", AppLanguage.ZhCn)]
    [InlineData(AppLanguagePreference.Auto, "en-US", AppLanguage.EnUs)]
    [InlineData(AppLanguagePreference.Auto, "en-GB", AppLanguage.EnUs)]
    [InlineData(AppLanguagePreference.Auto, "ja-JP", AppLanguage.EnUs)]
    [InlineData(AppLanguagePreference.Auto, "de-DE", AppLanguage.EnUs)]
    [InlineData(AppLanguagePreference.ZhCn, "en-US", AppLanguage.ZhCn)]
    [InlineData(AppLanguagePreference.EnUs, "zh-CN", AppLanguage.EnUs)]
    public void ResolveLanguage_MapsAutoAndExplicitPreferencesAccurately(
        AppLanguagePreference preference,
        string osCultureName,
        AppLanguage expected)
    {
        var culture = CultureInfo.GetCultureInfo(osCultureName);
        Assert.Equal(expected, AppLocalization.ResolveLanguage(preference, culture));
    }

    [Fact]
    public async Task BeginScope_IsolatesParallelAsyncTasksAndNestedScopes()
    {
        var zhTask = Task.Run(async () =>
        {
            using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
            await Task.Delay(15);
            Assert.Equal(AppLanguage.ZhCn, AppLocalization.CurrentLanguage);
            Assert.True(AppLocalization.IsZh);
            Assert.Equal("zh-CN", AppLocalization.CurrentLanguageTag);

            using (AppLocalization.BeginScope(AppLanguage.EnUs))
            {
                await Task.Delay(5);
                Assert.Equal(AppLanguage.EnUs, AppLocalization.CurrentLanguage);
            }

            Assert.Equal(AppLanguage.ZhCn, AppLocalization.CurrentLanguage);
        });

        var enTask = Task.Run(async () =>
        {
            using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);
            await Task.Delay(15);
            Assert.Equal(AppLanguage.EnUs, AppLocalization.CurrentLanguage);
            Assert.True(AppLocalization.IsEn);
            Assert.Equal("en-US", AppLocalization.CurrentLanguageTag);
        });

        await Task.WhenAll(zhTask, enTask);
    }

    [Fact]
    public void BuiltInTemplates_AndProviders_ProjectDynamicallyWhilePreservingUserEdits()
    {
        // 1. PromptTemplate built-in projection
        PromptTemplate unmodifiedTr;
        using (AppLocalization.BeginScope(AppLanguage.ZhCn))
        {
            unmodifiedTr = PromptTemplate.CreateBuiltInDefaults().Single(t => t.Id == "builtin.tr");
            AssertHasCjk(unmodifiedTr.Title, "zh-CN /tr title");
            AssertHasCjk(unmodifiedTr.SystemPrompt, "zh-CN /tr prompt");
        }

        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            var projected = PromptTemplate.ProjectLocalizedBuiltIn(unmodifiedTr);
            AssertNoCjk(projected.Title, "en-US projected /tr title");
            AssertNoCjk(projected.Subtitle, "en-US projected /tr subtitle");
            AssertNoCjk(projected.SystemPrompt, "en-US projected /tr prompt");
        }

        // User-edited title must be preserved while unmodified subtitle/prompt still localize
        PromptTemplate editedFix;
        using (AppLocalization.BeginScope(AppLanguage.ZhCn))
        {
            editedFix = PromptTemplate.CreateBuiltInDefaults().Single(t => t.Id == "builtin.fix");
            editedFix.Title = "My Custom Fix Title";
        }

        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            PromptTemplate.ProjectLocalizedBuiltIn(editedFix);
            Assert.Equal("My Custom Fix Title", editedFix.Title);
            AssertNoCjk(editedFix.Subtitle, "en-US unmodified subtitle");
            AssertNoCjk(editedFix.SystemPrompt, "en-US unmodified system prompt");
        }

        // 2. Default system prompt recognition
        Assert.True(GlobalChatSettings.IsBuiltInDefaultSystemPrompt(CoreStrings.DefaultSystemPromptZh));
        Assert.True(GlobalChatSettings.IsBuiltInDefaultSystemPrompt(CoreStrings.DefaultSystemPromptEn));
        Assert.False(GlobalChatSettings.IsBuiltInDefaultSystemPrompt("Always respond like a pirate."));

        // 3. Built-in provider display name projection preserves custom names
        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            Assert.Equal(CoreStrings.OpenAiDisplayNameEn, CoreStrings.ResolveLocalizedProviderDisplayName(AiProviderMetadata.OpenAiId, CoreStrings.OpenAiDisplayNameZh));
            Assert.Equal(CoreStrings.ZhipuDisplayNameEn, CoreStrings.ResolveLocalizedProviderDisplayName(AiProviderMetadata.ZhipuId, CoreStrings.ZhipuDisplayNameZh));
            Assert.Equal("Corporate OpenAI Gateway", CoreStrings.ResolveLocalizedProviderDisplayName(AiProviderMetadata.OpenAiId, "Corporate OpenAI Gateway"));
        }

        // 4. Repository live projection across locales without mutating persisted custom values
        var dbPath = Path.Combine(Path.GetTempPath(), $"quickask_i18n_{Guid.NewGuid():N}.db");
        try
        {
            using var repo = new SqliteChatRepository(dbPath);
            using (AppLocalization.BeginScope(AppLanguage.ZhCn))
            {
                repo.Initialize();
            }

            using (AppLocalization.BeginScope(AppLanguage.EnUs))
            {
                var templatesEn = repo.GetAllPromptTemplates();
                Assert.Equal(6, templatesEn.Count);
                foreach (var tmpl in templatesEn)
                {
                    AssertNoCjk(tmpl.Title, $"DB template {tmpl.Command} title");
                    AssertNoCjk(tmpl.Subtitle, $"DB template {tmpl.Command} subtitle");
                    AssertNoCjk(tmpl.SystemPrompt, $"DB template {tmpl.Command} prompt");
                }

                var providersEn = repo.GetAllProviderConfigs();
                foreach (var p in providersEn)
                {
                    AssertNoCjk(p.DisplayName, $"DB provider {p.ProviderId} displayName");
                }
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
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
    public void CoreCatalogErrorsToolsAndPrompts_HaveZeroCjkInEnglish_AndProperChineseInZhCn()
    {
        var catalog = new ModelCatalogService();

        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            // System prompts
            AssertNoCjk(GlobalChatSettings.GetDefaultSystemPrompt(), "DefaultSystemPrompt");
            AssertNoCjk(MarkdownImageProcessor.ImageOutputSystemHint, "ImageOutputSystemHint");
            AssertNoCjk(TodoAiToolExecutor.BuildToolSystemHint(), "TodoAiToolExecutor.BuildToolSystemHint");
            AssertNoCjk(WebSearchAiToolExecutor.BuildToolSystemHint(), "WebSearchAiToolExecutor.BuildToolSystemHint");
            AssertNoCjk(CoreStrings.ToolRoundLimitFinalSystemHint, "ToolRoundLimitFinalSystemHint");
            AssertNoCjk(CoreStrings.ToolRoundLimitToolResultNotice(5), "ToolRoundLimitToolResultNotice");
            AssertNoCjk(CoreStrings.ToolSynthesisRecoveryUserSuffix("sample"), "ToolSynthesisRecoveryUserSuffix");
            AssertNoCjk(CoreStrings.ToolSynthesisDossierCallHeader(1, "web_search", "{}"), "ToolSynthesisDossierCallHeader");
            AssertNoCjk(CoreStrings.ToolSynthesisDossierTruncated, "ToolSynthesisDossierTruncated");

            // Custom presets & protocols
            foreach (var preset in catalog.GetCustomPresets())
            {
                AssertNoCjk(preset.DisplayName, $"Preset {preset.PresetId} DisplayName");
                AssertNoCjk(preset.Subtitle, $"Preset {preset.PresetId} Subtitle");
            }

            foreach (var fmt in ProviderProtocols.AllFormats)
            {
                AssertNoCjk(fmt.Title, $"Protocol {fmt.Value}");
            }

            // AI Tool descriptors, definitions, summaries & web engines
            var global = GlobalChatSettings.Default;
            foreach (var tool in AiToolRegistry.AllTools)
            {
                AssertNoCjk(tool.DisplayName, $"Tool {tool.ToolId} DisplayName");
                AssertNoCjk(tool.ShortName, $"Tool {tool.ToolId} ShortName");
                AssertNoCjk(tool.GroupDisplayName, $"Tool {tool.ToolId} GroupDisplayName");
                AssertNoCjk(tool.Subtitle, $"Tool {tool.ToolId} Subtitle");
                AssertNoCjk(tool.Description, $"Tool {tool.ToolId} Description");
                AssertNoCjk(tool.Definition.Description, $"Tool {tool.ToolId} Schema Description");
                AssertNoCjk(tool.Definition.ParametersJsonSchema, $"Tool {tool.ToolId} Schema Params");
                AssertNoCjk(AiToolRegistry.FormatConfigSummary(tool, AiToolRegistry.CreateDefaultConfig(tool.ToolId), global), $"Tool {tool.ToolId} ConfigSummary");
            }

            foreach (var eng in WebSearchEngineMetadata.AllEngines)
            {
                AssertNoCjk(eng.DisplayName, $"Engine {eng.EngineId} DisplayName");
                AssertNoCjk(eng.ShortName, $"Engine {eng.EngineId} ShortName");
                AssertNoCjk(eng.Subtitle, $"Engine {eng.EngineId} Subtitle");
                AssertNoCjk(eng.Description, $"Engine {eng.EngineId} Description");
            }

            // Representative HTTP & network errors
            foreach (var code in new[] { 400, 401, 403, 404, 429, 500, 502 })
            {
                AssertNoCjk(CoreStrings.ProviderHttpStatusError(code, "OpenAI", "gpt-4.1", "invalid"), $"HTTP {code}");
            }

            AssertNoCjk(CoreStrings.ProviderConnectionTimeout(5.2, "Direct", "https://api.openai.com/v1/chat/completions"), "Timeout");
            AssertNoCjk(CoreStrings.ProviderStreamIdleTimeout(60), "IdleTimeout");
            AssertNoCjk(CoreStrings.ProviderMissingApiKey("OpenAI"), "MissingApiKey");
            AssertNoCjk(CoreStrings.SsrfPrivateNetwork, "SsrfPrivateNetwork");
            AssertNoCjk(CoreStrings.SsrfRedirectPrivateBlocked, "SsrfRedirectPrivateBlocked");

            // QuickPromptParser built-in /web preset title
            var webParsed = QuickPromptParser.Parse("/web .NET 10 release notes");
            Assert.True(webParsed.ForceWebSearch);
            AssertNoCjk(webParsed.PresetTitle, "/web PresetTitle");

            // TodoQuickInputParser English tokens & display labels
            var parsedTodo = TodoQuickInputParser.Parse("Ship v0.5 release !high #release @tomorrow 14:30", new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
            Assert.Equal("Ship v0.5 release", parsedTodo.Title);
            Assert.Equal(TodoPriority.High, parsedTodo.Priority);
            Assert.Equal("release", parsedTodo.Category);
            Assert.NotNull(parsedTodo.DueAtUtc);
            AssertNoCjk(TodoMetadata.GetPriorityDisplayName(TodoPriority.Urgent), "Priority Urgent");
            AssertNoCjk(TodoMetadata.GetStatusDisplayName(TodoStatus.InProgress), "Status InProgress");
        }

        using (AppLocalization.BeginScope(AppLanguage.ZhCn))
        {
            AssertHasCjk(GlobalChatSettings.GetDefaultSystemPrompt(), "zh-CN DefaultSystemPrompt");
            AssertHasCjk(CoreStrings.ProviderHttpStatusError(401, "OpenAI", "gpt-4.1", null), "zh-CN HTTP 401");
            AssertHasCjk(QuickPromptParser.Parse("/web 测试").PresetTitle, "zh-CN /web PresetTitle");
        }
    }

    [Fact]
    public void MarkdownCardsChartsAndImagePlaceholders_LocalizeCleanlyAndPartitionCacheKeysByLanguage()
    {
        var session = new ChatSession
        {
            Id = "s_i18n",
            Title = "Architecture Review",
            ProviderId = AiProviderMetadata.DeepSeekId,
            Model = "deepseek-reasoner",
            TurnCount = 1,
            MessageCount = 2,
            Status = SessionRunStatus.Completed,
        };
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s_i18n", TurnIndex = 1, Role = ChatMessageRole.ContextSummary, Content = "Agreed on SQLite WAL." },
            new() { Id = 2, SessionId = "s_i18n", TurnIndex = 2, Role = ChatMessageRole.User, Content = "Explain red-black trees." },
            new()
            {
                Id = 3,
                SessionId = "s_i18n",
                TurnIndex = 2,
                Role = ChatMessageRole.Assistant,
                Model = "deepseek-reasoner",
                ReasoningContent = "Checking invariants...",
                Content = "A red-black tree is a balanced BST.",
                Status = MessageStatus.Complete,
                ElapsedMs = 1500,
                InputTokens = 500,
                OutputTokens = 100,
            },
        };
        var stats = new ContextWindowStats(1, 10, 2, 500, 100);

        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            var md = MarkdownConversationFormatter.FormatConversation(session, messages, null, stats, 8, options: ConversationFormatOptions.CleanCanvas);
            AssertNoCjk(md, "en-US FormatConversation");
            Assert.Contains("Context Summary", md, StringComparison.Ordinal);

            var codeCard = CodeBlockCardBuilder.Build("{\n  \"ok\": true\n}", null, 3);
            AssertNoCjk(codeCard.TemplateJson, "en-US CodeBlockCard TemplateJson");
            AssertNoCjk(codeCard.DataJson, "en-US CodeBlockCard DataJson");
            Assert.Contains("(Auto)", codeCard.DataJson, StringComparison.Ordinal);

            var img = new ExtractedMarkdownImage(
                Index: 1,
                AltText: "Diagram",
                OriginalSource: "https://example.com/a.png",
                NormalizedMarkdownUri: "https://example.com/a.png",
                LocalFilePath: null,
                CleanRemoteUrl: "https://example.com/a.png",
                SourceKind: MarkdownImageSourceKind.RemoteHttp,
                LoadState: RemoteImageLoadState.Loading);
            var imgCard = ImageActionCardBuilder.Build(img);
            AssertNoCjk(imgCard.Caption, "en-US ImageActionCard Caption");
            AssertNoCjk(imgCard.TemplateJson, "en-US ImageActionCard TemplateJson");

            AssertNoCjk(TokenUsageReportFormatter.FormatLocalizedTokens(127_000), "en-US FormatLocalizedTokens");
            AssertNoCjk(TokenUsageReportFormatter.FormatLocalizedDuration(3_720_000), "en-US FormatLocalizedDuration");
            AssertNoCjk(TokenUsageDashboardCardBuilder.BuildEmptyStateCardJson(), "en-US EmptyStateCard");
        }

        // Verify disk cache separation for TokenUsageChartRenderer & RemoteImageCacheService placeholders
        var chartCacheDir = Path.Combine(Path.GetTempPath(), $"quickask_chart_i18n_{Guid.NewGuid():N}");
        var imgCacheDir = Path.Combine(Path.GetTempPath(), $"quickask_img_i18n_{Guid.NewGuid():N}");
        try
        {
            var chartRenderer = new TokenUsageChartRenderer(chartCacheDir, isDarkThemeDetector: () => true);
            var slices = new List<(string Label, long Value)> { ("OpenAI", 1000) };

            string zhChartPath;
            using (AppLocalization.BeginScope(AppLanguage.ZhCn))
            {
                var optZh = TokenUsageChartFactory.CreateDistributionDonutOption("分布", slices, 1000, true);
                zhChartPath = chartRenderer.RenderOrGetCached("lang_split_test", optZh, 600).ImageFilePath!;
            }

            string enChartPath;
            using (AppLocalization.BeginScope(AppLanguage.EnUs))
            {
                var optEn = TokenUsageChartFactory.CreateDistributionDonutOption("Breakdown", slices, 1000, true);
                enChartPath = chartRenderer.RenderOrGetCached("lang_split_test", optEn, 600).ImageFilePath!;
            }

            Assert.True(File.Exists(zhChartPath));
            Assert.True(File.Exists(enChartPath));
            Assert.NotEqual(zhChartPath, enChartPath);

            using var imgCache = new RemoteImageCacheService(imgCacheDir, isRemoteLoadingEnabled: () => false);
            string zhPlaceholder;
            using (AppLocalization.BeginScope(AppLanguage.ZhCn))
            {
                zhPlaceholder = imgCache.ResolveOrQueue(new RemoteImageRequest("https://example.com/demo.png", "Demo", null, null, false)).PlaceholderFilePath!;
            }

            string enPlaceholder;
            using (AppLocalization.BeginScope(AppLanguage.EnUs))
            {
                enPlaceholder = imgCache.ResolveOrQueue(new RemoteImageRequest("https://example.com/demo.png", "Demo", null, null, false)).PlaceholderFilePath!;
            }

            Assert.True(File.Exists(zhPlaceholder));
            Assert.True(File.Exists(enPlaceholder));
            Assert.NotEqual(zhPlaceholder, enPlaceholder);
        }
        finally
        {
            foreach (var dir in new[] { chartCacheDir, imgCacheDir })
            {
                if (Directory.Exists(dir))
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    [Fact]
    public void MsixManifestAndReswResources_AreConsistentAndNeverUseResourceLoaderGetForCurrentView()
    {
        var root = FindRepoRoot();
        var appDir = Path.Combine(root, "ExtensionQuickAsk");

        var enReswPath = Path.Combine(appDir, "Strings", "en-us", "Resources.resw");
        var zhReswPath = Path.Combine(appDir, "Strings", "zh-cn", "Resources.resw");
        var manifestPath = Path.Combine(appDir, "Package.appxmanifest");
        var csprojPath = Path.Combine(appDir, "ExtensionQuickAsk.csproj");

        Assert.True(File.Exists(enReswPath), $"Missing {enReswPath}");
        Assert.True(File.Exists(zhReswPath), $"Missing {zhReswPath}");
        Assert.True(File.Exists(manifestPath), $"Missing {manifestPath}");

        static Dictionary<string, string> ReadResw(string path)
        {
            var doc = XDocument.Load(path);
            return doc.Descendants("data")
                .Where(e => e.Attribute("name") is not null)
                .ToDictionary(
                    e => e.Attribute("name")!.Value,
                    e => e.Element("value")?.Value ?? string.Empty,
                    StringComparer.Ordinal);
        }

        var enEntries = ReadResw(enReswPath);
        var zhEntries = ReadResw(zhReswPath);

        Assert.Equal(enEntries.Keys.OrderBy(k => k), zhEntries.Keys.OrderBy(k => k));
        Assert.True(enEntries.ContainsKey("AppDescription"));
        Assert.True(enEntries.ContainsKey("AppExtensionDescription"));
        Assert.False(string.IsNullOrWhiteSpace(enEntries["AppDescription"]));
        Assert.False(string.IsNullOrWhiteSpace(enEntries["AppExtensionDescription"]));
        AssertNoCjk(enEntries["AppDescription"], "en-us Resources.resw AppDescription");
        AssertNoCjk(enEntries["AppExtensionDescription"], "en-us Resources.resw AppExtensionDescription");
        AssertHasCjk(zhEntries["AppDescription"], "zh-cn Resources.resw AppDescription");
        AssertHasCjk(zhEntries["AppExtensionDescription"], "zh-cn Resources.resw AppExtensionDescription");

        var manifestDoc = XDocument.Load(manifestPath);
        var resources = manifestDoc.Descendants()
            .Where(e => e.Name.LocalName == "Resource")
            .Select(e => e.Attribute("Language")?.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .ToList();
        Assert.True(resources.Count >= 2, "Package.appxmanifest must declare at least en-us and zh-cn.");
        Assert.Equal("en-us", resources[0], ignoreCase: true);
        Assert.Contains("zh-cn", resources, StringComparer.OrdinalIgnoreCase);

        var manifestRaw = File.ReadAllText(manifestPath);
        Assert.Contains("ms-resource:AppDescription", manifestRaw, StringComparison.Ordinal);
        Assert.Contains("ms-resource:AppExtensionDescription", manifestRaw, StringComparison.Ordinal);

        var csprojRaw = File.ReadAllText(csprojPath);
        Assert.Contains("<DefaultLanguage>en-US</DefaultLanguage>", csprojRaw, StringComparison.Ordinal);

        // Guardrail: never call WinRT ResourceLoader.GetForCurrentView (crashes on out-of-proc COM MTA threads)
        foreach (var projectFolder in new[] { "ExtensionQuickAsk", "ExtensionQuickAsk.Core" })
        {
            foreach (var file in EnumerateSourceFiles(Path.Combine(root, projectFolder)))
            {
                var content = StripComments(File.ReadAllText(file));
                Assert.DoesNotContain("GetForCurrentView", content, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void SourceCodeRegressionGuard_NoUnintendedHardcodedCjkOutsideLocalizationFolders()
    {
        var root = FindRepoRoot();

        // Tightly scoped allowlist: ONLY bilingual user-input / search / brand keyword matchers and legacy FormatChinese* APIs
        var allowedRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"ExtensionQuickAsk\Pages\ProviderModelsPage.cs",
            @"ExtensionQuickAsk\Pages\ToolsListPage.cs",
            @"ExtensionQuickAsk.Core\Models\TodoItem.cs",
            @"ExtensionQuickAsk.Core\Models\UserMemory.cs",
            @"ExtensionQuickAsk.Core\Services\MarkdownConversationFormatter.cs",
            @"ExtensionQuickAsk.Core\Services\MarkdownImageProcessor.cs",
            @"ExtensionQuickAsk.Core\Services\MemoryRetrievalService.cs",
            @"ExtensionQuickAsk.Core\Services\ModelBrandResolver.cs",
            @"ExtensionQuickAsk.Core\Services\QueryIntentClassifier.cs",
            @"ExtensionQuickAsk.Core\Services\TodoAiToolExecutor.cs",
            @"ExtensionQuickAsk.Core\Services\TodoQuickInputParser.cs",
            @"ExtensionQuickAsk.Core\Services\TokenUsageReportFormatter.cs",
        };

        var violations = new List<string>();
        foreach (var projectFolder in new[] { "ExtensionQuickAsk", "ExtensionQuickAsk.Core" })
        {
            foreach (var file in EnumerateSourceFiles(Path.Combine(root, projectFolder)))
            {
                var rel = Path.GetRelativePath(root, file);
                if (rel.Contains(@"\Localization\", StringComparison.OrdinalIgnoreCase) ||
                    allowedRelativePaths.Contains(rel))
                {
                    continue;
                }

                var codeOnly = StripComments(File.ReadAllText(file));
                var lines = codeOnly.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (CjkRegex.IsMatch(lines[i]))
                    {
                        violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                    }
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Found unexpected hardcoded CJK string literals outside Localization/:\n" + string.Join("\n", violations));
    }

    private static IEnumerable<string> EnumerateSourceFiles(string projectDir)
    {
        foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) ||
                file.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            yield return file;
        }
    }

    private static string StripComments(string source)
    {
        var withoutBlock = Regex.Replace(source, @"/\*[\s\S]*?\*/", string.Empty);
        return Regex.Replace(withoutBlock, @"^\s*//.*$", string.Empty, RegexOptions.Multiline);
    }
}

[CollectionDefinition("AppLocalizationGlobal", DisableParallelization = true)]
public sealed class AppLocalizationGlobalDefinition
{
}

[Collection("AppLocalizationGlobal")]
public sealed class AppLocalizationEventTests
{
    [Fact]
    public void SetPreference_FiresLanguageChangedOnlyWhenEffectiveLanguageChanges()
    {
        var originalPref = AppLocalization.Preference;
        var events = new List<AppLanguage>();
        void Handler(AppLanguage lang) => events.Add(lang);

        AppLocalization.LanguageChanged += Handler;
        try
        {
            AppLocalization.SetPreference(AppLanguagePreference.ZhCn, notifyListeners: false);
            events.Clear();

            // Same language -> no event
            Assert.False(AppLocalization.SetPreference(AppLanguagePreference.ZhCn));
            Assert.Empty(events);

            // Switch to English -> fires once
            Assert.True(AppLocalization.SetPreference(AppLanguagePreference.EnUs));
            Assert.Single(events);
            Assert.Equal(AppLanguage.EnUs, events[0]);

            // Switch back to Chinese -> fires once
            Assert.True(AppLocalization.SetPreference(AppLanguagePreference.ZhCn));
            Assert.Equal(2, events.Count);
            Assert.Equal(AppLanguage.ZhCn, events[1]);
        }
        finally
        {
            AppLocalization.LanguageChanged -= Handler;
            AppLocalization.SetPreference(originalPref, notifyListeners: false);
        }
    }
}
