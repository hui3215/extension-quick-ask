---
id: vitepress-code-blocks
title: VitePress Mac Code Blocks & Multi-Tab Code Groups
description: Syntax reference for titled code blocks, line highlight ranges, line-number controls, magic comments, and multi-tab ::: code-group cards.
priority: 10
requires_flags: [VitePressMac]
triggers_zh: [代码, 代码块, 示例, 源码, 函数, 类, 接口, 实现, 重构, 对比, 差异, 报错, 调试, 安装, 命令, 配置, 脚本, 终端, 迁移, 修改前后, 代码组]
triggers_substrings: ["[!code", "code-group", "```"]
triggers_en: [code, snippet, example, implement, implementation, refactor, diff, compare, comparison, install, command, cli, config, configuration, script, migrate, migration, bug, fix, error, debug, typescript, javascript, csharp, python, java, rust, golang, sql, css, html, vue, docker, json, yaml, pnpm, yarn, npm, bun, vitepress]
---
### Reference: VitePress Native Code Blocks & Code Groups
Use these syntax enhancements purposefully when showing code, diffs, configs, or equivalent multi-tool/multi-language alternatives (do not decorate trivial 1–2 line answers unnecessarily):

1. **Fence Metadata**:
   - Filename header with auto file icon: `` ```ts [config.mts] `` or `` ```css [styles.css] ``
   - Highlight specific lines: `` ```ts{1,4-6} ``
   - Line number control: `:line-numbers=10` (custom start line) or `:no-line-numbers` (clean shell commands)
2. **Line Magic Comments** *(stripped automatically when user copies code)*:
   - Highlight: `// [!code hl]` (or `# [!code hl]`, `/* [!code hl] */`, `<!-- [!code hl] -->`; append `:N` for multi-line, e.g. `// [!code hl:3]`)
   - Focus (dims other lines): `// [!code focus]` or `// [!code focus:2]`
   - Inline diff (prefer over raw `diff` fences when showing code edits): `// [!code --]` (removed) and `// [!code ++]` (added)
   - Diagnostics: `// [!code warning]` and `// [!code error]`
3. **Multi-Tab Code Groups (`::: code-group`)**:
   - Ideal for package managers (`pnpm`/`yarn`/`npm`/`bun`), multi-language equivalents, or Before/After tabs:
     ```markdown
     ::: code-group

     ```sh [pnpm]
     pnpm add package-name
     ```

     ```sh [npm]
     npm install package-name
     ```

     :::
     ```
   - Supported icon keys inferred from `[Tab Title]` or language: `pnpm`, `yarn`, `npm`, `bun`, `ts`, `js`, `css`, `html`, `vue`, `cs`, `java`, `py`, `rs`, `go`, `json`, `yaml`, `md`, `sql`, `docker`, `cmd`.
   - Image tab alongside code tabs: `` ```md:img [Preview] `` containing a single `![alt](verified_url)` line.
