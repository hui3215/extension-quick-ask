using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class QuickPromptParserTests
{
    [Theory]
    [InlineData("ai 什么是 Span<T>", "什么是 Span<T>")]
    [InlineData("ask Explain async/await", "Explain async/await")]
    [InlineData("Fix this NullReferenceException", "Fix this NullReferenceException")]
    [InlineData("? 如何优化 SQLite 索引", "如何优化 SQLite 索引")]
    [InlineData("?直接提问无需空格", "直接提问无需空格")]
    [InlineData("？中文问号前缀", "中文问号前缀")]
    public void PassThroughPrefixes_AreStrippedCleanly(string input, string expectedPrompt)
    {
        var parsed = QuickPromptParser.Parse(input);
        Assert.Equal(expectedPrompt, parsed.CleanPrompt);
        Assert.Null(parsed.ProviderIdOverride);
        Assert.Null(parsed.SystemPromptOverride);
        Assert.False(parsed.ForceAttachClipboard);
        Assert.False(parsed.IsIncompleteTrigger);
    }

    [Fact]
    public void SlashTemplate_AndProviderMention_CombineInAnyOrder()
    {
        var p1 = QuickPromptParser.Parse("@ds /fix NullReferenceException in ViewModel");
        Assert.Equal(AiProviderMetadata.DeepSeekId, p1.ProviderIdOverride);
        Assert.Equal("/fix", p1.PresetKey);
        Assert.NotNull(p1.SystemPromptOverride);
        Assert.Equal("NullReferenceException in ViewModel", p1.CleanPrompt);
        Assert.False(p1.IsIncompleteTrigger);

        var p2 = QuickPromptParser.Parse("/tr @claude Hello Fluent Design");
        Assert.Equal(AiProviderMetadata.AnthropicId, p2.ProviderIdOverride);
        Assert.Equal("/tr", p2.PresetKey);
        Assert.NotNull(p2.SystemPromptOverride);
        Assert.Equal("Hello Fluent Design", p2.CleanPrompt);
    }

    [Fact]
    public void ClipboardDirective_SetsForceAttachClipboard()
    {
        var p1 = QuickPromptParser.Parse("clip 帮我总结这段日志");
        Assert.True(p1.ForceAttachClipboard);
        Assert.Equal("帮我总结这段日志", p1.CleanPrompt);
        Assert.False(p1.IsIncompleteTrigger);

        var p2 = QuickPromptParser.Parse("/clip");
        Assert.True(p2.ForceAttachClipboard);
        Assert.Equal(string.Empty, p2.CleanPrompt);
        Assert.False(p2.IsIncompleteTrigger);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/t")]
    [InlineData("@")]
    [InlineData("@d")]
    [InlineData("/tr")]
    [InlineData("@claude")]
    public void IncompleteTriggers_AreDetectedForAutocomplete(string input)
    {
        var parsed = QuickPromptParser.Parse(input);
        Assert.True(parsed.IsIncompleteTrigger);
    }

    [Fact]
    public void Parse_WithCustomTemplatesAndCustomProviderAliases_ResolvesBindingsAndOverrides()
    {
        var templates = new List<PromptTemplate>
        {
            new()
            {
                Id = "custom.pr",
                Command = "/pr",
                Title = "PR 评审",
                SystemPrompt = "请按安全、性能、可读性三栏评审以下代码变更。",
                DefaultProviderId = "custom.openrouter",
                DefaultModel = "anthropic/claude-sonnet-4",
                AttachClipboard = true,
            },
        };

        var customOllama = ProviderConfig.CreateFromCustomPreset(ProviderConfig.CustomPresets.First(p => p.PresetId == "ollama"));
        var customOr = ProviderConfig.CreateFromCustomPreset(ProviderConfig.CustomPresets.First(p => p.PresetId == "openrouter"));
        customOr.ProviderId = "custom.openrouter";
        var providers = new List<ProviderConfig> { customOllama, customOr };

        // Template default provider & model binding applies when no @alias is specified
        var bound = QuickPromptParser.Parse("/pr 检查这段 diff", templates, providers);
        Assert.Equal("/pr", bound.PresetKey);
        Assert.Equal("custom.openrouter", bound.ProviderIdOverride);
        Assert.Equal("anthropic/claude-sonnet-4", bound.ModelIdOverride);
        Assert.True(bound.ForceAttachClipboard);
        Assert.Equal("检查这段 diff", bound.CleanPrompt);

        // Explicit custom @ollama alias overrides template's bound provider & clears incompatible bound model
        var overridden = QuickPromptParser.Parse("@ollama /pr 本地检查", templates, providers);
        Assert.Equal(customOllama.ProviderId, overridden.ProviderIdOverride);
        Assert.Null(overridden.ModelIdOverride);
        Assert.Equal("/pr", overridden.PresetKey);
        Assert.Equal("本地检查", overridden.CleanPrompt);
    }

    [Fact]
    public void MemoryAndTodoSlashActions_AreParsedWithoutCallingLlm()
    {
        var rem1 = QuickPromptParser.Parse("/mem 我习惯用 .NET 10 与 Fluent 2");
        Assert.Equal(QuickActionKind.Remember, rem1.ActionKind);
        Assert.Equal("我习惯用 .NET 10 与 Fluent 2", rem1.CleanPrompt);
        Assert.False(rem1.IsIncompleteTrigger);

        var rem2 = QuickPromptParser.Parse("/remember 优先输出简洁中文");
        Assert.Equal(QuickActionKind.Remember, rem2.ActionKind);
        Assert.Equal("优先输出简洁中文", rem2.CleanPrompt);

        var openMem = QuickPromptParser.Parse("/mem");
        Assert.Equal(QuickActionKind.OpenMemories, openMem.ActionKind);
        Assert.Equal(string.Empty, openMem.CleanPrompt);

        var addTodo = QuickPromptParser.Parse("/todo 修复构建警告 !高 #工作 @明天 14:00");
        Assert.Equal(QuickActionKind.AddTodo, addTodo.ActionKind);
        Assert.Equal("修复构建警告 !高 #工作 @明天 14:00", addTodo.CleanPrompt);

        var openTodo = QuickPromptParser.Parse("/todo");
        Assert.Equal(QuickActionKind.OpenTodos, openTodo.ActionKind);
        Assert.Equal(string.Empty, openTodo.CleanPrompt);

        Assert.True(QuickPromptParser.Parse("/m").IsIncompleteTrigger);
        Assert.True(QuickPromptParser.Parse("/to").IsIncompleteTrigger);
    }

    [Fact]
    public void WebSearchSlashDirective_ParsesAndCombinesWithProviders()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var p1 = QuickPromptParser.Parse("/web .NET 10 新特性");
        Assert.True(p1.ForceWebSearch);
        Assert.Equal("/web", p1.PresetKey);
        Assert.Equal("联网搜索", p1.PresetTitle);
        Assert.Equal(".NET 10 新特性", p1.CleanPrompt);
        Assert.False(p1.IsIncompleteTrigger);

        var p2 = QuickPromptParser.Parse("@ds /search 最新 DeepSeek 版本");
        Assert.True(p2.ForceWebSearch);
        Assert.Equal(AiProviderMetadata.DeepSeekId, p2.ProviderIdOverride);
        Assert.Equal("最新 DeepSeek 版本", p2.CleanPrompt);

        var p3 = QuickPromptParser.Parse("/web @claude React 19 发布说明");
        Assert.True(p3.ForceWebSearch);
        Assert.Equal(AiProviderMetadata.AnthropicId, p3.ProviderIdOverride);
        Assert.Equal("React 19 发布说明", p3.CleanPrompt);

        Assert.True(QuickPromptParser.Parse("/w").IsIncompleteTrigger);
        Assert.True(QuickPromptParser.Parse("/web").IsIncompleteTrigger);
    }
}
