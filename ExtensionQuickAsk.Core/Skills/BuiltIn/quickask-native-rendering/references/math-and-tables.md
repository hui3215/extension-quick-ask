---
id: math-and-tables
title: Native CSharpMath LaTeX & Adaptive Card Tables
description: Authoring rules for CSharpMath LaTeX math equations and borderless ChatGPT-style Adaptive Card pipe tables.
priority: 30
requires_flags: [NativeMath || AdaptiveProse]
triggers_zh: [公式, 数学, 方程, 推导, 证明, 矩阵, 积分, 微积分, 导数, 概率, 统计, 梯度, 损失函数, 注意力机制, 算法复杂度, 表格, 对比表, 列表对比, 汇总表]
triggers_substrings: ["$$", "\\frac", "\\sum", "\\int", "latex"]
triggers_en: [math, formula, formulas, equation, equations, derive, derivation, proof, matrix, calculus, integral, derivative, probability, statistics, theorem, algebra, attention, softmax, table, tables, tabulate, matrix-comparison]
---
### Reference: Native Math & Structured Tables
<!-- @if flag:NativeMath -->
- **Math (`CSharpMath`)**:
  - Inline symbols/short expressions: `$E = mc^2$`, `$O(n \log n)$` (no spaces immediately inside `$...$`).
  - Multi-term / display formulas: place `$$` on standalone lines before and after the LaTeX body:
    ```latex
    $$
    \operatorname{Attention}(Q, K, V) = \operatorname{softmax}\left(\frac{Q K^T}{\sqrt{d_k}}\right) V
    $$
    ```
  - Stick to standard LaTeX math macros (`\frac`, `\sum`, `\int`, `\sqrt`, `\begin{pmatrix}`, `\begin{aligned}`). Avoid `\usepackage`, TikZ, or custom preamble macros.
<!-- @endif -->
<!-- @if flag:AdaptiveProse -->
- **Tables**:
  - Use standard GFM pipe tables with at most **8 columns** (prefer **3–6 columns** for comfortable reading in Command Palette).
  - Keep cell values concise (single line per cell); avoid raw HTML `<table>` tags or deeply nested lists inside table cells.
<!-- @endif -->
