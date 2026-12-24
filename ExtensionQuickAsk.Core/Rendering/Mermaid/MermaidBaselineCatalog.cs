namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public enum MermaidDiagramFamily
{
    HierarchicalDagre = 0, // A: flowchart, class, state, er, requirement, usecase, agentflow
    ElkLayered = 1,        // B: flowchart-elk & layout: elk
    ForceDirected = 2,     // C: mindmap, architecture
    SequenceAndGrid = 3,   // D: sequence, gitGraph, block, packet, kanban, C4, eventmodeling, railroad
    Charts = 4,            // E: pie, gantt, quadrant, xychart, sankey, radar, treemap, venn, wardley, cynefin
    Timeline = 5,          // F: timeline, journey, ishikawa, treeview, json
    Info = 6,              // G: info
    ZenUml = 7,            // H: zenuml
}

public sealed record MermaidDiagramPluginSpec(
    string PackageName,
    string CanonicalType,
    IReadOnlyList<string> DetectorKeywords,
    MermaidDiagramFamily Family,
    string LayoutEngine,
    bool InLegacy11Bundle,
    string TargetMilestone);

public sealed record ThirdPartyLicenseAuditEntry(
    string Component,
    string VersionOrScope,
    string License,
    bool DirectPortPermitted,
    string Notes);

/// <summary>
/// Locked M0 baseline catalog for the native Mermaid rendering engine.
/// Baseline locked to official Mermaid 13.0.0 (34 diagram plugins, MIT) + @zenuml/core 4.17.3 (MIT).
/// </summary>
public static class MermaidBaselineCatalog
{
    public const string LockedMermaidVersion = "13.0.0";
    public const string LockedMermaidLicense = "MIT";
    public const string LegacyBundledMermaidVersion = "11.4.1";
    public const string LockedZenUmlCoreVersion = "4.17.3";
    public const string LockedZenUmlLicense = "MIT";

