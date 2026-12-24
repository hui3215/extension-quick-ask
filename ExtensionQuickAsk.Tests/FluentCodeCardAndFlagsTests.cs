using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class FluentCodeCardAndFlagsTests
{
    [Fact]
    public void FluentCodeCard_UsesCaptionHeader_Vs2022NonBoldPalette_AndIsolatesTemplateData()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.EnUs);
        const string code = """
            // TODO: verify fluent colors
            public static string Greet(int n) => $"Hello ${user.name} {n}";
            """;

        var payload = CodeBlockCardBuilder.Build(
            code,
            "csharp",
            lineCount: 2,
            options: new FluentCodeCardOptions(
                UseFluentDesign: true,
                ContainerStyle: "emphasis",
                CollapseThresholdLines: 24,
                ShowLineNumbers: false,
                CopyIconUrl: "file:///C:/icons/copy.png"));

        Assert.True(payload.IsFluentDesign);
        Assert.False(payload.IsCollapsible);
        Assert.DoesNotContain("${user.name}", payload.TemplateJson, StringComparison.Ordinal);

        using var templateDoc = JsonDocument.Parse(payload.TemplateJson);
        using var dataDoc = JsonDocument.Parse(payload.DataJson);

        var container = templateDoc.RootElement.GetProperty("body")[0];
        Assert.Equal("emphasis", container.GetProperty("style").GetString());
        Assert.True(container.GetProperty("roundedCorners").GetBoolean());
        Assert.True(container.GetProperty("showBorder").GetBoolean());

        // Header must use RichTextBlock caption (no bolder, no monospace)
        var headerColSet = container.GetProperty("items")[0];
        var headerLeft = headerColSet.GetProperty("columns")[0].GetProperty("items")[0];
        Assert.Equal("RichTextBlock", headerLeft.GetProperty("type").GetString());
        var headerInlines = headerLeft.GetProperty("inlines");
        Assert.Equal("${lang}", headerInlines[0].GetProperty("text").GetString());
        Assert.False(headerInlines[0].TryGetProperty("weight", out _));
        Assert.False(headerInlines[0].TryGetProperty("fontType", out _));

        // Copy button carries tooltip & iconUrl
        var copyAction = headerColSet.GetProperty("columns")[1].GetProperty("items")[0].GetProperty("actions")[0];
        Assert.Equal("file:///C:/icons/copy.png", copyAction.GetProperty("iconUrl").GetString());
        Assert.False(string.IsNullOrWhiteSpace(copyAction.GetProperty("tooltip").GetString()));

        // Code tokens: no bold keywords or doc tags (Spec 3.4)
        var codeRuns = container.GetProperty("items")[1].GetProperty("inlines");
        var sawKeyword = false;
        var sawComment = false;
        var sawDocTag = false;
        foreach (var run in codeRuns.EnumerateArray())
        {
            Assert.False(run.TryGetProperty("weight", out _), "Fluent VS 2022 code tokens must not use bold weight.");
            var textKey = run.GetProperty("text").GetString()!;
            var propName = textKey.TrimStart('$', '{').TrimEnd('}');
            var rawText = dataDoc.RootElement.GetProperty(propName).GetString()!;

            if (rawText == "public")
            {
                sawKeyword = true;
                Assert.Equal("accent", run.GetProperty("color").GetString());
            }
            else if (rawText.Contains("verify fluent", StringComparison.Ordinal))
            {
                sawComment = true;
                Assert.Equal("good", run.GetProperty("color").GetString());
                Assert.True(run.GetProperty("italic").GetBoolean());
                Assert.True(run.GetProperty("isSubtle").GetBoolean());
            }
            else if (rawText == "TODO:")
            {
                sawDocTag = true;
                Assert.Equal("good", run.GetProperty("color").GetString());
                Assert.True(run.GetProperty("italic").GetBoolean());
            }
        }

        Assert.True(sawKeyword && sawComment && sawDocTag);
    }

    [Fact]
    public void FluentCodeCard_SupportsLongCodeCollapseAndLineNumbersLosslessly()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var lines = Enumerable.Range(1, 30).Select(i => $"var x{i} = {i};").ToArray();
        var code = string.Join("\n", lines);

        var payload = CodeBlockCardBuilder.Build(
            code,
            "csharp",
            lineCount: 30,
            options: new FluentCodeCardOptions(
                UseFluentDesign: true,
                CollapseThresholdLines: 10,
                ShowLineNumbers: true));

        Assert.True(payload.IsFluentDesign);
        Assert.True(payload.IsCollapsible);
        Assert.Contains("\"Action.ToggleVisibility\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"code_tail\"", payload.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("\"isVisible\":false", payload.TemplateJson, StringComparison.Ordinal);

        using var dataDoc = JsonDocument.Parse(payload.DataJson);
        Assert.Equal(string.Join("\n", Enumerable.Range(1, 10)), dataDoc.RootElement.GetProperty("lnHead").GetString());
        Assert.Equal(string.Join("\n", Enumerable.Range(11, 20)), dataDoc.RootElement.GetProperty("lnTail").GetString());
    }

    [Fact]
    public void RenderFeatureFlags_DefaultsAndCacheSignatureBehavior()
    {
        // M8: All stabilized native rendering modules default to enabled; Developer Render Debugger defaults off
        var defaults = GlobalChatSettings.Default.GetRenderFeatureFlags();
        Assert.True(defaults.EnableAdaptiveProseRendering);
        Assert.True(defaults.EnableFluentCodeCard);
        Assert.True(defaults.EnableFluentReasoningPanel);
        Assert.True(defaults.EnableCitationPills);
        Assert.True(defaults.EnableNativeMermaidEngine);
        Assert.True(defaults.EnableMermaidLenientMode);
        Assert.True(defaults.EnableNativeMathRendering);
        Assert.Equal(Core.Rendering.CodeBlocks.CodeBlockStyle.VitePressMac, defaults.CodeBlockStyle);
        Assert.True(defaults.ShowCodeLineNumbers);
        Assert.False(defaults.ShowRenderDebugger);

        // ShowRenderDebugger must NOT alter render cache signature
        var withDebugger = defaults with { ShowRenderDebugger = true };
        Assert.Equal(defaults.ComputeCacheSignature(), withDebugger.ComputeCacheSignature());
        Assert.False(defaults.DiffersInRenderOutputFrom(withDebugger));

        var withoutLineNumbers = defaults with { ShowCodeLineNumbers = false };
        Assert.NotEqual(defaults.ComputeCacheSignature(), withoutLineNumbers.ComputeCacheSignature());
        Assert.True(defaults.DiffersInRenderOutputFrom(withoutLineNumbers));
        Assert.True(defaults.DiffersInCodeBlockFrom(withoutLineNumbers));

        var withFluentStyle = defaults with { CodeBlockStyle = Core.Rendering.CodeBlocks.CodeBlockStyle.Fluent };
        Assert.NotEqual(defaults.ComputeCacheSignature(), withFluentStyle.ComputeCacheSignature());
        Assert.True(defaults.DiffersInCodeBlockFrom(withFluentStyle));

        var withoutFluentCode = defaults with { EnableFluentCodeCard = false };
        Assert.NotEqual(defaults.ComputeCacheSignature(), withoutFluentCode.ComputeCacheSignature());
        Assert.True(defaults.DiffersInRenderOutputFrom(withoutFluentCode));
        Assert.False(defaults.DiffersInMermaidFrom(withoutFluentCode));

        var withoutNativeMermaid = defaults with { EnableNativeMermaidEngine = false };
        Assert.True(defaults.DiffersInMermaidFrom(withoutNativeMermaid));
    }

    [Fact]
    public void CmdPalCapabilityProbeBuilder_GeneratesValidJsonForAllSevenProbes()
    {
        using var langScope = AppLocalization.BeginScope(AppLanguage.EnUs);
        var probes = CmdPalCapabilityProbeBuilder.BuildAllProbes(submitCounter: 3, localPngFileUri: "file:///C:/temp/p.png");
        Assert.Equal(7, probes.Count);

        foreach (var probe in probes)
        {
            using var t = JsonDocument.Parse(probe.TemplateJson);
            using var d = JsonDocument.Parse(probe.DataJson);
            Assert.Equal("AdaptiveCard", t.RootElement.GetProperty("type").GetString());
            Assert.Equal("1.5", t.RootElement.GetProperty("version").GetString());
        }

        var interactive = probes.Single(p => p.Id == "probe-4-interactive");
        Assert.Contains("3x", interactive.TemplateJson, StringComparison.Ordinal);
        Assert.Contains("#3", interactive.DataJson, StringComparison.Ordinal);
    }
}
