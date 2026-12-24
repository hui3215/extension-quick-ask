# Third-Party Notices & License Attributions

`ExtensionQuickAsk` (AI Chat for PowerToys Command Palette) incorporates or draws algorithmic inspiration from the following open-source projects and libraries. All licenses below are permissive and compatible with MIT distribution.

---

## NuGet Package Dependencies

### Markdig
- **Version**: `1.8.0`
- **License**: BSD-2-Clause License
- **Copyright**: Copyright (c) Alexandre Mutel
- **Repository**: https://github.com/xoofx/markdig
- **Usage**: CommonMark / GFM AST parsing for native Adaptive Card 1.5 compilation.

### CSharpMath.Rendering & Typography
- **Version**: `0.5.1`
- **License**: MIT License
- **Copyright**: Copyright (c) 2018-present CSharpMath contributors (ported from iosMath)
- **Repository**: https://github.com/verybadcat/CSharpMath
- **Bundled Math Font**: **Latin Modern Math** — licensed under the **GUST Font License (GFL)** (permissive font license; redistribution unmodified is permitted).
- **Usage**: Native LaTeX formula typesetting bridged directly to Windows Direct2D vector paths without SkiaSharp or WebView.

### Microsoft.Windows.CsWin32 / Microsoft.Windows.CsWinRT / Microsoft.CommandPalette.Extensions
- **License**: MIT License
- **Copyright**: Copyright (c) Microsoft Corporation
- **Usage**: Zero-marshaling AOT-safe Win32 COM bindings for Direct2D, DirectWrite, and WIC, plus PowerToys Command Palette SDK.

### Microsoft.Data.Sqlite
- **License**: MIT License
- **Copyright**: Copyright (c) .NET Foundation and Contributors

---

## Algorithmic References & Syntax Compatibility (Native Mermaid Engine)

Our 100% native Direct2D Mermaid engine (`ExtensionQuickAsk.Core/Rendering/Mermaid/`) implements diagram syntax compatibility and layout algorithms referencing the following permissive open-source specifications:

### Mermaid (`mermaid@13.0.0`, 34 official diagram plugins)
- **License**: MIT License
- **Copyright**: Copyright (c) 2014 - 2026 Knut Sveidqvist and Mermaid contributors
- **Repository**: https://github.com/mermaid-js/mermaid
- **Scope**: Syntax specifications and diagram catalog baseline (v13.0.0). No JavaScript runtime or `mermaid.min.js` bundle is shipped.

### ZenUML (`@zenuml/core@4.17.3`)
- **License**: MIT License
- **Copyright**: Copyright (c) ZenUML contributors
- **Repository**: https://github.com/mermaid-js/zenuml-core
- **Scope**: ZenUML DSL syntax reference lowered natively into `SequenceDiagramModel`.

### dagre / graphlib
- **License**: MIT License
- **Copyright**: Copyright (c) 2012-2014 Chris Pettitt
- **Scope**: Sugiyama hierarchical layered graph layout architecture (cycle breaking, longest-path ranking, barycenter crossing reduction, coordinate assignment).

### d3-sankey / d3-hierarchy
- **License**: ISC License
- **Copyright**: Copyright (c) 2015-2023 Mike Bostock
- **Scope**: Topological column layering, Gauss-Seidel vertical relaxation for Sankey flow diagrams, and squarified Treemap subdivision.

### Cytoscape / CoSE-Bilkent / fCoSE
- **License**: MIT License
- **Copyright**: Copyright (c) Cytoscape Consortium / i-Vis Bilkent University
- **Scope**: Fixed-seed deterministic force-directed relaxation concepts for Mindmap and Architecture diagrams.

---

## Clean-Room Compliance Statement — ELK Layered (`flowchart-elk` / `layout: elk`)

- **Eclipse Layout Kernel (ELK)** is licensed under the **Eclipse Public License 2.0 (EPL-2.0)**.
- **No ELK source code was copied, translated, or derived.** Our `layout: elk` / `flowchart-elk` support in `ExtensionQuickAsk.Core/Rendering/Mermaid/Layout/DagreLayoutEngine.cs` is an independent clean-room implementation built strictly from public academic graph-drawing literature (Sugiyama et al. 1981 layered drawing and orthogonal Manhattan polyline edge routing).
