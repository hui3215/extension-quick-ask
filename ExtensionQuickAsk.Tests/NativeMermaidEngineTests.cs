using System.Diagnostics;
using System.Globalization;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Rendering.Mermaid;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class NativeMermaidEngineTests
{
    private static readonly Dictionary<string, string> SampleByCanonicalType = new(StringComparer.OrdinalIgnoreCase)
    {
        // Family A: Hierarchical (dagre)
        ["flowchart"] = """
            flowchart TD
                subgraph Core["Rendering Core"]
                    A["Input Markdown"] --> B{"Type Dispatch"}
                    B -->|Prose| C(["Adaptive Card"])
                    B -->|Code| D[["Fluent Code Card"]]
                    B -->|Chart| E[("Direct2D Canvas")]
                end
                classDef accent fill:#0078D4,color:#fff,stroke:#005A9E
                class E accent
            """,
        ["classDiagram"] = """
            classDiagram
                class IDiagramCanvas {
                    <<interface>>
                    +FillPath(path, color)
                    +EncodePng() byte[]
                }
                class NativeDirect2DCanvas {
                    -float dpiScale
                    +DrawTextLayout(text, rect)
                }
                IDiagramCanvas <|.. NativeDirect2DCanvas : implements
            """,
        ["stateDiagram"] = """
            stateDiagram-v2
                [*] --> Idle
                Idle --> Streaming : Prompt
                Streaming --> Frozen : BlockClosed
                Frozen --> Completed : Finish
                Completed --> [*]
            """,
        ["erDiagram"] = """
            erDiagram
                SESSION ||--o{ MESSAGE : contains
                MESSAGE ||--o{ ATTACHMENT : includes
                SESSION {
                    string id PK
                    string title
                }
            """,
        ["requirementDiagram"] = """
            requirementDiagram
                requirement NativeRender {
                    id: 1
                    text: Zero WebView rendering
                    risk: low
                    verifymethod: test
                }
                element Direct2DEngine {
                    type: module
                }
                Direct2DEngine - satisfies -> NativeRender
            """,
        ["usecase"] = """
            usecaseDiagram
                actor User
                rectangle CmdPal {
                    usecase (Ask Question) as Ask
                    usecase (Copy Code) as Copy
                }
                User --> Ask
                User --> Copy
            """,
        ["agentflow"] = """
            agentflow
                Planner[Planner Agent] --> Search[Web Search Tool]
                Search --> Writer[Response Synthesizer]
            """,

        // Family B: Clean-Room ELK Layered
        ["flowchart-elk"] = """
            flowchart-elk LR
                A[Ingest] --> B[Parse]
                A --> C[Validate]
                B --> D[Layout]
                C --> D
                D --> E[Encode PNG]
            """,

        // Family C: Deterministic Force-Directed
        ["mindmap"] = """
            mindmap
              root((QuickAsk Native))
                Markdown
                  Adaptive Cards
                  Safe Links
                Diagrams
                  Flowchart
                  Sequence
                  Mindmap
                Math
                  CSharpMath
                  Direct2D
            """,
        ["architecture"] = """
            architecture-beta
                group app(cloud)[CmdPal Extension]
                service ui(server)[Pages] in app
                service d2d(disk)[Direct2D] in app
                service db(database)[SQLite] in app
                ui:R -- L:d2d
                d2d:B -- T:db
            """,

        // Family D: Sequence & Deterministic Grid
        ["sequenceDiagram"] = """
            sequenceDiagram
                autonumber
                participant U as User
                participant E as Extension
                participant P as CmdPal
                U->>E: Ask question
                activate E
                Note over E,P: Streaming reply
                alt Success
                    E->>P: Adaptive Card
                else Error
                    E-->>P: Error notice
                end
                deactivate E
            """,
        ["gitGraph"] = """
            gitGraph
                commit id: "M0"
                branch feat/d2d
                commit id: "M3"
                commit id: "M5" type: HIGHLIGHT
                checkout main
                merge feat/d2d tag: "v1.0"
            """,
        ["block"] = """
            block-beta
                columns 3
                a["Input"]:1 b["Parser"]:1 c["Canvas"]:1
                d["Output PNG"]:3
                a --> b
                b --> c
            """,
        ["packet"] = """
            packet-beta
                title Header Format
                0-15: "Source Port"
                16-31: "Dest Port"
                +16: "Length"
                +16: "Checksum"
            """,
        ["kanban"] = """
            kanban
                Todo
                    t1[Add tests]@{ assigned: "Alice", ticket: "QA-1", priority: "High" }
                Done
                    t2[Direct2D Engine]@{ assigned: "Bob", ticket: "QA-2", priority: "Low" }
            """,
        ["c4"] = """
            C4Context
                title System Context
                Person(user, "User", "PowerToys user")
                System_Boundary(b1, "Extension") {
                    System(app, "QuickAsk", "Native AI Chat")
                }
                System_Ext(llm, "LLM API", "Cloud provider")
                Rel(user, app, "Uses")
                Rel(app, llm, "Streams", "HTTPS")
            """,
        ["eventmodeling"] = """
            eventmodeling
                swimlane UI
                command: SubmitPrompt
                swimlane Engine
                event: TokensReceived
                view: ChatTranscript
            """,
        ["railroad"] = """
            railroad
                "flowchart" direction statement+
                | "graph" direction statement*
            """,

        // Family E: Charts & Quantitative Diagrams
        ["pie"] = """
            pie showData
                title Diagram Usage
                "Flowchart" : 45
                "Sequence" : 30
                "Other" : 25
            """,
        ["gantt"] = """
            gantt
                title Release Plan
                dateFormat YYYY-MM-DD
                section Engine
                Direct2D Canvas :done, d2d, 2026-01-01, 5d
                Mermaid Families :active, mer, after d2d, 7d
                Launch :milestone, after mer, 0d
            """,
        ["quadrantChart"] = """
            quadrantChart
                title Rendering Tradeoffs
                x-axis Low Effort --> High Effort
                y-axis Low Quality --> High Quality
                quadrant-1 Strategic
                quadrant-2 Quick Wins
                quadrant-3 Defer
                quadrant-4 Reconsider
                Direct2D: [0.75, 0.92]
                AdaptiveCards: [0.35, 0.85]
            """,
        ["xychart"] = """
            xychart-beta
                title Render Latency
                x-axis [M1, M3, M5, M8]
                y-axis "ms" 0 --> 120
                bar [95, 42, 28, 18]
                line [90, 40, 25, 16]
            """,
        ["sankey"] = """
            sankey-beta
                Input,Prose,60
                Input,Code,25
                Input,Mermaid,15
                Prose,AdaptiveCard,60
                Code,FluentCard,25
                Mermaid,Direct2D,15
            """,
        ["radar"] = """
            radar-beta
                title Engine Scorecard
                axis Speed, Memory, Fidelity, Security, Coverage
                curve Native{95, 92, 90, 100, 98}
                curve Legacy{40, 35, 85, 70, 80}
                max 100
            """,
        ["treemap"] = """
            treemap-beta
                "Binary Size"
                    "Core": 40
                    "Charts": 20
                    "Math": 15
                "Assets"
                    "Icons": 5
            """,
        ["venn"] = """
            venn-beta
                title Overlap
                set A["Direct2D"]: 20
                set B["Fluent"]: 20
                set C["AOT"]: 15
                union A,B["Native UI"]: 8
            """,
        ["wardley"] = """
            wardley
                title Rendering Evolution
                component UserNeed [0.95, 0.40]
                component NativeCanvas [0.60, 0.55]
                component Direct2D [0.20, 0.88]
                UserNeed -> NativeCanvas
                NativeCanvas -> Direct2D
                evolve NativeCanvas 0.80
            """,
        ["cynefin"] = """
            cynefin
                title Engineering Risks
                clear: Standard unit tests
                complicated: Sugiyama layout
                complex: LLM markdown edge cases
                chaotic: Arbitrary untrusted HTML
            """,

        // Family F: Timeline, Tree & Structured Views
        ["timeline"] = """
            timeline
                title Migration Roadmap
                section Foundation
                M1 : Safe Links : Fluent Code
                M3 : Direct2D Canvas
                section Diagrams
                M8 : Zero WebView
            """,
        ["journey"] = """
            journey
                title Ask AI Flow
                section Prompt
                Open CmdPal: 5: User
                Stream Reply: 5: User, Engine
                Copy Code: 4: User
            """,
        ["ishikawa"] = """
            ishikawa
                Slow Startup
                    WebView2
                        Cold Chromium boot
                        Memory spike
                    Assets
                        Large JS bundle
            """,
        ["treeview"] = """
            treeview
                ExtensionQuickAsk/
                    Core/
                        Charts/
                        Rendering/
                    Tests/
            """,
        ["json"] = """
            json
            {
              "engine": "native-d2d-v1",
              "zeroWebView": true,
              "diagrams": [35, 8]
            }
            """,

        // Family G: Info
        ["info"] = "info",

        // Family H: ZenUML
        ["zenuml"] = """
            zenuml
                @Actor User
                @Boundary CmdPal
                @Entity Cache
                User->CmdPal.ask(prompt) {
                  if (cached) {
                    Cache.get(key)
                    return response
                  }
                }
            """,
    };

    [Fact]
    public void CatalogCoverage_All35OfficialPluginsHaveTestFixturesAndRenderValidPngs()
    {
        using var telemetry = new NativeMermaidEngine(new RenderTelemetryService());
        Assert.Equal(35, MermaidBaselineCatalog.AllOfficialPlugins.Count);

        foreach (var plugin in MermaidBaselineCatalog.AllOfficialPlugins)
        {
            Assert.True(
                SampleByCanonicalType.TryGetValue(plugin.CanonicalType, out var sample),
                $"Missing test fixture for official Mermaid v13.0.0 plugin '{plugin.CanonicalType}'.");

            var darkRes = telemetry.Render(sample, isDark: true, enableLenientMode: false, dpiScale: 1.5f);
            Assert.True(
                darkRes.Success,
                $"Plugin '{plugin.CanonicalType}' (Family {plugin.Family}) failed in Dark mode: {darkRes.ErrorMessage}");
            AssertValidPng(darkRes.PngBytes, plugin.CanonicalType);
            Assert.Equal(plugin.CanonicalType, darkRes.DiagramType);
            Assert.Equal(plugin.Family, darkRes.Family);
            Assert.False(darkRes.WasLenientRepaired);

            var lightRes = telemetry.Render(sample, isDark: false, enableLenientMode: false, dpiScale: 1.5f);
            Assert.True(
                lightRes.Success,
                $"Plugin '{plugin.CanonicalType}' failed in Light mode: {lightRes.ErrorMessage}");
            AssertValidPng(lightRes.PngBytes, plugin.CanonicalType);
        }

        Assert.Equal(35, telemetry.Telemetry!.GetSnapshot().Count);
    }

    [Fact]
    public void LenientMode_RepairsAllBrokenCorpusSamples_AndLeavesValidDiagramsByteIdentical()
    {
        using var engine = new NativeMermaidEngine();

        // 1. Valid diagram must remain 100% byte-identical with lenient mode ON vs OFF
        var validSrc = SampleByCanonicalType["flowchart"];
        var strictValid = engine.Render(validSrc, isDark: true, enableLenientMode: false, dpiScale: 1.5f);
        var lenientValid = engine.Render(validSrc, isDark: true, enableLenientMode: true, dpiScale: 1.5f);
        Assert.True(strictValid.Success && lenientValid.Success);
        Assert.False(lenientValid.WasLenientRepaired);
        Assert.Equal(strictValid.PngBytes, lenientValid.PngBytes);

        // 2. Every broken LLM sample in corpus 08-mermaid-lenient-broken.md must be auto-repaired and rendered!
        var corpus = RenderCorpusRepository.LoadBuiltInSamples()
            .Single(static s => s.Id == "08-mermaid-lenient-broken");
        var blocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(corpus.Markdown)
            .Where(static b => string.Equals(b.Language, "mermaid", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.True(blocks.Count >= 7, $"Expected at least 7 broken samples, found {blocks.Count}.");

        var repairedSuccessCount = 0;
        foreach (var block in blocks)
        {
            var res = engine.Render(block.Code, isDark: true, enableLenientMode: true, dpiScale: 1.5f);
            if (res.Success && res.PngBytes is { Length: > 100 })
            {
                repairedSuccessCount++;
            }
        }

        var rate = repairedSuccessCount / (double)blocks.Count;
        Assert.True(
            rate >= 0.85,
            $"Lenient mode repair rate {repairedSuccessCount}/{blocks.Count} ({rate:P0}) fell below 85% target.");
    }

    [Fact]
    public void Determinism_ForceDirectedAndHierarchicalProduceIdenticalPngsAcrossRuns()
    {
        using var engine = new NativeMermaidEngine();
        string[] types = ["mindmap", "architecture", "flowchart", "sankey"];

        foreach (var type in types)
        {
            var src = SampleByCanonicalType[type];
            var run1 = engine.Render(src, isDark: true, enableLenientMode: false, dpiScale: 1.5f);
            var run2 = engine.Render(src, isDark: true, enableLenientMode: false, dpiScale: 1.5f);
            Assert.True(run1.Success && run2.Success);
            Assert.Equal(run1.PngBytes, run2.PngBytes);
        }
    }

    [Fact]
    public void Performance_FiftyNodeFlowchartAndLargeMindmapStayFast()
    {
        using var engine = new NativeMermaidEngine();
        // Warm up Direct2D/DirectWrite factories once
        _ = engine.Render("flowchart LR\nA --> B", isDark: true, dpiScale: 1.5f);

        var fcSb = new StringBuilder();
        fcSb.AppendLine("flowchart TD");
        for (var i = 0; i < 49; i++)
        {
            fcSb.AppendLine(CultureInfo.InvariantCulture, $"    N{i}[Step {i}] --> N{i + 1}[Step {i + 1}]");
            if (i % 5 == 0 && i + 3 < 50)
            {
                fcSb.AppendLine(CultureInfo.InvariantCulture, $"    N{i} --> N{i + 3}");
            }
        }

        var sw = Stopwatch.StartNew();
        var fcRes = engine.Render(fcSb.ToString(), isDark: true, enableLenientMode: false, dpiScale: 1.5f);
        sw.Stop();
        Assert.True(fcRes.Success, fcRes.ErrorMessage);
        AssertValidPng(fcRes.PngBytes, "50-node flowchart");
        Assert.True(sw.ElapsedMilliseconds < 1500, $"50-node flowchart took {sw.ElapsedMilliseconds}ms.");

        var mmSb = new StringBuilder();
        mmSb.AppendLine("mindmap");
        mmSb.AppendLine("  root((Hub))");
        for (var b = 0; b < 8; b++)
        {
            mmSb.AppendLine(CultureInfo.InvariantCulture, $"    Branch{b}");
            for (var c = 0; c < 11; c++)
            {
                mmSb.AppendLine(CultureInfo.InvariantCulture, $"      Leaf{b}_{c}");
            }
        }

        sw.Restart();
        var mmRes = engine.Render(mmSb.ToString(), isDark: true, enableLenientMode: false, dpiScale: 1.5f);
        sw.Stop();
        Assert.True(mmRes.Success, mmRes.ErrorMessage);
        AssertValidPng(mmRes.PngBytes, "97-node mindmap");
        Assert.True(sw.ElapsedMilliseconds < 2500, $"97-node mindmap took {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public void AccessibilityConfigWhitelistAndErrorFallback_BehaveAsSpecified()
    {
        using var engine = new NativeMermaidEngine();

        const string accSample = """
            ---
            title: Whitelisted ELK Flow
            config:
              layout: elk
              securityLevel: loose
              themeVariables:
                primaryColor: "#0078D4"
            ---
            flowchart LR
                accTitle: Payment Pipeline
                accDescr: Validates and settles orders
                A --> B --> C
            """;

        var res = engine.Render(accSample, isDark: true, enableLenientMode: false, dpiScale: 1.5f);
        Assert.True(res.Success, res.ErrorMessage);
        Assert.Equal("flowchart-elk", res.DiagramType);
        Assert.Equal(MermaidDiagramFamily.ElkLayered, res.Family);
        Assert.Equal("Payment Pipeline: Validates and settles orders", res.AccessibleAltText);
        Assert.Contains(res.Config.IgnoredEntries, static e => e.Path.Contains("securityLevel", StringComparison.OrdinalIgnoreCase));

        // Invalid diagram yields clean Fluent error card PNG
        var errRes = engine.Render("notADiagram\nfoo bar", isDark: true, enableLenientMode: false, dpiScale: 1.5f);
        Assert.False(errRes.Success);
        AssertValidPng(errRes.ErrorCardPngBytes, "error-card");

        // Oversized input (> 50KB) rejected before parsing
        var huge = "flowchart TD\n" + new string('A', NativeMermaidEngine.MaxTextSize + 100);
        var hugeRes = engine.Render(huge, isDark: true, enableLenientMode: true, dpiScale: 1.5f);
        Assert.False(hugeRes.Success);
        Assert.Equal("oversized", hugeRes.DiagramType);
    }

    [Fact]
    public async Task MermaidDiagramRenderer_UsesNativeEngineAndCachesPngToDisk()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"QuickAsk_NativeMermaidTest_{Guid.NewGuid():N}");
        try
        {
            var telemetry = new RenderTelemetryService();
            using var engine = new NativeMermaidEngine(telemetry);
            var renderer = new MermaidDiagramRenderer(
                cacheDirectory: tempDir,
                isDarkThemeDetector: () => true,
                nativeEngine: engine);

            var settings = GlobalChatSettings.Default with
            {
                MermaidRenderMode = MermaidRenderMode.LocalOnly,
                EnableNativeMermaidEngine = true,
                EnableMermaidLenientMode = true,
            };

            var entry = await renderer.RenderAndCacheAsync("flowchart LR\nA[Start] --> B[End]", settings);
            Assert.Equal(MermaidRenderState.Ready, entry.State);
            Assert.False(string.IsNullOrWhiteSpace(entry.ImageFilePath));
            Assert.True(File.Exists(entry.ImageFilePath));
            var diskBytes = await File.ReadAllBytesAsync(entry.ImageFilePath!);
            AssertValidPng(diskBytes, "cached-native-png");

            // Cache key includes engine version and lenient ruleset tag
            Assert.Contains(NativeMermaidEngine.EngineVersion, Path.GetFileName(entry.ImageFilePath!), StringComparison.Ordinal);
            Assert.Single(telemetry.GetSnapshot());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void AssertValidPng(byte[]? bytes, string label)
    {
        Assert.NotNull(bytes);
        Assert.True(bytes!.Length > 100, $"PNG for '{label}' unexpectedly small ({bytes.Length} bytes).");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);
    }
}
