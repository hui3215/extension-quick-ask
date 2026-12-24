<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="ExtensionQuickAsk/Assets/Icons/ai-chat-dark.svg" />
  <source media="(prefers-color-scheme: light)" srcset="ExtensionQuickAsk/Assets/Icons/ai-chat-light.svg" />
  <img alt="AI Chat (QuickAsk) Logo" src="ExtensionQuickAsk/Assets/Icons/ai-chat-light.svg" width="84" height="84" />
</picture>

# AI Chat (QuickAsk)

**为 Windows PowerToys Command Palette 打造的键盘优先、多模型流式 AI 对话扩展**

[![CI](https://img.shields.io/github/actions/workflow/status/hui3215/extension-quick-ask/ci.yml?branch=main&style=flat-square&logo=githubactions&logoColor=white&label=CI)](https://github.com/hui3215/extension-quick-ask/actions/workflows/ci.yml)
[![Microsoft Store](https://img.shields.io/badge/Microsoft%20Store-9P0ZSNLPRP65-0078D4?style=flat-square&logo=microsoftstore&logoColor=white)](https://apps.microsoft.com/detail/9P0ZSNLPRP65)
[![Release](https://img.shields.io/github/v/release/hui3215/extension-quick-ask?style=flat-square&logo=github&label=Release)](https://github.com/hui3215/extension-quick-ask/releases)
[![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=flat-square&logo=windows&logoColor=white)](#quick-start)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)](#build)
[![PowerToys CmdPal](https://img.shields.io/badge/PowerToys-Command%20Palette-0067C0?style=flat-square)](#quick-start)
[![Architecture](https://img.shields.io/badge/Arch-x64%20%7C%20ARM64-2EA043?style=flat-square)](#build)
[![Storage](https://img.shields.io/badge/Storage-SQLite%20WAL%20%2B%20FTS5-003B57?style=flat-square&logo=sqlite&logoColor=white)](#architecture)
[![Security](https://img.shields.io/badge/Secrets-Windows%20DPAPI-D97706?style=flat-square)](#settings)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue?style=flat-square)](LICENSE)

[✨ 核心特性](#features) · [🚀 快速开始](#quick-start) · [🧩 指令与快捷路由](#commands) · [⌨️ 快捷键一览](#shortcuts) · [⚙️ 配置与隐私](#settings) · [🏗️ 项目架构](#architecture) · [🛠️ 构建与开发](#build)

</div>

---

## 📖 简介

**AI Chat (QuickAsk)** 是一款运行于 [PowerToys Command Palette](https://learn.microsoft.com/windows/powertoys/command-palette/overview)（CmdPal）的原生 AI 对话扩展。它以独立进程 COM 服务与 MSIX 形态深度集成至 Windows 桌面工作流，让你无需切换浏览器或独立客户端，呼出面板即可打字提问、附带剪贴板文本/截图/网页正文，并在隐藏面板后继续于后台流式生成。

> [!TIP]
> 在任意场景下呼出 Command Palette 后，直接输入问题即可通过 **全局 Fallback** 发起 AI 提问，或进入 **「快速提问 · AI Chat」** 使用 `Tab` 补全斜杠模板与 `@服务商` 路由。

---

<a id="features"></a>
## ✨ 核心特性

### ⚡ 键盘优先的极速交互
- **零门槛发起提问**：支持主面板全局 Fallback 兜底提问与专用极速提问台，打开即打字、回车即流式输出。
- **智能剪贴板联动**：`Ctrl+Enter` 一键附带剪贴板文本或截图提问；当剪贴板为单条 `http/https` 链接时，自动识别并提供**抓取网页正文并总结**入口。
- **多行输入与多模态附件**：`Ctrl+L` 随时切换至 Adaptive Card 表单，支持粘贴多段代码、上传图片（PNG/JPG/WEBP/GIF/BMP，单张上限 8 MB）及常见文本/代码/日志/配置文档（单文件上限 120 KB），多模态图片自动持久化以便多轮上下文回溯。
- **即用即走体验**：支持「复制回复/代码块后自动隐藏面板」回到原工作窗口，同时完整保留会话现场。

### 🌐 多平台与自定义网关支持
- **5 大内置服务商**：原生支持 **OpenAI / 兼容接口**、**Anthropic (Claude)**、**DeepSeek**、**Google Gemini**、**智谱 GLM (ZhipuAI)**。
- **6 种自定义预设一键接入**：内置 **Ollama（本地模型免 API Key）**、**OpenRouter**、**SiliconFlow（硅基流动）**、**火山方舟（Volcengine Ark）**、**自定义 OpenAI 兼容网关**（OneAPI / NewAPI / LiteLLM / vLLM 等）及 **自定义 Anthropic 兼容网关**。
- **开箱即用的本地引导**：首次使用未配置云端 API Key 时，支持**一键探测本地 Ollama**（`http://localhost:11434/v1`）并自动导入本机全部模型。
- **完善的模型管理**：支持自定义 Base URL、自定义请求头、`@别名`、连通性测试、远程拉取模型列表以及单模型启用状态 / 上下文窗口 / 视觉 / 推理能力标记。

### 🔄 后台持续生成与 Dock 状态栏联动
- **无感后台流式生成**：关闭或切换 Command Palette 后，AI 流式请求仍在后台持续执行并实时落盘；进程意外中断后启动自动恢复状态。
- **Command Palette Dock 状态栏**：实时展示空闲、生成中（已输出字数与耗时）、未读新回复、已暂停、异常及多任务并发统计；支持在 Dock 右键一键停止单个或全部后台任务，亦可将**任意单个会话固定（Pin）到 Dock**。
- **断点续传与桌面通知**：停止生成后完整保留已输出片段，按 `Ctrl+Shift+G` 自动衔接上下文继续输出；后台完成或异常时可触发原生 Windows 桌面通知（支持全部通知 / 仅异常 / 静音策略）。
- **推理模型思考链支持**：原生流式展示深度思考过程（Reasoning Content），正文输出或完成后支持自动折叠，`Ctrl+Shift+T` 一键展开/收起。

### 🎨 原生 ChatGPT 版式、Fluent 代码卡片、数学公式与零 WebView Mermaid 引擎
- **ChatGPT 网页版式 + Fluent 2 原生渲染**：基于 `Markdig` AST 编译为 Adaptive Card 1.5，内置 Markdown 归一化（统一 `\( \)`/`\[ \]` 公式分隔符、中文软换行拼接、行内公式 Unicode 转换）、强制安全链接白名单（仅允许 `http`/`https`/`mailto`）、Fluent 折叠思考面板与联网引用来源标签按钮。
- **Fluent 代码卡片与 29 种语言语法高亮**：采用 Fluent Caption 顶栏、Visual Studio 2022 非粗体语义配色与 24 行长代码一键折叠展开，支持直接划选与单卡片一键复制；多代码块回复可通过 `Ctrl+Shift+B` 筛选预览。
- **原生块级数学公式排版**：集成 `CSharpMath.Rendering` 并直接桥接至 Direct2D 矢量路径，离线输出高清 LaTeX 公式 PNG（原生支持 `\text{中文}`），无需 SkiaSharp 或浏览器内核。
- **100% 原生 Direct2D Mermaid 引擎（零 WebView）**：完全移除 WebView2 与 `mermaid.min.js`，基于 Direct2D + DirectWrite + WIC 原生实现 **Mermaid 13.0.0 全部 35 种官方图表类型（含 ZenUML）**，跟随 Windows 强调色与深浅主题自动适配 Fluent 风格，支持配置指令白名单与默认开启的**宽松模式**（自动修复大模型常见语法小错误），默认 `localOnly` 零外发。

### 🧠 长期记忆（Long-Term Memory）、上下文管控与全文检索
- **纯本地长期记忆库（SQLite + FTS5）**：支持常驻置顶层与按需相关性层两级召回，严格受单次注入条数（默认 8 条）与字符预算（默认 1200 字）护栏管控，零额外网络延迟；支持单会话级开关、`/mem <内容>` 零消耗速记、`Ctrl+Shift+M` 会话内 AI 一键提炼去重以及 JSON 备份导入导出。
- **Token 与窗口可视化**：实时展示当前有效轮数、真实/估算 Token（含 Input / Output / Cached Tokens）、记忆命中条数及模型上下文占用比例。
- **上下文重置与智能摘要压缩**：支持插入**新上下文分割线**（`Ctrl+Shift+N`）或一键调用模型**智能压缩历史为前情摘要**（`Ctrl+Shift+U`），在保留完整本地记录的同时大幅节省 Token。
- **SQLite WAL + FTS5 全文搜索**：毫秒级检索会话标题、模型与历史消息正文；长会话默认仅渲染最近 N 轮保障打开速度，支持倒序分页浏览全部历史与单轮精读。
- **会话编辑与 Markdown 导出**：支持编辑上轮提问并重发（`Ctrl+E`）、重新生成（`Ctrl+R`）、置顶（`Ctrl+P`）、重命名/归档（`F2`），以及导出至 `文档\QuickAskExports\*.md` 或一键复制整段对话 Markdown。

### ✅ AI 赋能 Todo 待办与原生对话工具调用
- **自然对话直接操控 Todo（全协议 Tool Calling）**：原生接入 OpenAI Chat Completions / Responses API、Anthropic Claude 与 Google Gemini 的 Function Calling 能力，在任意 AI 对话中直接说“明天下午两点建个开会的高优待办”“查一下我今天的待办”“把评审架构那个待办标成完成”即可由 AI 自动调用 `create_todo` / `search_todos` / `complete_todo` / `update_todo` 执行真实本地操作（对不支持 tools 的旧模型自动降级，绝不中断对话）。
- **自然行内极速录入**：在「AI 待办清单 · Todo」搜索框或任意提问入口通过 `/todo` 支持 `!高` / `!紧急` / `!p1~p3` 优先级、`#工作` 分类标签以及 `@今天` / `@明天 14:00` / `@yyyy-MM-dd` 截止与提醒解析，回车即入库并清空搜索框连续录入。
- **AI 双向深度联动**：选中待办按 `Ctrl+Enter` 一键让 AI 结合备注与长期记忆拆解执行步骤；在任意 AI 会话中按 `Ctrl+Shift+L` 优先零消耗提取回复中的 `- [ ]` 待办清单（无显式列表时自动回退 AI 智能提取）；支持一键让 AI 规划今日待办优先级。
- **本地到期桌面提醒**：内置轻量后台定时扫描，到期时弹出原生 Windows 桌面通知（遵守全局静音与通知策略）。

### 📊 全插件可视化 Token 用量统计看板（自研轻量化 Canvas 图表控件）
- **全插件独立持久化账本**：独立 `TokenUsageRecords` 账本聚焦整个插件维度，统一记录日常对话、工具调用、断点续传、重生成、摘要压缩、记忆提炼与待办提取的全部消耗；删会话绝不丢统计，无上游 Usage 时自动本地估算兜底并明确标注，首次升级自动幂等回填历史用量。
- **自研零 WebView 类 ECharts Canvas 图表控件**（`ExtensionQuickAsk.Core/Charts/`）：基于 Windows 原生 2D Canvas 引擎零外部依赖构建，无需启动 Chromium/WebView2 进程，毫秒级同步绘制 2x 高分屏透明圆角图表（支持日历热力图、多模型三阶堆叠柱状图、平滑渐变面积折线图、横向排行条形图与环形饼图）。
- **直达全宽可视化仪表盘**：选择独立顶层命令「AI Token 用量统计」（可 Pin 到 Dock）后**直接进入全宽可视化看板**，无列表页冗余跳转：
  - **活跃度总览**：单行 5 列竖向分隔指标卡，实时汇总全插件「累计 Token 数」「峰值 Token 数」「累计使用时长」「当前连续天数」「最长连续天数」；
  - **Token 活动热力图**：支持一键切换 `每日`（52 周 × 7 天蓝阶贡献热力图 + 1月~12月轴 + VisualMap 图例）、`每周`（52 周柱状热度图）与 `累计`（平滑单调样条渐变面积折线图）；
  - **用量趋势与多模型分组对比**：支持 `近 7 日 / 近 30 日` 切换，展示「Cache 命中率」「Token 总数」「日均 Token」3 张同比涨跌卡片，以及带彩色矢量勾选图例与实时模型开关的**多模型三阶堆叠并列柱状图**（深色缓存 / 中色输入 / 浅色输出），并支持 `Ctrl+Shift+C` 一键复制 Markdown 报告与导出 `.md` / `.csv` 账单。

---

<a id="commands"></a>
## 🧩 指令与快捷路由

在「快速提问 · AI Chat」或主面板 Fallback 搜索框中，均支持组合使用 **斜杠模板** 与 **`@服务商` 路由**（顺序不限，支持按 `Tab` 自动补全）：

### 内置斜杠模板

| 指令 | 说明 | 行为特性 |
| :--- | :--- | :--- |
| `/tr`（或 `tr`） | **中英互译与润色** | 自动识别语言进行专业技术/商务互译，保留术语与 Markdown 结构 |
| `/fix` | **排查报错与修复代码** | 直接定位错误根因并输出最小化、可运行的修复代码 |
| `/sum` | **结构化要点总结** | 结论先行、分层提炼核心信息与行动建议 |
| `/code` | **编写高质量代码** | 输出精简可运行实现、边界说明与最佳实践 |
| `/explain` | **清晰拆解原理** | 由浅入深拆解概念、底层机制与常见误区 |
| `/clip`（或 `clip`） | **结合剪贴板内容提问** | 自动附带当前剪贴板文本或截图一并发送 |
| `/mem` / `/remember` | **长期记忆速记与直达** | 带正文回车零消耗本地入库，无参数回车直达「AI 长期记忆库」 |
| `/todo` | **待办自然速记与直达** | 支持 `!高`/`!紧急`/`#分类`/`@明天 14:00` 零延迟入库，无参数回车直达「AI 待办清单」 |

> [!NOTE]
> 在 **「管理快捷提示词模板库」** 中，你可以随时新增 `/pr`、`/sql`、`/commit` 等自定义斜杠指令，并为其绑定专属 System Prompt、默认服务商/模型以及是否默认附带剪贴板。

### `@服务商` 临时路由

| 路由前缀 | 目标平台 |
| :--- | :--- |
| `@openai` / `@gpt` | OpenAI / 兼容接口 |
| `@claude` / `@anthropic` | Anthropic (Claude) |
| `@ds` / `@deepseek` | DeepSeek |
| `@gemini` | Google Gemini |
| `@glm` / `@zhipu` | 智谱 GLM (ZhipuAI) |
| `@<自定义别名>` | 任意已启用的自定义服务商（如 `@ollama`、`@or`、`@sf`、`@ark`） |

**组合用法示例：**

```text
@ds /fix NullReferenceException in AsyncStreamReader.ReadAsync
@claude /tr 请帮我润色这段架构设计文档
@ollama /explain SQLite WAL 模式的并发读写机制
/clip 帮我解释这张报错截图里的根因
```

---

<a id="shortcuts"></a>
## ⌨️ 快捷键一览

### 提问与全局导航

| 快捷键 | 功能 |
| :--- | :--- |
| `Enter` | 立即发送提问 / 打开选中会话或操作 |
| `Tab` | 在快速提问页补全 `/指令` 与 `@服务商` |
| `Ctrl + Enter` | 结合当前剪贴板（文本 / 截图 / 网页链接）提问，或在会话内执行次要快捷操作 |
| `Ctrl + L` | 切换至多行输入与文件 / 图片附件表单 |
| `Ctrl + N` | 发起新的快速提问（当前会话安全保留在后台与历史） |
| `Ctrl + M` | 切换默认模型 / 切换当前会话模型 |
| `Ctrl + Shift + P` | 打开「AI 模型与 API 配置」 |

### 会话阅读、复制与上下文控制

| 快捷键 | 功能 |
| :--- | :--- |
| `Ctrl + Shift + C` | 复制最新一条 AI 回复的完整 Markdown |
| `Ctrl + Shift + K` | 复制最新回复中的最后一个代码块 / Mermaid 源码 |
| `Ctrl + Shift + B` | 打开代码块选择器（当回复包含 ≥ 2 个代码块时） |
| `Ctrl + Shift + S` | 停止当前正在流式生成的回复并保留已输出片段 |
| `Ctrl + Shift + G` | 从暂停位置继续生成 |
| `Ctrl + Shift + T` | 展开 / 收起推理模型的深度思考过程 |
| `Ctrl + E` | 编辑上一条提问并重新发送 |
| `Ctrl + R` | 使用当前模型重新生成上一条回复 |
| `Ctrl + H` | 浏览全部历史消息（分页懒加载与关键词检索） |
| `Ctrl + Shift + N` | 从此处开启新上下文（插入分割线，保留本地历史） |
| `Ctrl + Shift + U` | 智能压缩历史对话为前情摘要并开启新上下文 |
| `Ctrl + Shift + M` | 从当前对话 AI 提炼长期记忆（自动去重入库） |
| `Ctrl + Shift + L` | 从当前对话提取 Todo（零消耗 `- [ ]` 优先，自动 AI 回退） |
| `F2` | 重命名会话 / 归档临时快速提问 |
| `Ctrl + P` | 置顶 / 取消置顶会话（在记忆库为常驻置顶，在待办页为轮换优先级） |
| `Ctrl + D` | 记忆库启用/停用记忆；待办页切换「进行中 / 待办」状态 |
| `Ctrl + Delete` | 彻底删除当前条目 / 会话 / 重置统计（均含二次确认） |

---

<a id="settings"></a>
## ⚙️ 配置与隐私安全

### 安全与本地隐私设计

> [!IMPORTANT]
> - **API Key 加密存储**：所有云端服务商 API Key 均通过 Windows **DPAPI (`DataProtectionScope.CurrentUser`)** 加密后保存在本地 SQLite 数据库中，仅当前 Windows 用户可解密，界面仅展示脱敏提示（如 `sk-••••abcd`）。
> - **Mermaid 零外发（零 WebView）**：默认采用 `localOnly` 模式，通过原生 Direct2D + DirectWrite 离线渲染全部 35 种 Mermaid 图表，不会向任何外部服务器发送图表源码，也无需安装 WebView2 Runtime。
> - **纯本地数据存储**：对话历史、自定义模板、缓存与附件均存储在本地应用数据目录（`Utilities.BaseSettingsPath("ExtensionQuickAsk")`），无任何遥测或第三方中转收集（详见 [`PRIVACY.md`](PRIVACY.md)）。

<details>
<summary><b>📋 查看全部全局设置项（点击展开）</b></summary>

| 设置项 | 默认值 | 说明 |
| :--- | :--- | :--- |
| **默认 AI 服务商** | `OpenAI / 兼容接口` | 快速提问与新建会话的默认目标平台 |
| **默认 System Prompt** | 内置通用助手提示词 | 新会话未单独指定角色时自动使用 |
| **默认 Temperature** | `0.7` | 回复随机性控制（范围 `0.0 ~ 2.0`） |
| **请求超时时间（秒）** | `120` | 单次流式请求超时上限（`10 ~ 600` 秒） |
| **HTTP 代理地址** | 留空（系统网络） | 可选代理，例如 `http://127.0.0.1:7890` |
| **上下文携带最大轮数** | `10` | 每次请求最多携带最近 K 轮有效对话（`1 ~ 100`） |
| **对话页默认渲染最近轮数** | `8` | 打开长会话时仅渲染最近 N 轮保障响应速度（`1 ~ 50`） |
| **流式刷新节流间隔（毫秒）** | `100` | 合并高频 SSE Token 刷新防止界面抖动（`50 ~ 300` ms） |
| **后台任务完成/异常桌面通知** | 开启（`all`） | 可选「完成与异常均通知 / 仅异常通知 / 静音」，支持静音弹出 |
| **复制回复/代码块后自动隐藏面板** | 开启 | 复制后自动隐藏面板回到原窗口 |
| **推理模型完成后自动折叠思考链** | 开启 | 正文输出或完成后自动折叠思考过程 |
| **Mermaid 图表渲染隐私策略** | `localOnly` | 支持仅本地离线 / 本地优先在线回退 / 仅在线 / 关闭 |
| **启用 AI 长期记忆（Memory）** | 开启 | 自动按预算召回常驻与相关长期记忆注入会话上下文 |
| **单次对话最大注入记忆条数** | `8` | 每次请求最多注入记忆条数（`1 ~ 30`） |
| **单次对话最大注入记忆字符数** | `1200` | 每次注入记忆的字符预算上限（`200 ~ 6000`） |
| **启用待办到期桌面提醒** | 开启 | 后台每分钟扫描到期提醒并弹出原生 Windows 通知 |
| **在 AI 对话中启用 Todo 工具调用** | 开启 | 允许 AI 通过 Function Calling 在对话中创建、检索、更新与完成本地待办 |
| **在 Token 统计页显示参考费用估算** | 开启 | 基于本地单价表计算参考 USD 费用（支持按模型自定义单价） |

</details>

<details>
<summary><b>🎨 查看内置语法高亮支持的 29 种语言（点击展开）</b></summary>

- **编程语言（14）**：`C#`、`JavaScript / JSX`、`TypeScript / TSX`、`Python`、`Rust`、`Go`、`C / C++`、`Java`、`Kotlin`、`Swift`、`Dart`、`PHP`、`Ruby`、`Lua`
- **Web / 数据 / 运维（15）**：`JSON / JSONC`、`XML / HTML / XAML / SVG / Vue`、`CSS / SCSS / Less`、`SQL`、`Bash / Shell`、`PowerShell`、`YAML`、`INI / TOML`、`Dockerfile`、`Makefile`、`Diff / Patch`、`Markdown`、`GraphQL`、`Protobuf`、`HTTP`

</details>

---

<a id="quick-start"></a>
## 🚀 快速开始

### 环境要求

- **操作系统**：Windows 10 版本 2004（Build `19041`）或 Windows 11（支持 `x64` / `ARM64`）
- **宿主应用**：已安装并启用 [Microsoft PowerToys](https://github.com/microsoft/PowerToys) 中的 **Command Palette**（零 WebView2 依赖）

### 安装方式

> [!IMPORTANT]
> PowerToys Command Palette 仅通过 Windows `AppExtensionCatalog("com.microsoft.commandpalette")` 发现扩展，因此必须通过 **MSIX** 形态安装（自包含 `.NET 10` 运行时，无需额外安装依赖）。

- **方式一：从 Microsoft Store 或 WinGet 安装（推荐，免证书、自动更新）**
  - **Microsoft Store 网页 / 客户端直达**：打开 [AI Chat (QuickAsk) — Microsoft Store](https://apps.microsoft.com/detail/9P0ZSNLPRP65) 点击安装；
  - **WinGet 命令行安装**：
    ```powershell
    winget install 9P0ZSNLPRP65
    ```
  - 安装完成后，呼出 **PowerToys Command Palette** 并执行 **`Reload`**（重新加载扩展）即可使用。
- **方式二：从 GitHub Releases 下载 MSIX 一键安装（侧载）**
  1. 前往 [Releases](https://github.com/hui3215/extension-quick-ask/releases) 下载对应架构的 `ExtensionQuickAsk-<version>-x64.msix`（或 `-arm64.msix`）以及同版本的 `ExtensionQuickAsk.cer` 和 `Install-ExtensionQuickAsk.ps1` 到同一目录。
  2. 在该目录运行：
     ```powershell
     powershell -ExecutionPolicy Bypass -File .\Install-ExtensionQuickAsk.ps1
     ```
  3. 呼出 **PowerToys Command Palette** 并执行 **`Reload`**（重新加载扩展）即可加载。
- **方式三：手动信任证书并双击安装 MSIX**
  双击 `ExtensionQuickAsk.cer` 安装至「本地计算机 → 受信任的根证书颁发机构」（自签名版本仅需一次），随后双击 `.msix` 点击安装，最后在 Command Palette 中执行 `Reload`。
- **方式四：从源码通过 Visual Studio MSIX 部署**（见下方「[从源码构建与部署](#build)」；Microsoft Store 半自动发版与 WinGet 完整手册见 [`docs/winget-release.md`](docs/winget-release.md)）。

### 首次配置流程

1. 完成扩展部署后，呼出 **Command Palette**，执行 `Reload`（重新加载扩展）。
2. 在面板中选择 **「AI 模型与 API 配置」**（或进入「快速提问 · AI Chat」点击新手引导）：
   - **云端模型**：选择对应平台（如 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM），填入 API Key（DPAPI 加密保存），点击 **测试连通性** 或 **自动获取模型列表**。
   - **本地离线模型**：启动本机 [Ollama](https://ollama.com) 后，点击 **「一键探测并接入本地 Ollama」** 即可免密钥自动导入本地模型。
3. （可选）在 Command Palette 的 Dock 设置中启用 **「AI 对话状态栏」**，实时查看后台流式生成进度与未读回复。

---

<a id="architecture"></a>
## 🏗️ 项目架构

本项目采用清晰的分层设计，将与 UI/宿主无关的核心业务完全解耦至 `ExtensionQuickAsk.Core`，并全面支持 `.NET 10` Trimming 与 AOT 分析器校验。

```mermaid
flowchart TB
    Host["PowerToys Command Palette Host"]

    subgraph ExtGroup["ExtensionQuickAsk (UI & COM Host Layer)"]
        Provider["ExtensionQuickAskCommandsProvider<br/>TopLevel · Fallback · DockBand"]
        Pages["Pages<br/>QuickAskLauncher · ChatSession · SessionsList<br/>MemoriesList · TodoList · TokenUsageStats<br/>ActiveTasks · ProviderConfig · PromptTemplates"]
        Dock["AiChatDockManager<br/>Dock 状态栏实时联动"]
        HostServices["Host Services<br/>NativeFilePicker · ClipboardInspection<br/>DesktopNotification · GlobalHotkey"]
    end

    subgraph CoreGroup["ExtensionQuickAsk.Core (Domain & Services)"]
        TaskMgr["ChatTaskManager<br/>并发后台流式调度 · 断点续传 · 摘要压缩"]
        Catalog["ModelCatalogService<br/>远程 YAML 模型目录 · 三级缓存 · 推断规则"]
        Providers["AI Providers<br/>OpenAI · Anthropic · DeepSeek · Gemini · Zhipu · Custom"]
        Render["Native Rendering Engine (Zero WebView)<br/>AdaptiveMarkdownCompiler · Direct2D Canvas v2<br/>NativeMermaidEngine (35 Types) · NativeMathRenderer"]
        Storage["Persistence & Security<br/>SqliteChatRepository (WAL + FTS5)<br/>DpapiSecretProtector · AttachmentStorage"]
    end

    Remote["Cloud LLMs / Local Ollama"]

    Host <-->|Out-of-process COM / WinRT| ExtGroup
    ExtGroup --> CoreGroup
    Providers <-->|HTTPS SSE / Proxy| Remote
```

### 目录结构

```text
ExtensionQuickAsk/
├── .github/workflows/                 # CI（YAML Schema 校验 + 构建测试 + Release 打包 + WinGet 更新）
├── catalog/
│   ├── models.yaml                    # 唯一远程模型目录（内置厂商、自定义预设、能力/价格与推断规则）
│   ├── models.schema.json             # JSON Schema（Draft 2020-12）结构定义
│   └── validate_catalog.py            # 本地与 CI 校验脚本
├── docs/
│   └── winget-release.md              # WinGet 发版与维护完整手册
├── ExtensionQuickAsk/                 # Command Palette 宿主扩展（MSIX 自包含打包 + WinRT COM Server）
│   ├── Assets/
│   │   └── Icons/                     # 深浅主题自适应 SVG 图标集
│   ├── Commands/                      # 全局 Fallback 快捷提问命令
│   ├── Dock/                          # Command Palette Dock 状态栏管理
│   ├── Pages/                         # 各类 ListPage / ContentPage、Fluent 卡片表单与渲染调试台
│   ├── Services/                      # 剪贴板监听、文件选择器、快捷键、桌面通知
│   ├── Settings/                      # 扩展全局设置（JsonSettingsManager）
│   ├── AppServices.cs                 # 依赖组装与生命周期管理
│   ├── Package.appxmanifest           # MSIX 与 CmdPal 扩展清单
│   ├── build-msix.ps1                 # 双架构自包含 MSIX 构建与签名脚本
│   └── Install-ExtensionQuickAsk.ps1  # MSIX 证书信任与一键安装脚本
├── ExtensionQuickAsk.Core/            # 核心业务逻辑库（无 UI 依赖，可独立测试）
│   ├── Catalog/                       # AOT 安全 YAML 子集解析器、模型目录服务与三级回退缓存
│   ├── Models/                        # 会话、消息、服务商、可空覆盖式模型配置与提示词模板模型
│   ├── Providers/                     # 5 大内置平台 + OpenAI/Anthropic/Gemini 协议适配与 SSE 流式解析
│   ├── Security/                      # Windows DPAPI 密钥加密保护
│   ├── Services/                      # 任务调度、上下文构建、网页抓取、语法高亮引擎、Mermaid 缓存、导出
│   ├── Storage/                       # SQLite WAL + FTS5 Schema 初始化与仓储实现
│   └── Utilities/                     # SSE 流读取器
├── ExtensionQuickAsk.Tests/           # xUnit 单元测试套件（覆盖调度、高亮、DPAPI、SQLite 性能、SSE、网页抓取等）
└── LICENSE                            # MIT 开源许可证
```

---

<a id="build"></a>
## 🛠️ 从源码构建与部署

### 开发依赖

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Visual Studio 2022 / 2026](https://visualstudio.microsoft.com/)（可通过根目录 [`.vsconfig`](.vsconfig) 一键导入工作负载，需包含 Windows 11 SDK `10.0.26100` 与 Windows App SDK 支持）

### 命令行构建与测试

```powershell
# 1. 还原依赖（x64）
dotnet restore ExtensionQuickAsk.sln -p:Platform=x64

# 2. 编译 Debug 版本
dotnet build ExtensionQuickAsk.sln -c Debug -p:Platform=x64 --no-restore

# 3. 运行全部单元测试
dotnet test ExtensionQuickAsk.Tests\ExtensionQuickAsk.Tests.csproj -c Debug -p:Platform=x64 --no-build --verbosity normal

# 4. 编译 Release 版本（启用 Trimming 与 AOT 分析器）
dotnet build ExtensionQuickAsk.sln -c Release -p:Platform=x64 --no-restore
# 如需 ARM64：
dotnet build ExtensionQuickAsk.sln -c Release -p:Platform=ARM64
```

### 部署到 PowerToys Command Palette

> [!IMPORTANT]
> Command Palette 扩展需要通过 MSIX 注册才能被宿主发现，仅执行 **Build** 不会注册扩展，请务必执行 **Deploy**。

1. 使用 Visual Studio 打开 `ExtensionQuickAsk.sln`，选择目标平台（`x64` 或 `ARM64`）。
2. 在菜单栏执行 **生成 (Build) → 部署解决方案 (Deploy Solution)**（调试时直接按 `F5` 启动，输出窗口 `Ctrl+Alt+O` 可查看日志）。
3. 呼出 **PowerToys Command Palette**，输入并执行 `Reload`（`Reload Command Palette extensions`），即可看到 **AI Chat（快捷 AI 对话）**。

> [!TIP]
> 在 Debug 模式下重新编译前，项目已自动配置 MSBuild 目标结束残留的 `ExtensionQuickAsk.exe` COM 服务进程，避免 `bin/` 文件占用锁定。

---

## 📦 远程模型目录（Model Catalog）与模型管理

QuickAsk 使用仓库中的 [`catalog/models.yaml`](catalog/models.yaml) 作为统一的模型元数据来源（取代代码中的硬编码模型列表、能力、推理参数与参考价格），无需重新发版即可获取各厂商最新模型规格。

### 工作机制与三级回退

1. **双源远程拉取**：主源使用 `https://raw.githubusercontent.com/hui3215/extension-quick-ask/main/catalog/models.yaml`，失败时自动切换至 jsDelivr 镜像 `https://cdn.jsdelivr.net/gh/hui3215/extension-quick-ask@main/catalog/models.yaml`（单源 5 秒超时、512 KB 大小上限，支持全局代理配置）。
2. **三级回退保障**：**本地缓存**（扩展 `LocalState\ModelCatalog\models.yaml` + `meta.json`）→ **远程拉取** → **程序集内嵌快照**（构建时作为 `EmbeddedResource` 打包），确保离线、首次启动或远程配置损坏/版本不兼容时始终可用。
3. **非阻塞缓存策略（stale-while-revalidate）**：
   - 缓存 TTL 默认 **24 小时**，TTL 内零网络请求；
   - 过期后先立即返回现有缓存不阻塞 UI，后台携带 `If-None-Match` / `If-Modified-Since` 发起条件请求，收到 `304` 仅刷新时间戳；
   - 若远程目录的 `schemaVersion` 不兼容或 `minAppVersion` 高于当前客户端版本，自动忽略并继续使用本地缓存或内嵌快照。
4. **手动刷新**：在**服务商配置页**或**模型列表页**按 `Ctrl+R`（或点击「刷新模型目录」）可强制绕过 TTL 拉取最新目录，并通过 Toast 展示当前 `catalogVersion`。

### 只存覆盖项与生效优先级

用户配置（SQLite `ProviderConfigs.ModelsJson`）仅持久化**显式修改过的覆盖项**（`null` 表示跟随智能默认），生效优先级为：

> **用户自定义覆盖 ＞ 远程接口返回值（`/models`） ＞ 模型目录条目 ＞ 目录推断规则（`inferenceRules`） ＞ 全局兜底**

- 目录更新永远不会覆盖用户改过的参数或默认模型；目录新增模型以「未启用 / 推荐」状态出现；当前默认模型若被标为 `deprecated` 会在列表与详情面板中给出迁移提醒。
- 在**模型列表页**支持按名称 / 视觉 / 推理 / 已停用 / 上下文过滤，主命令 `Enter` 打开单模型配置页，支持 `Ctrl+D` 启用/停用、`Ctrl+E` 编辑、`Ctrl+Enter` 设为默认、`Ctrl+T` 单模型测试、`Ctrl+R` 刷新目录、`Ctrl+Delete` 删除手动添加模型。
- 单模型配置页支持「恢复为智能默认」一键清空覆盖项；推理等级按模型支持范围动态映射至 OpenAI `reasoning_effort` / Responses `reasoning.effort`、Anthropic Adaptive `output_config.effort` & Legacy `thinking.budget_tokens`、Gemini `thinkingConfig`（`thinkingLevel` / `thinkingBudget`）、DeepSeek 与智谱 GLM `thinking` 参数；发送请求时自动按生效上下文窗口截断历史并保证 `输入估算 + maxOutputTokens ≤ contextWindow`。

### 如何通过 PR 更新 `catalog/models.yaml`

欢迎社区直接提交 PR 更新最新模型信息：

1. 编辑 [`catalog/models.yaml`](catalog/models.yaml)：
   - 在对应厂商的 `models` 下新增或更新模型条目（`id`、`displayName`、`contextWindow`、`maxOutputTokens`、`supportsTemperature`、`capabilities`、`reasoning`、`pricing`、`deprecated`、`releasedAt`）。
   - 若需将旧模型标为弃用，请设置 `deprecated: true` 并附 `deprecatedNote` 迁移建议，**不要直接删除仍在被用户使用的旧模型条目**。
   - **YAML 注意事项**：`reasoning.levels` 或 `defaultLevel` 中若包含 `off`，请务必加双引号写作 `"off"`（避免 YAML 1.1 解析器将其识别为布尔值 `false`）。
   - 更新顶层 `catalogVersion`（日期版本号格式 `YYYY.MM.DD` 或 `YYYY.MM.DD.N`）。
2. 本地运行校验脚本确认语法、JSON Schema（[`catalog/models.schema.json`](catalog/models.schema.json)）与语义不变量全部通过：
   ```powershell
   python -m pip install pyyaml jsonschema
   python catalog/validate_catalog.py
   ```
3. 运行 `dotnet test ExtensionQuickAsk.Tests\ExtensionQuickAsk.Tests.csproj -c Debug -p:Platform=x64` 确保内嵌快照与解析测试全部通过，提交 PR 即可（CI 会自动执行 Schema 校验）。

---

## 🧪 持续集成与自动发布

仓库已配置完整的 GitHub Actions 流水线：
- **持续集成**（[`.github/workflows/ci.yml`](.github/workflows/ci.yml)）：在 `push` 和 `pull_request` 时自动在 `windows-latest` 上校验 `catalog/models.yaml` 语法与 JSON Schema，验证 `Debug (x64)` 构建、`ExtensionQuickAsk.Tests` 全量单元测试、`Release (x64 / ARM64)` 带 Trimming & AOT 分析器构建，以及双架构 MSIX 打包校验。
- **自动打包与微软商店半自动发布**（[`.github/workflows/release-extension.yml`](.github/workflows/release-extension.yml)）：推送版本标签（如 `0.3.0.0`，第 4 段保持 `0`）或手动触发时，自动执行单元测试、构建并签名 `x64` / `ARM64` 自包含 `.msix` 包（支持 `MSIX_CERT_BASE64` 正式签名证书，未配置时自动自签名并导出 `.cer` 与一键安装脚本）以及未签名的多架构商店合包 `Springhui.AIChatQuickAsk-<version>-Store.msixbundle`，发布 GitHub Release 并在 Actions Summary 中生成一键下载链接、Partner Center 直达入口与更新说明草稿。
- **WinGet 清单更新**（[`.github/workflows/update-winget.yml`](.github/workflows/update-winget.yml)）：配合受信任签名证书与仓库 Secret `WINGET_PAT` 自动向 `microsoft/winget-pkgs` 提交后续 MSIX 版本更新 PR（完整发版说明见 [`docs/winget-release.md`](docs/winget-release.md)）。

---

## 🤝 参与贡献

欢迎提交 Issue 或 Pull Request！

1. Fork 本仓库并创建你的特性分支（`git checkout -b feat/your-feature`）
2. 确保遵循仓库代码规范（启用了 `Microsoft.CodeAnalysis.NetAnalyzers` 与 `StyleCop.Analyzers`）
3. 为新增或修改的核心逻辑补充单元测试并确保 `dotnet test` 全部通过
4. 提交清晰的 Commit 信息并开启 Pull Request

---

## 📄 开源协议

本项目基于 [MIT License](LICENSE) 开源（Copyright © 2026 Springhui）。
