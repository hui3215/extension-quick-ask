using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.Mermaid;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class MermaidBaselineAndConfigWhitelistTests
{
    private static readonly Regex CjkRegex = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    [Fact]
    public void MermaidBaselineCatalog_LocksV13AllOfficialPluginsAndZenUmlMitLicense()
    {
        Assert.Equal("13.0.0", MermaidBaselineCatalog.LockedMermaidVersion);
        Assert.Equal("MIT", MermaidBaselineCatalog.LockedMermaidLicense);
        Assert.Equal("MIT", MermaidBaselineCatalog.LockedZenUmlLicense);

        // 34 official diagram plugins + explicit flowchart-elk layout entry = 35 specs
        Assert.True(MermaidBaselineCatalog.AllOfficialPlugins.Count >= 34);

        foreach (var expectedKeyword in new[]
        {
            "flowchart", "flowchart-elk", "sequenceDiagram", "classDiagram", "stateDiagram-v2",
            "erDiagram", "gantt", "pie", "quadrantChart", "requirementDiagram", "gitGraph",
            "C4Context", "mindmap", "timeline", "journey", "sankey-beta", "xychart-beta",
            "block-beta", "packet-beta", "kanban", "architecture-beta", "radar-beta",
            "treemap-beta", "venn", "ishikawa", "zenuml", "info", "json", "cynefin",
            "usecase", "wardley", "railroad", "treeview", "agentflow", "eventmodeling",
        })
        {
            Assert.NotNull(MermaidBaselineCatalog.FindByKeyword(expectedKeyword));
        }

        // ELK EPL-2.0 must explicitly forbid direct code porting
        var elkAudit = MermaidBaselineCatalog.LicenseAudit.Single(e => e.License == "EPL-2.0");
        Assert.False(elkAudit.DirectPortPermitted);
    }

    [Fact]
    public void MermaidConfigWhitelist_FiltersYamlFrontmatter_EnforcesWhitelistAndStripsDirectives()
    {
        const string source = """
            ---
            title: Architecture Flow
            config:
              layout: elk
              look: handDrawn
              theme: forest
              securityLevel: loose
              fontFamily: Comic Sans MS
              maxTextSize: 9999999
              themeVariables:
                primaryColor: "#0078D4"
                fontSize: 14
                secondaryColor: "expression(alert(1))"
              flowchart:
                curve: basis
                nodeSpacing: 48
                rankSpacing: 60
                htmlLabels: false
            ---
            flowchart LR
                A --> B
            """;

        var cfg = MermaidConfigWhitelist.ParseAndFilter(source);

        Assert.Equal("Architecture Flow", cfg.Title);
        Assert.Equal("elk", cfg.Layout);
        Assert.Equal("classic", cfg.Look);
        Assert.Equal("#0078D4", cfg.ThemeVariables["primaryColor"]);
        Assert.Equal("14px", cfg.ThemeVariables["fontSize"]);
        Assert.False(cfg.ThemeVariables.ContainsKey("secondaryColor"));

        Assert.True(cfg.DiagramOptions.TryGetValue("flowchart", out var fc));
        Assert.Equal("basis", fc["curve"]);
        Assert.Equal(48.0, fc["nodeSpacing"]);
        Assert.Equal(60.0, fc["rankSpacing"]);
        Assert.False(fc.ContainsKey("htmlLabels"));

        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "theme" && e.Reason == "denied_key");
        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "securityLevel" && e.Reason == "denied_key");
        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "fontFamily" && e.Reason == "denied_key");
        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "maxTextSize" && e.Reason == "denied_key");
        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "flowchart.htmlLabels" && e.Reason == "denied_key");
        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "themeVariables.secondaryColor" && e.Reason == "invalid_color");
        Assert.StartsWith("flowchart LR", cfg.BodyWithoutDirectives, StringComparison.Ordinal);
    }

    [Fact]
    public void MermaidConfigWhitelist_ParsesRelaxedInitDirective_AndEnforces4KbLimit()
    {
        const string source = """
            %%{init: {'theme': 'dark', 'securityLevel': 'antiscript', 'themeVariables': {'primaryColor': 'rgb(0, 120, 212)', 'fontSize': 99,}, 'sequence': {'showSequenceNumbers': true, 'mirrorActors': false,}}}%%
            sequenceDiagram
                A->>B: Ping
            """;

        var cfg = MermaidConfigWhitelist.ParseAndFilter(source);
        Assert.Equal("rgb(0, 120, 212)", cfg.ThemeVariables["primaryColor"]);
        Assert.False(cfg.ThemeVariables.ContainsKey("fontSize"));
        Assert.True(cfg.DiagramOptions.TryGetValue("sequence", out var seq));
        Assert.Equal(true, seq["showSequenceNumbers"]);
        Assert.Equal(false, seq["mirrorActors"]);
        Assert.Contains(cfg.IgnoredEntries, e => e.Path == "themeVariables.fontSize" && e.Reason == "out_of_range_10_24");
        Assert.StartsWith("sequenceDiagram", cfg.BodyWithoutDirectives, StringComparison.Ordinal);

        // Oversized directive (> 4 KB) ignored cleanly without throwing
        var huge = "%%{init: {\"title\": \"" + new string('x', 5000) + "\"}}%%\nflowchart TD\nA-->B";
        var hugeCfg = MermaidConfigWhitelist.ParseAndFilter(huge);
        Assert.Contains(hugeCfg.IgnoredEntries, e => e.Reason == "exceeds_4kb_limit");
        Assert.StartsWith("flowchart TD", hugeCfg.BodyWithoutDirectives, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderCorpusRepository_LoadsAllElevenBuiltInSamples_AndExportsLocally()
    {
        using (AppLocalization.BeginScope(AppLanguage.EnUs))
        {
            var enSamples = RenderCorpusRepository.LoadBuiltInSamples();
            Assert.Equal(11, enSamples.Count);
            foreach (var sample in enSamples)
            {
                Assert.False(string.IsNullOrWhiteSpace(sample.Markdown));
                Assert.DoesNotMatch(CjkRegex, sample.Title);
                Assert.DoesNotMatch(CjkRegex, sample.Category);
                Assert.DoesNotMatch(CjkRegex, sample.Description);
            }
        }

        IReadOnlyList<RenderCorpusSample> zhSamples;
        using (AppLocalization.BeginScope(AppLanguage.ZhCn))
        {
            zhSamples = RenderCorpusRepository.LoadBuiltInSamples();
            Assert.Equal(11, zhSamples.Count);
            Assert.All(zhSamples, s => Assert.Matches(CjkRegex, s.Title));
        }

        var exportRoot = Path.Combine(Path.GetTempPath(), $"quickask_debug_export_{Guid.NewGuid():N}");
        try
        {
            var exported = RenderDebugExporter.ExportSamples(zhSamples, exportRoot);
            Assert.Equal(11, exported.SampleCount);
            Assert.True(exported.FilesWritten > 40);
            Assert.True(File.Exists(Path.Combine(exported.OutputDirectory, "SUMMARY.md")));
            Assert.True(Directory.Exists(Path.Combine(exported.OutputDirectory, "_cmdpal_probes")));
            Assert.True(Directory.Exists(Path.Combine(exported.OutputDirectory, "11-vitepress-code-blocks")));
        }
        finally
        {
            if (Directory.Exists(exportRoot))
            {
                Directory.Delete(exportRoot, recursive: true);
            }
        }
    }
}
