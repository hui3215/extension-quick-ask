# Privacy Policy — AI Chat (QuickAsk)

**Last Updated:** December 2026  
**Publisher:** Springhui  
**Package Identity:** `Springhui.AIChatQuickAsk`  
**Repository:** https://github.com/hui3215/extension-quick-ask

---

## English

### 1. Overview
**AI Chat (QuickAsk)** is an open-source extension for Microsoft PowerToys Command Palette. We respect your privacy and designed this application to follow a **local-first, zero-telemetry** architecture.

### 2. Data We Do NOT Collect
The publisher (`Springhui`) does **not** collect, store, sell, or transmit any of your personal data, chat history, API keys, usage analytics, advertising identifiers, or crash telemetry to any developer-controlled server.

### 3. Local Data Storage & Security
All user data created or managed by the extension is stored exclusively on your local Windows device (under your local user application data directory):
- Chat sessions, conversation messages, prompt templates, long-term memories, Todo items, AI tool settings, and token usage statistics are stored locally in a SQLite database.
- User-provided API keys (for AI model providers and optional web search engines) are encrypted at rest using **Windows DPAPI (`DataProtectionScope.CurrentUser`)**, bound to your current Windows user account.
- Image and text attachments added to chats are stored only in your local user data directory.
- Mermaid diagrams and block math formulas are rendered **100% offline locally** using a native Windows Direct2D + DirectWrite engine (`localOnly` by default, with zero WebView) and are never sent to external rendering services unless you explicitly opt in via extension settings.

### 4. Third-Party Services & Outbound Network Requests
Because this extension connects you to AI models and optional web search tools, it makes outbound network requests **only** when triggered by your actions and **only** to services you configure or enable:
- **AI Model Providers**: Prompts, selected context/memory snippets, and attachments are sent directly from your device to the AI provider endpoint you configured (e.g., OpenAI, Anthropic, DeepSeek, Google Gemini, Zhipu GLM, OpenRouter, SiliconFlow, Volcengine Ark, local Ollama, or a custom compatible API endpoint).
- **Optional Web Search & Webpage Fetch Tools**: When enabled by the user, search queries or user-requested URLs are sent directly to the chosen search provider or target webpage. These tools can be disabled individually at any time in the extension's Tool Configuration page.

Data sent to third-party AI or search providers is governed by those respective providers' privacy policies.

### 5. Permissions
- **`internetClient`**: Required to communicate with user-configured AI provider APIs and optional web search endpoints.
- **`runFullTrust`**: Required by the PowerToys Command Palette out-of-process COM extension architecture to run the local SQLite database, Windows DPAPI encryption, clipboard/file attachment helpers, and native Direct2D off-screen diagram/formula rendering.

### 6. Data Retention & Deletion
You have full control over your local data at all times. You can delete individual items (messages, sessions, memories, todos, API keys) within the extension, clear all sessions, or uninstall the extension and remove its local data directory under `%LOCALAPPDATA%`.

### 7. Contact
If you have any questions about this Privacy Policy, please open an issue on GitHub:  
https://github.com/hui3215/extension-quick-ask/issues

---

## 简体中文

### 1. 概述
**AI Chat (QuickAsk)** 是一款开源的 Microsoft PowerToys Command Palette 扩展。本应用遵循 **纯本地优先、零遥测** 原则，尊重并保护你的隐私。

### 2. 我们不收集任何数据
开发者（`Springhui`）**不会**收集、上传、存储或出售你的任何个人信息、对话记录、API 密钥、设备信息或使用遥测数据，也不存在任何开发者自建中转服务器。

### 3. 本地存储与加密安全
扩展产生的所有数据均仅保存在你本机的 Windows 用户数据目录下：
- 对话历史、快捷提示词模板、长期记忆、待办清单、AI 工具配置及 Token 用量统计全部存储于本机 SQLite 数据库；
- 你配置的云端模型 API Key 与搜索引擎 API Key 均通过 **Windows DPAPI（`DataProtectionScope.CurrentUser`）** 加密保存，仅当前 Windows 账户可解密；
- 对话附件仅存储在本机应用数据目录；
- Mermaid 图表与块级数学公式默认采用 `localOnly` 纯本地原生 Direct2D + DirectWrite 离线渲染（零 WebView），除非你在设置中主动切换在线模式，否则绝不外发图表源码。

### 4. 第三方服务与网络请求
扩展仅在你主动发起操作时，向你自行配置或启用的第三方服务直连发起请求：
- **AI 模型服务商**：提问内容、所选上下文/记忆与附件仅直接发送至你配置的模型接口（如 OpenAI、Anthropic、DeepSeek、Google Gemini、智谱 GLM、本地 Ollama 或自定义网关）；
- **可选联网搜索与网页抓取工具**：仅在你启用并触发时，向对应搜索引擎或目标网页发起请求；你可随时在「工具配置」页面单独关闭任意工具。

上述第三方服务对数据的处理受对应服务商的隐私政策约束。

### 5. 权限说明
- **`internetClient`**：用于访问你自行配置的 AI 模型接口与可选联网搜索服务；
- **`runFullTrust`**：PowerToys Command Palette 进程外 COM 扩展运行所需，用于本地 SQLite 读写、DPAPI 密钥加密、剪贴板/文件附件读取及原生 Direct2D 离线图表/公式渲染。

### 6. 数据删除与控制
你可随时在扩展内删除单条记录、API 密钥或清空全部会话，也可在卸载扩展后手动删除 `%LOCALAPPDATA%` 下对应的本地数据目录。

### 7. 联系方式
如对本隐私政策有任何疑问，请通过 GitHub Issues 联系：  
https://github.com/hui3215/extension-quick-ask/issues
