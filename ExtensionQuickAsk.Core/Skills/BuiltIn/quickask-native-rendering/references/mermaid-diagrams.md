---
id: mermaid-diagrams
title: Native 35-Type Mermaid v13 Diagram Authoring Guide
description: Supported Mermaid v13 diagram catalog, whitelisted visual directives, and layout best practices for QuickAsk's native Direct2D engine.
priority: 20
requires_flags: [Mermaid]
triggers_zh: [画图, 画一张, 画个, 图表, 流程图, 架构图, 时序图, 序列图, 状态图, 类图, 实体关系, 思维导图, 脑图, 甘特图, 饼图, 柱状图, 折线图, 桑基图, 雷达图, 象限图, 时间线, 鱼骨图, 看板, 拓扑, 示意图, 可视化, 关系图, 调用链]
triggers_substrings: [mermaid, erdiagram, gitgraph, c4context, zenuml]
triggers_en: [diagram, diagrams, chart, charts, flowchart, sequence, architecture, mindmap, gantt, timeline, pie, xychart, sankey, radar, treemap, venn, quadrant, kanban, journey, gitgraph, state, class, erd, graph, visualize, visualization, topology, workflow, pipeline, fishbone, ishikawa, packet, railroad]
---
### Reference: Native Mermaid Diagrams (All 35 Mermaid v13 Types)
QuickAsk renders fenced ```mermaid blocks natively on Direct2D (Fluent Light/Dark themed):

- **Architecture & Logic**: `flowchart TD/LR` (`graph`), `flowchart-elk`, `sequenceDiagram`, `classDiagram`, `stateDiagram-v2`, `erDiagram`, `C4Context`/`C4Container`/`C4Component`, `architecture-beta`, `block-beta`, `requirementDiagram`, `usecase`, `agentflow`, `zenuml`
- **Planning & Hierarchy**: `mindmap`, `timeline`, `gantt`, `kanban`, `journey`, `gitGraph`, `treeview`, `ishikawa`, `eventmodeling`
- **Quantitative & Data**: `pie`, `xychart-beta`, `quadrantChart`, `sankey-beta`, `radar-beta`, `treemap-beta`, `venn-beta`, `wardley`, `cynefin`, `packet-beta`, `railroad`, `json`
- **Authoring Rules**:
  - Quote node labels containing parentheses, brackets, colons, or punctuation: `gw["API Gateway (HTTPS)"]`.
  - Keep single diagrams focused (~6–18 nodes) with concise labels so text remains sharp inside Command Palette.
  - Whitelisted visual config only (optional YAML frontmatter): `title`, `layout: dagre|elk`, `look: classic|handDrawn`, and safe `themeVariables` colors. Never emit `theme`, `themeCSS`, `securityLevel`, `htmlLabels`, or `fontFamily`.