    public static IReadOnlyList<MermaidDiagramPluginSpec> AllOfficialPlugins { get; } =
    [
        // Family A: Hierarchical (dagre)
        new("@mermaid-js/diagram-flowchart", "flowchart", ["flowchart", "graph", "flowchart-v2"], MermaidDiagramFamily.HierarchicalDagre, "dagre", true, "M5"),
        new("@mermaid-js/diagram-class", "classDiagram", ["classDiagram", "classDiagram-v2"], MermaidDiagramFamily.HierarchicalDagre, "dagre", true, "M5"),
        new("@mermaid-js/diagram-state", "stateDiagram", ["stateDiagram", "stateDiagram-v2"], MermaidDiagramFamily.HierarchicalDagre, "dagre", true, "M5"),
        new("@mermaid-js/diagram-er", "erDiagram", ["erDiagram"], MermaidDiagramFamily.HierarchicalDagre, "dagre", true, "M5"),
        new("@mermaid-js/diagram-requirement", "requirementDiagram", ["requirementDiagram", "requirement"], MermaidDiagramFamily.HierarchicalDagre, "dagre", true, "M5"),
        new("@mermaid-js/diagram-usecase", "usecase", ["usecase", "usecaseDiagram"], MermaidDiagramFamily.HierarchicalDagre, "dagre", false, "M5"),
        new("@mermaid-js/diagram-agentflow", "agentflow", ["agentflow"], MermaidDiagramFamily.HierarchicalDagre, "dagre", false, "M5"),

        // Family B: ELK Layered (clean-room Sugiyama + orthogonal routing)
        new("@mermaid-js/diagram-flowchart#elk", "flowchart-elk", ["flowchart-elk"], MermaidDiagramFamily.ElkLayered, "clean-room-elk-layered", true, "M7"),

        // Family C: Force-Directed (deterministic seed)
        new("@mermaid-js/diagram-mindmap", "mindmap", ["mindmap"], MermaidDiagramFamily.ForceDirected, "cose-bilkent-port", true, "M7"),
        new("@mermaid-js/diagram-architecture", "architecture", ["architecture-beta", "architecture"], MermaidDiagramFamily.ForceDirected, "fcose-port", true, "M7"),

        // Family D: Sequence & Deterministic Grid
        new("@mermaid-js/diagram-sequence", "sequenceDiagram", ["sequenceDiagram"], MermaidDiagramFamily.SequenceAndGrid, "sequence-grid", true, "M6"),
        new("@mermaid-js/diagram-gitgraph", "gitGraph", ["gitGraph"], MermaidDiagramFamily.SequenceAndGrid, "git-lanes", true, "M6"),
        new("@mermaid-js/diagram-block", "block", ["block-beta", "block"], MermaidDiagramFamily.SequenceAndGrid, "block-grid", true, "M6"),
        new("@mermaid-js/diagram-packet", "packet", ["packet-beta", "packet"], MermaidDiagramFamily.SequenceAndGrid, "packet-bit-grid", true, "M6"),
        new("@mermaid-js/diagram-kanban", "kanban", ["kanban"], MermaidDiagramFamily.SequenceAndGrid, "kanban-columns", true, "M6"),
        new("@mermaid-js/diagram-c4", "c4", ["C4Context", "C4Container", "C4Component", "C4Dynamic", "C4Deployment"], MermaidDiagramFamily.SequenceAndGrid, "c4-nested-grid", true, "M6"),
        new("@mermaid-js/diagram-eventmodeling", "eventmodeling", ["eventmodeling"], MermaidDiagramFamily.SequenceAndGrid, "swimlane-timeline", false, "M6"),
        new("@mermaid-js/diagram-railroad", "railroad", ["railroad"], MermaidDiagramFamily.SequenceAndGrid, "railroad-syntax", false, "M6"),

        // Family E: Charts & Quantitative Diagrams
        new("@mermaid-js/diagram-pie", "pie", ["pie"], MermaidDiagramFamily.Charts, "echart-pie-reuse", true, "M6"),
        new("@mermaid-js/diagram-gantt", "gantt", ["gantt"], MermaidDiagramFamily.Charts, "gantt-schedule", true, "M6"),
        new("@mermaid-js/diagram-quadrant", "quadrantChart", ["quadrantChart"], MermaidDiagramFamily.Charts, "quadrant-2d", true, "M6"),
        new("@mermaid-js/diagram-xychart", "xychart", ["xychart-beta", "xychart"], MermaidDiagramFamily.Charts, "echart-xy-reuse", true, "M6"),
        new("@mermaid-js/diagram-sankey", "sankey", ["sankey-beta", "sankey"], MermaidDiagramFamily.Charts, "d3-sankey-port", true, "M6"),
        new("@mermaid-js/diagram-radar", "radar", ["radar-beta", "radar"], MermaidDiagramFamily.Charts, "polar-radar", false, "M6"),
        new("@mermaid-js/diagram-treemap", "treemap", ["treemap-beta", "treemap"], MermaidDiagramFamily.Charts, "squarify", false, "M6"),
        new("@mermaid-js/diagram-venn", "venn", ["venn-beta", "venn"], MermaidDiagramFamily.Charts, "venn-circles", false, "M6"),
        new("@mermaid-js/diagram-wardley", "wardley", ["wardley", "wardley-beta"], MermaidDiagramFamily.Charts, "wardley-2d", false, "M6"),
        new("@mermaid-js/diagram-cynefin", "cynefin", ["cynefin"], MermaidDiagramFamily.Charts, "cynefin-quadrant", false, "M6"),

        // Family F: Timeline, Tree & Structured Views
        new("@mermaid-js/diagram-timeline", "timeline", ["timeline"], MermaidDiagramFamily.Timeline, "horizontal-timeline", true, "M6"),
        new("@mermaid-js/diagram-journey", "journey", ["journey"], MermaidDiagramFamily.Timeline, "journey-lanes", true, "M6"),
        new("@mermaid-js/diagram-ishikawa", "ishikawa", ["ishikawa", "fishbone"], MermaidDiagramFamily.Timeline, "ishikawa-spine", false, "M6"),
        new("@mermaid-js/diagram-treeview", "treeview", ["treeview"], MermaidDiagramFamily.Timeline, "indented-tree", false, "M6"),
        new("@mermaid-js/diagram-json", "json", ["json"], MermaidDiagramFamily.Timeline, "json-tree", false, "M6"),

        // Family G: Info
        new("@mermaid-js/diagram-info", "info", ["info"], MermaidDiagramFamily.Info, "info-card", true, "M6"),

        // Family H: ZenUML (official plugin bundled in Mermaid v13, MIT)
        new("@mermaid-js/diagram-zenuml", "zenuml", ["zenuml"], MermaidDiagramFamily.ZenUml, "sequence-grid-reuse", false, "M6"),
    ];

    public static IReadOnlyList<ThirdPartyLicenseAuditEntry> LicenseAudit { get; } =
    [
        new("mermaid", LockedMermaidVersion, "MIT", true, "Permissive; retain copyright notice in THIRD_PARTY_NOTICES."),
        new("@mermaid-js/diagram-zenuml / @zenuml/core", LockedZenUmlCoreVersion, "MIT", true, "Verified via npm registry in M0; permissive MIT."),
        new("dagre / graphlib", "0.8.x", "MIT", true, "Permissive; retain copyright notice."),
        new("cytoscape / cose-bilkent / fcose", "latest", "MIT", true, "Permissive; fixed RNG seed required for determinism."),
        new("d3-sankey / d3-hierarchy", "latest", "ISC", true, "Permissive ISC license; retain copyright notice."),
        new("Markdig", "1.8.0", "BSD-2-Clause", true, "AOT & trim-compatible on .NET 10."),
        new("CSharpMath", "0.5.x", "MIT", true, "Verify AOT/trim compatibility in M4 PoC; Latin Modern Math uses GUST Font License."),
        new("ELK (Eclipse Layout Kernel)", "EPL-2.0", "EPL-2.0", false, "Weak copyleft: DO NOT port ELK code line-by-line; clean-room implementation from Sugiyama/Brandes-Kopf/orthogonal routing papers."),
    ];

    public static MermaidDiagramPluginSpec? FindByKeyword(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return null;
        }

        var trimmed = keyword.Trim();
        for (var i = 0; i < AllOfficialPlugins.Count; i++)
        {
            var spec = AllOfficialPlugins[i];
            if (string.Equals(spec.CanonicalType, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return spec;
            }

            foreach (var k in spec.DetectorKeywords)
            {
                if (string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return spec;
                }
            }
        }

        return null;
    }
}
