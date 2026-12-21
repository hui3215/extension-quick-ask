using System.Globalization;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Localization;

internal static partial class UiStrings
{
    // ProviderConfigListPage
    public static string ProvListName => AppLocalization.T("配置 AI 服务商与模型", "Configure AI Providers & Models");
    public static string ProvListTitle => AppLocalization.T("模型与 API 配置", "Models & API Config");
    public static string ProvListPlaceholder => AppLocalization.T(
        "选择 AI 平台配置密钥与模型，或添加自定义服务商与快捷模板…",
        "Select an AI provider to configure API keys and models, or add a custom provider…");
    public static string ProvTagMissingKey => AppLocalization.T("未配密钥", "No API Key");
    public static string ProvKeySaved(string hint) => AppLocalization.IsZh
        ? $"已安全加密保存 ({hint})"
        : $"Encrypted & saved ({hint})";
    public static string ProvKeyLocalEndpoint => AppLocalization.T("本地免密钥端点", "Local keyless endpoint");
    public static string ProvKeyNotConfigured => AppLocalization.T("尚未配置", "Not configured");
    public static string ProvDetailApiFormatLabel => AppLocalization.T("**API 格式**：", "**API Format**: ");
    public static string ProvDetailBaseUrlLabel => AppLocalization.T("**Base URL**：`", "**Base URL**: `");
    public static string ProvDetailEndpointLabel => AppLocalization.T("**请求端点**：`POST ", "**Endpoint**: `POST ");
    public static string ProvDetailProxyLabel => AppLocalization.T("**网络代理**：", "**Proxy**: ");
    public static string ProvDetailDefaultModelLabel => AppLocalization.T("**默认模型**：`", "**Default Model**: `");
    public static string ProvDetailDeprecatedWarning(string? note) => AppLocalization.IsZh
        ? (string.IsNullOrWhiteSpace(note)
            ? "> **弃用提醒**：当前默认模型已被标为弃用"
            : $"> **弃用提醒**：当前默认模型已被标为弃用（{note}）")
        : (string.IsNullOrWhiteSpace(note)
            ? "> **Deprecation Notice**: The current default model is marked as deprecated."
            : $"> **Deprecation Notice**: The current default model is marked as deprecated ({note}).");
    public static string ProvDetailQuickRoute(string alias) => AppLocalization.IsZh
        ? $"**快捷路由**：`@{alias} 你的问题`\n\n"
        : $"**Quick Route**: `@{alias} your question`\n\n";
    public static string ProvDetailApiKeyStatusLabel => AppLocalization.T("**API Key 状态**：", "**API Key Status**: ");
    public static string ProvDetailModelsHeading(int enabled, int total) => AppLocalization.IsZh
        ? $"**模型列表**（已启用 {enabled} / 共 {total} 个）：\n"
        : $"**Models** ({enabled} enabled / {total} total):\n";
    public static string ProvBadgeNotEnabledSuffix => AppLocalization.T(" · 未启用)\n", " · Disabled)\n");
    public static string ProvManageModelsTitle(int enabled, int total) => AppLocalization.IsZh
        ? $"管理模型列表（{enabled}/{total} 已启用）"
        : $"Manage Models ({enabled}/{total} enabled)";
    public static string ProvManageModelsSubtitle => AppLocalization.T(
        "查看与配置上下文、推理等级、视觉能力与启停开关",
        "Configure context window, reasoning effort, vision support, and enable/disable toggles");
    public static string ProvRefreshCatalogTitle => AppLocalization.T("刷新模型目录", "Refresh Model Catalog");
    public static string ProvRefreshCatalogNowName => AppLocalization.T("立即刷新模型目录", "Refresh Model Catalog Now");
    public static string ProvRefreshCatalogSubtitle(string ver) => AppLocalization.IsZh
        ? $"更新远程模型目录快照（当前 v{ver}）"
        : $"Update remote model catalog snapshot (current v{ver})";
    public static string ProvFetchModelsTitle => AppLocalization.T("从远程接口拉取模型", "Fetch Models from Remote API");
    public static string ProvFetchModelsSubtitle => AppLocalization.T(
        "从服务商 /models 接口拉取可用模型列表",
        "Fetch available models from the provider's /models endpoint");
    public static string ProvTestConnTitle => AppLocalization.T("测试 API 连通性", "Test API Connection");
    public static string ProvTestConnSubtitle => AppLocalization.T(
        "发送轻量探测请求并诊断 401/404/429/超时",
        "Send a lightweight probe request and diagnose 401/404/429/timeout errors");
    public static string ProvSetDefaultTitle => AppLocalization.T("设为默认服务商", "Set as Default Provider");
    public static string ProvSetDefaultToast(string displayName) => AppLocalization.IsZh
        ? $"已将 {displayName} 设为默认服务商"
        : $"Set {displayName} as default provider";
    public static string ProvSetDefaultSubtitle(string defaultModel) => AppLocalization.IsZh
        ? $"快速提问与新建会话将默认使用 {defaultModel}"
        : $"Quick Ask and new sessions will default to {defaultModel}";
    public static string ProvAddCustomTitle => AppLocalization.T("添加自定义服务商", "Add Custom Provider");
    public static string ProvDeleteCustomName => AppLocalization.T("删除自定义服务商", "Delete Custom Provider");
    public static string ProvDeleteCustomItemTitle => AppLocalization.T("删除此自定义服务商", "Delete This Custom Provider");
    public static string ProvDeleteCustomConfirmTitle(string displayName) => AppLocalization.IsZh
        ? $"确认删除自定义服务商「{displayName}」？"
        : $"Delete custom provider \"{displayName}\"?";
    public static string ProvDeleteCustomConfirmDesc => AppLocalization.T(
        "将永久移除该自定义服务商配置与密钥（历史对话记录保留）。",
        "Permanently removes this custom provider's settings and API key (chat history is kept).");
    public static string ProvConfirmDelete => AppLocalization.T("确认删除", "Confirm Delete");
    public static string ProvDeletedCustomToast(string displayName) => AppLocalization.IsZh
        ? $"已删除自定义服务商「{displayName}」"
        : $"Deleted custom provider \"{displayName}\"";
    public static string ProvSectionCustom => AppLocalization.T("自定义服务商", "Custom Providers");
    public static string ProvSectionBuiltIn => AppLocalization.T("内置 AI 服务商", "Built-in AI Providers");
    public static string ProvMetaStatus => AppLocalization.T("平台状态", "Status");
    public static string ProvMetaApiFormat => AppLocalization.T("API 格式", "API Format");
    public static string ProvSectionExtensionsTools => AppLocalization.T("扩展设置与工具管理", "Extensions & Tools");
    public static string ProvToolsSubtitle(int enabled, int total) => AppLocalization.IsZh
        ? $"已启用 {enabled}/{total} 个工具 · 独立开关与配置 web_search / fetch_webpage / Todo 工具"
        : $"{enabled}/{total} tools enabled · Toggle & configure web_search / fetch_webpage / Todo tools";
    public static string ProvToolsCountTag(int enabled, int total) => AppLocalization.IsZh
        ? $"{enabled}/{total} 启用"
        : $"{enabled}/{total} on";
    public static string ProvWebSearchOffTag => AppLocalization.T("联网关闭", "Web Off");
    public static string ProvToolsDetailsTitle => AppLocalization.T("AI 工具管理（Function Calling）", "AI Tools Management (Function Calling)");
    public static string ProvToolsDetailsBody(int enabled, int total, string engineDisplay) => AppLocalization.IsZh
        ? $"集中查看全部 **{total}** 个内置 AI Tool，支持单个工具启用/停用（`Ctrl+D`）、按分组批量开关，以及针对 `web_search`（8 种搜索引擎与 DPAPI 密钥）、`fetch_webpage`（字数/超时/SSRF 防护）和 Todo 工具的参数配置。\n\n- **当前已启用**：{enabled} / {total}\n- **默认搜索引擎**：{engineDisplay}"
        : $"Manage all **{total}** built-in AI tools with per-tool toggles (`Ctrl+D`), group batch toggles, and settings for `web_search` (8 engines & DPAPI keys), `fetch_webpage` (length/timeout/SSRF guard), and Todo tools.\n\n- **Enabled**: {enabled} / {total}\n- **Default Search Engine**: {engineDisplay}";
    public static string ProvDirectWebSearchConfigTitle(string engineShort) => AppLocalization.IsZh
        ? $"直达联网搜索引擎与 API Key 配置（{engineShort}）"
        : $"Configure Web Search Engines & API Keys ({engineShort})";
    public static string ProvAddCustomRowTitle => AppLocalization.T(
        "添加自定义服务商（Ollama / OpenRouter / 兼容网关）",
        "Add Custom Provider (Ollama / OpenRouter / Compatible Gateway)");
    public static string ProvAddCustomRowSubtitle => AppLocalization.T(
        "无限添加本地模型、聚合路由或私有网关，支持 @别名与自定义 Headers",
        "Add local models, model routers, or private gateways with @alias and custom headers");
    public static string ProvTemplatesRowTitle => AppLocalization.T(
        "管理快捷提示词模板库（Slash Commands）",
        "Manage Prompt Templates (Slash Commands)");
    public static string ProvTemplatesRowSubtitle => AppLocalization.T(
        "自定义 /pr /sql /commit 等斜杠指令与专属模型绑定",
        "Create custom /pr, /sql, /commit slash commands with optional model bindings");
    public static string ProvSectionGlobalPrefs => AppLocalization.T("全局偏好", "Global Preferences");
    public static string ProvCatalogSubtitle(string ver, string src) => AppLocalization.IsZh
        ? $"当前版本 v{ver} · 来源：{src} · 强制检查远程更新"
        : $"Current v{ver} · Source: {src} · Check for remote catalog updates";
    public static string ProvSwitchDefaultModelTitle => AppLocalization.T("快速切换默认模型", "Switch Default Model");
    public static string ProvSwitchDefaultModelSubtitle => AppLocalization.T(
        "在所有已启用平台的预设模型间一键切换全局主力模型",
        "Quickly switch the global default model across all enabled providers");
    public static string ProvTokenStatsSubtitle => AppLocalization.T(
        "直达可视化统计看板：活跃度热力图、缓存命中率与多模型每日趋势",
        "Open visual analytics dashboard: activity heatmap, cache hit rate, and model trends");
    public static string ProvOpenGlobalSettingsTitle => AppLocalization.T("打开全局扩展设置", "Open Global Extension Settings");
    public static string ProvOpenGlobalSettingsSubtitle => AppLocalization.T(
        "System Prompt、代理、Mermaid 隐私模式、通知策略与复制自动隐藏",
        "Language, System Prompt, proxy, Mermaid privacy mode, notifications, and auto-hide");
    public static string ProvTestingConnStatus(string displayName, string model) => AppLocalization.IsZh
        ? $"正在测试 {displayName} ({model}) 连通性…"
        : $"Testing connection to {displayName} ({model})…";
    public static string ProvTestExceptionToast(string err) => AppLocalization.IsZh
        ? $"测试异常：{err}"
        : $"Connection test error: {err}";
    public static string ProvRefreshingCatalogStatus => AppLocalization.T("正在刷新远程模型目录…", "Refreshing remote model catalog…");
    public static string ProvRefreshCatalogExceptionToast(string err) => AppLocalization.IsZh
        ? $"刷新模型目录异常：{err}"
        : $"Catalog refresh error: {err}";
    public static string ProvFetchingModelsStatus(string displayName) => AppLocalization.IsZh
        ? $"正在自动获取 {displayName} 模型列表…"
        : $"Fetching model list from {displayName}…";
    public static string ProvFetchModelsSuccessToast(string displayName, string msg) => AppLocalization.IsZh
        ? $"{displayName}：{msg}"
        : $"{displayName}: {msg}";
    public static string ProvFetchModelsFailedToast(string msg) => AppLocalization.IsZh
        ? $"获取失败：{msg}"
        : $"Fetch failed: {msg}";
    public static string ProvFetchModelsExceptionToast(string err) => AppLocalization.IsZh
        ? $"获取模型列表异常：{err}"
        : $"Failed to fetch models: {err}";

    // ProviderConfigFormPage
    public static string ProvFormAddName(string displayName) => AppLocalization.IsZh ? $"添加 {displayName}" : $"Add {displayName}";
    public static string ProvFormConfigName(string displayName) => AppLocalization.IsZh ? $"配置 {displayName}" : $"Configure {displayName}";
    public static string ProvFormAddTitle(string displayName) => AppLocalization.IsZh ? $"新增服务商 · {displayName}" : $"Add Provider · {displayName}";
    public static string ProvFormConfigTitle(string displayName) => AppLocalization.IsZh ? $"配置 · {displayName}" : $"Configure · {displayName}";
    public static string ProvFormManageModelsTitle => AppLocalization.T("管理模型列表", "Manage Models");
    public static string ProvFormManageModelsSubtitle => AppLocalization.T(
        "管理启用状态、上下文窗口、推理等级、价格与自动拉取",
        "Manage enabled state, context window, reasoning effort, pricing, and remote sync");
    public static string ProvFormRefreshCatalogSubtitle(string ver) => AppLocalization.IsZh
        ? $"强制拉取最新远程模型目录（当前 v{ver}）"
        : $"Force fetch latest remote model catalog (current v{ver})";
    public static string ProvFormDeleteConfirmDesc => AppLocalization.T(
        "删除后将移除该服务商配置与密钥，已有历史会话记录不受影响。",
        "Removes this provider's configuration and API key. Existing chat sessions are unaffected.");
    public static string ProvFormCatalogFeedback(string msg) => AppLocalization.IsZh
        ? $"> 模型目录状态：{msg}"
        : $"> Model catalog status: {msg}";
    public static string ProvFormRefreshFailedToast(string err) => AppLocalization.IsZh
        ? $"刷新模型目录失败：{err}"
        : $"Failed to refresh model catalog: {err}";
    public static string ProvFormKeySavedDpapi(string hint) => AppLocalization.IsZh
        ? $"已通过 Windows DPAPI 安全加密保存（`{hint}`）"
        : $"Encrypted securely via Windows DPAPI (`{hint}`)";
    public static string ProvFormKeyNotSavedHint => AppLocalization.T(
        "尚未保存 API Key（本地 Ollama 等免密钥接口可留空）",
        "No API key saved (leave blank for local keyless endpoints like Ollama)");
    public static string ProvFormAliasInfo(string alias) => AppLocalization.IsZh
        ? $" · 快捷别名：`@{alias}`"
        : $" · Quick alias: `@{alias}`";
    public static string ProvFormAutoDetectedHint(string shortLabel) => AppLocalization.IsZh
        ? $"（当前 Base URL 将自动路由为 **{shortLabel}**）"
        : $" (Base URL auto-routes as **{shortLabel}**)";
    public static string ProvFormRevisionNote => AppLocalization.T(
        "（自动附带 `Api-Revision: 2026-05-20`）",
        " (automatically sends `Api-Revision: 2026-05-20`)");
    public static string ProvFormDeprecatedHint(string model, string? note) => AppLocalization.IsZh
        ? $"\n- **弃用提醒**：当前默认模型 `{model}` 已被标为弃用{(string.IsNullOrWhiteSpace(note) ? string.Empty : $"（{note}）")}"
        : $"\n- **Deprecation Notice**: Default model `{model}` is marked as deprecated{(string.IsNullOrWhiteSpace(note) ? string.Empty : $" ({note})")}";
    public static string ProvFormUnsavedHint => AppLocalization.T(
        "保存后即可在极速提问台、模型列表与 `@别名` 中直接使用",
        "Once saved, use directly in Quick Ask, model picker, and `@alias` routing");
    public static string ProvFormSavedHint(int enabled, int total, string ver) => AppLocalization.IsZh
        ? $"按 `Ctrl+M` 管理模型列表（已启用 {enabled}/{total}） · 按 `Ctrl+R` 刷新模型目录（v{ver}）"
        : $"Press `Ctrl+M` to manage models ({enabled}/{total} enabled) · `Ctrl+R` to refresh catalog (v{ver})";
    public static string ProvFormStatusMarkdown(
        string displayName,
        string keyInfo,
        string formatTitle,
        string autoDetectedHint,
        string endpointPreview,
        string revisionNote,
        string proxyLabel,
        string defaultModel,
        string aliasInfo,
        string deprecatedHint,
        string hint) => AppLocalization.IsZh
        ? $"### {displayName}\n\n- **密钥状态**：{keyInfo}\n- **API 格式**：{formatTitle}{autoDetectedHint}\n- **请求端点**：`POST {endpointPreview}`{revisionNote}\n- **网络代理**：{proxyLabel}\n- **默认模型**：`{defaultModel}`{aliasInfo}{deprecatedHint}\n- {hint}"
        : $"### {displayName}\n\n- **API Key**: {keyInfo}\n- **API Format**: {formatTitle}{autoDetectedHint}\n- **Endpoint**: `POST {endpointPreview}`{revisionNote}\n- **Proxy**: {proxyLabel}\n- **Default Model**: `{defaultModel}`{aliasInfo}{deprecatedHint}\n- {hint}";
    public static string ProvFormKeyPlaceholderSaved(string hint) => AppLocalization.IsZh
        ? $"已加密保存 ({hint})，留空保持不变；输入新密钥将覆盖"
        : $"Encrypted ({hint}). Leave blank to keep; enter a new key to overwrite";
    public static string ProvFormKeyPlaceholderEmpty => AppLocalization.T(
        "请输入 API Key（DPAPI 加密存储；本地 Ollama 可留空）",
        "Enter API Key (stored with DPAPI encryption; optional for local Ollama)");
    public static string ProvFormBaseUrlPlaceholder(string example) => AppLocalization.IsZh
        ? $"例如：{example}"
        : $"e.g., {example}";
    public static string ProvFormDisplayNameLabel => AppLocalization.T("服务商显示名称", "Provider Display Name");
    public static string ProvFormDisplayNameRequired => AppLocalization.T("显示名称不能为空", "Display name is required");
    public static string ProvFormClearKeyTitle => AppLocalization.T("清除已保存密钥", "Clear Saved API Key");
    public static string ProvFormEnableToggle => AppLocalization.T("启用此 AI 服务商", "Enable this AI provider");
    public static string ProvFormProtocolLabel => AppLocalization.T(
        "API 格式（决定请求端点、请求头与消息协议）",
        "API Format (controls endpoint, headers, and message protocol)");
    public static string ProvFormApiKeyLabel => AppLocalization.T(
        "API Key（DPAPI 加密保存，绝不明文回显）",
        "API Key (DPAPI-encrypted, never echoed in plain text)");
    public static string ProvFormBaseUrlLabel => AppLocalization.T(
        "Base URL（填基础地址即可，将按所选 API 格式自动拼接路径）",
        "Base URL (enter base address; endpoint path is appended automatically)");
    public static string ProvFormBaseUrlRequired => AppLocalization.T("Base URL 不能为空", "Base URL is required");
    public static string ProvFormProxyLabel => AppLocalization.T(
        "网络代理（可选，留空自动使用全局/系统代理；填 direct 强制直连）",
        "Proxy URL (optional; blank uses global/system proxy, 'direct' forces direct connection)");
    public static string ProvFormProxyPlaceholder => AppLocalization.T(
        "例如：http://127.0.0.1:7890 或 127.0.0.1:7897 或 socks5://127.0.0.1:7891",
        "e.g., http://127.0.0.1:7890, 127.0.0.1:7897, or socks5://127.0.0.1:7891");
    public static string ProvFormDefaultModelLabel => AppLocalization.T("默认模型名", "Default Model Name");
    public static string ProvFormDefaultModelRequired => AppLocalization.T("默认模型名不能为空", "Default model name is required");
    public static string ProvFormAliasLabel => AppLocalization.T(
        "快捷 @别名（可选，例如 ollama / or / sf，输入 @别名 即可直达）",
        "Quick @Alias (optional, e.g., ollama / or / sf — type @alias to route directly)");
    public static string ProvFormAliasPlaceholder => AppLocalization.T("留空仅使用默认名称", "Leave blank to use default name only");
    public static string ProvFormHeadersLabel => AppLocalization.T(
        "自定义 HTTP Headers（可选，每行一条 Key: Value）",
        "Custom HTTP Headers (optional, one 'Key: Value' per line)");
    public static string ProvFormHeadersPlaceholder => AppLocalization.T(
        "例如：\nHTTP-Referer: https://example.com\nX-Title: QuickAsk",
        "e.g.,\nHTTP-Referer: https://example.com\nX-Title: QuickAsk");
    public static string ProvFormSaveNewButton => AppLocalization.T("保存并添加服务商", "Save & Add Provider");
    public static string ProvFormSaveButton => AppLocalization.T("保存配置", "Save Configuration");
    public static string ProvFormClearedKeyBanner => AppLocalization.T(
        "> [已清除] 本地保存的加密 API Key 已移除。",
        "> [Cleared] Locally stored encrypted API key has been removed.");
    public static string ProvFormClearedKeyToast(string displayName) => AppLocalization.IsZh
        ? $"已清除 {displayName} 的 API Key"
        : $"Cleared API key for {displayName}";
    public static string ProvFormInvalidProxyToast(string proxyUrl) => AppLocalization.IsZh
        ? $"代理地址格式无效：{proxyUrl}（示例：http://127.0.0.1:7890 或 127.0.0.1:7897 或 direct）"
        : $"Invalid proxy format: {proxyUrl} (e.g., http://127.0.0.1:7890, 127.0.0.1:7897, or direct)";
    public static string ProvFormSavedBanner => AppLocalization.T(
        "> [已保存] 配置已安全保存（API Key 已通过 DPAPI 加密持久化）。",
        "> [Saved] Configuration saved securely (API key encrypted via Windows DPAPI).");
    public static string ProvFormSavedToast(string displayName) => AppLocalization.IsZh
        ? $"{displayName} 配置已保存"
        : $"Saved settings for {displayName}";
    public static string ProvFormTestingBanner(string formatLabel, string model) => AppLocalization.IsZh
        ? $"> 正在使用 **{formatLabel}** 格式测试 `{model}` 连通性，请稍候…"
        : $"> Testing `{model}` via **{formatLabel}** format, please wait…";
    public static string ProvFormTestPassedBanner(string msg) => AppLocalization.IsZh
        ? $"> **[连通性测试通过]** {msg}"
        : $"> **[Connection Test Passed]** {msg}";
    public static string ProvFormTestFailedBanner(string msg) => AppLocalization.IsZh
        ? $"> **[连通性测试失败]** {msg}"
        : $"> **[Connection Test Failed]** {msg}";
    public static string ProvFormTestExceptionBanner(string err) => AppLocalization.IsZh
        ? $"> **[连通性测试异常]** {err}"
        : $"> **[Connection Test Error]** {err}";
    public static string ProvFormTestExceptionToast(string err) => AppLocalization.IsZh
        ? $"连通性测试异常：{err}"
        : $"Connection test error: {err}";

    // ProviderModelsPage
    public static string ModelsPageName(string displayName) => AppLocalization.IsZh ? $"管理 {displayName} 模型列表" : $"Manage {displayName} Models";
    public static string ModelsPageTitle(string displayName) => AppLocalization.IsZh ? $"模型列表 · {displayName}" : $"Models · {displayName}";
    public static string ModelsPagePlaceholder => AppLocalization.T(
        "搜索模型名称、上下文大小或能力（视觉 / 推理 / 已停用 / 已弃用）…",
        "Search model name, context size, or capability (vision / reasoning / disabled / deprecated)…");
    public static string ModelsSectionActions => AppLocalization.T("操作", "Actions");
    public static string ModelsFetchSubtitle(string protocolShort, string baseUrl, int enabled, int total) => AppLocalization.IsZh
        ? $"{protocolShort} · {baseUrl} · 已启用 {enabled}/{total}"
        : $"{protocolShort} · {baseUrl} · {enabled}/{total} enabled";
    public static string ModelsCatalogVerSub(string ver, string src) => AppLocalization.IsZh
        ? $"当前版本 v{ver}（{src}）"
        : $"Current v{ver} ({src})";
    public static string ModelsCatalogVerSource(string ver, string src) => AppLocalization.IsZh
        ? $"当前版本 v{ver} · 来源：{src}"
        : $"Current v{ver} · Source: {src}";
    public static string ModelsAddManualTitle => AppLocalization.T("手动添加模型", "Add Model Manually");
    public static string ModelsAddManualSubtitle => AppLocalization.T(
        "添加自定义模型并配置上下文、最大输出、推理等级与价格",
        "Add a custom model with context window, max output, reasoning effort, and pricing");
    public static string ModelsForceRefreshTitle => AppLocalization.T("强制刷新模型目录", "Force Refresh Model Catalog");
    public static string ModelsDisableAction => AppLocalization.T("停用模型", "Disable Model");
    public static string ModelsEnableAction => AppLocalization.T("启用模型", "Enable Model");
    public static string ModelsDisableSubtitle => AppLocalization.T(
        "停用后不出现在模型切换器与 @模型 快捷选择",
        "Hides this model from the model switcher and @model quick routing");
    public static string ModelsEnableSubtitle => AppLocalization.T(
        "启用后可在模型切换器与 @模型 中使用",
        "Makes this model available in the model switcher and @model routing");
    public static string ModelsSetDefaultAction => AppLocalization.T("设为默认模型", "Set as Default Model");
    public static string ModelsSetDefaultSubtitle(string modelId, string providerName) => AppLocalization.IsZh
        ? $"将 {modelId} 设为 {providerName} 默认模型"
        : $"Set {modelId} as the default model for {providerName}";
    public static string ModelsTestConnAction => AppLocalization.T("测试连通性", "Test Connection");
    public static string ModelsTestConnSubtitle(string modelId) => AppLocalization.IsZh
        ? $"向 {modelId} 发送轻量探测请求"
        : $"Send a lightweight probe request to {modelId}";
    public static string ModelsEditAction => AppLocalization.T("编辑模型配置", "Edit Model Settings");
    public static string ModelsEditSubtitle => AppLocalization.T(
        "配置名称、上下文窗口、最大输出、推理等级与参考单价",
        "Edit display name, context window, max output, reasoning level, and reference pricing");
    public static string ModelsRefreshCatalogSub(string ver) => AppLocalization.IsZh
        ? $"强制刷新远程目录（当前 v{ver}）"
        : $"Force refresh remote catalog (current v{ver})";
    public static string ModelsDeleteAction => AppLocalization.T("删除模型", "Delete Model");
    public static string ModelsDeleteConfirmTitle(string modelId) => AppLocalization.IsZh
        ? $"确认删除模型「{modelId}」"
        : $"Delete model \"{modelId}\"?";
    public static string ModelsDeleteConfirmDesc => AppLocalization.T(
        "将从本地列表中移除该手动添加的模型配置，操作不可撤销。",
        "Permanently removes this custom model configuration from the local list.");
    public static string ModelsMaxOutputBadge(string badge) => AppLocalization.IsZh
        ? $"最大输出 {badge}"
        : $"Max output {badge}";
    public static string ModelsDefaultDeprecatedSub => AppLocalization.T("默认模型已弃用，建议更换", "Default model deprecated — consider replacing");
    public static string ModelsCatalogRecommendedSub => AppLocalization.T("目录推荐", "Catalog recommended");
    public static string ModelsHasUserOverrideSub => AppLocalization.T("含自定义覆盖", "Custom overrides");
    public static string ModelsSectionEnabled => AppLocalization.T("已启用", "Enabled");
    public static string ModelsSectionDisabled => AppLocalization.T("未启用", "Disabled");
    public static string ModelsDetailDeprecatedPrefix => AppLocalization.T("> **已弃用提醒**：", "> **Deprecation Notice**: ");
    public static string ModelsDetailDeprecatedDefault => AppLocalization.T(
        "该模型是当前服务商的默认模型，建议切换至较新的推荐模型。",
        "This is the provider's current default model. Consider switching to a newer recommended model.");
    public static string ModelsDetailDeprecatedNormal => AppLocalization.T(
        "该模型已被厂商标记为弃用。",
        "This model has been marked as deprecated by its provider.");
    public static string ModelsStatusDefaultDeprecated => AppLocalization.T("默认（已弃用）", "Default (Deprecated)");
    public static string ModelsStatusDefaultEnabled => AppLocalization.T("默认 · 已启用", "Default · Enabled");
    public static string ModelsStatusEnabled => AppLocalization.T("已启用", "Enabled");
    public static string ModelsStatusDisabledRecommended => AppLocalization.T("未启用 · 目录推荐", "Disabled · Recommended");
    public static string ModelsStatusDisabled => AppLocalization.T("未启用", "Disabled");
    public static string ModelsDetailModelIdLabel => AppLocalization.T("**模型 ID**：`", "**Model ID**: `");
    public static string ModelsDetailProviderStatus(string providerName, string statusLabel) => AppLocalization.IsZh
        ? $"**服务商**：{providerName} · **状态**：{statusLabel}\n\n"
        : $"**Provider**: {providerName} · **Status**: {statusLabel}\n\n";
    public static string ModelsTableHeader => AppLocalization.T("| 参数 | 生效值 | 来源 |\n| :--- | :--- | :--- |\n", "| Setting | Effective Value | Source |\n| :--- | :--- | :--- |\n");
    public static string ModelsRowDisplayName => AppLocalization.T("| 显示名称 | ", "| Display Name | ");
    public static string ModelsRowContextWindow => AppLocalization.T("| 上下文窗口 | ", "| Context Window | ");
    public static string ModelsRowMaxOutput => AppLocalization.T("| 最大输出 | ", "| Max Output | ");
    public static string ModelsRowVision => AppLocalization.T("| 视觉理解 | ", "| Vision | ");
    public static string ModelsRowReasoning => AppLocalization.T("| 深度推理 | ", "| Deep Reasoning | ");
    public static string ModelsSupported => AppLocalization.T("支持", "Supported");
    public static string ModelsNotSupported => AppLocalization.T("不支持", "Not supported");
    public static string ModelsAutoLevel(string levelLabel) => AppLocalization.IsZh ? $"自动（{levelLabel}）" : $"Auto ({levelLabel})";
    public static string ModelsDefaultLevelFallback => AppLocalization.T("默认", "Default");
    public static string ModelsRowReasoningEffort => AppLocalization.T("| 推理等级 | ", "| Reasoning Effort | ");
    public static string ModelsSupportsLevelsPrefix => AppLocalization.T(" · 支持：", " · Supported: ");
    public static string ModelsRowReasoningStrategy => AppLocalization.T("| 推理映射 | ", "| Reasoning Mapping | ");
    public static string ModelsRowToolCalling => AppLocalization.T("| 工具调用 | ", "| Tool Calling | ");
    public static string ModelsFollowGlobal => AppLocalization.T("跟随全局", "Follow Global");
    public static string ModelsRowTemperature => AppLocalization.T("| 采样温度 | ", "| Temperature | ");
    public static string ModelsRowTemperatureUnsupported => AppLocalization.T("| 采样温度 | 不支持（模型限制） | ", "| Temperature | Not supported (model constraint) | ");
    public static string ModelsRowPricing => AppLocalization.T("| 参考单价 | ", "| Reference Price | ");
    public static string ModelsPricingValue(string input, string output, string? cached) => AppLocalization.IsZh
        ? $"输入 ${input} / 输出 ${output}{(string.IsNullOrEmpty(cached) ? string.Empty : $" / 缓存 ${cached}")} (USD/1M)"
        : $"In ${input} / Out ${output}{(string.IsNullOrEmpty(cached) ? string.Empty : $" / Cached ${cached}")} (USD/1M)";
    public static string ModelsRowPricingUnconfigured => AppLocalization.T("| 参考单价 | 未配置 | ", "| Reference Price | Not configured | ");
    public static string ModelsReleasedAtPrefix => AppLocalization.T("\n发布日期：", "\nReleased: ");
    public static string ModelsOriginBuiltIn => AppLocalization.T("内置目录模型", "Built-in Catalog Model");
    public static string ModelsOriginRemote => AppLocalization.T("远程接口拉取", "Fetched from Remote API");
    public static string ModelsOriginManual => AppLocalization.T("用户手动添加", "Manually Added");
    public static string ModelsMetaCapabilities => AppLocalization.T("能力与状态", "Capabilities & Status");
    public static string ModelsMetaOrigin => AppLocalization.T("条目来源", "Entry Source");
    public static string ModelsMetaCatalogVer => AppLocalization.T("目录版本", "Catalog Version");
    public static string ModelsMetaCatalogVerVal(string ver, string src) => AppLocalization.IsZh ? $"v{ver}（{src}）" : $"v{ver} ({src})";
    public static string ModelsFetchingStatus(string displayName) => AppLocalization.IsZh
        ? $"正在从 {displayName} 拉取远程模型列表…"
        : $"Fetching remote models from {displayName}…";
    public static string ModelsFetchFailedToast(string msg) => AppLocalization.IsZh
        ? $"获取模型列表失败：{msg}"
        : $"Failed to fetch models: {msg}";
    public static string ModelsTestingSingleStatus(string modelId) => AppLocalization.IsZh
        ? $"正在测试 {modelId} 连通性…"
        : $"Testing connection to {modelId}…";
    public static string ModelsCannotDisableDefaultToast(string modelId) => AppLocalization.IsZh
        ? $"无法停用当前默认模型 {modelId}，请先将其他模型设为默认"
        : $"Cannot disable default model {modelId}. Set another model as default first.";
    public static string ModelsKeepOneEnabledToast => AppLocalization.T(
        "至少需要保留一个已启用的模型",
        "At least one model must remain enabled");
    public static string ModelsEnabledToast(string modelId) => AppLocalization.IsZh ? $"已启用模型 {modelId}" : $"Enabled model {modelId}";
    public static string ModelsDisabledToast(string modelId) => AppLocalization.IsZh ? $"已停用模型 {modelId}" : $"Disabled model {modelId}";
    public static string ModelsSetDefaultToast(string modelId, string providerName) => AppLocalization.IsZh
        ? $"已将 {modelId} 设为 {providerName} 默认模型"
        : $"Set {modelId} as default model for {providerName}";
    public static string ModelsCannotDeleteBuiltInToast => AppLocalization.T(
        "内置目录模型不支持删除，可按 Ctrl+D 停用",
        "Built-in catalog models cannot be deleted; press Ctrl+D to disable");
    public static string ModelsCannotDeleteLastToast => AppLocalization.T(
        "至少需要保留一个已启用的模型，无法删除最后一个模型",
        "At least one enabled model is required; cannot delete the last model");
    public static string ModelsDeletedToast(string modelId) => AppLocalization.IsZh ? $"已删除模型 {modelId}" : $"Deleted model {modelId}";

    // EditModelFormPage
    public static string EditModelConfigName(string modelId) => AppLocalization.IsZh ? $"配置模型 {modelId}" : $"Configure Model {modelId}";
    public static string EditModelAddTitle => AppLocalization.T("添加自定义模型", "Add Custom Model");
    public static string EditModelEditTitle(string modelId) => AppLocalization.IsZh ? $"模型配置 · {modelId}" : $"Model Settings · {modelId}";
    public static string EditModelNewHeader(string providerName, string catalogVer) => AppLocalization.IsZh
        ? $"### 添加自定义模型 · {providerName}\n\n留空或选择「自动」的字段将跟随智能默认（模型目录 v{catalogVer} 与推断规则）。"
        : $"### Add Custom Model · {providerName}\n\nBlank or 'Auto' fields follow smart defaults (Catalog v{catalogVer} & heuristics).";
    public static string EditModelOriginBuiltInReadOnly => AppLocalization.T("内置目录模型（ID 只读）", "Built-in Catalog Model (ID read-only)");
    public static string EditModelHasOverrides => AppLocalization.T("已配置用户覆盖项", "Has user overrides");
    public static string EditModelAllSmartDefaults => AppLocalization.T("全部参数跟随智能默认", "All settings follow smart defaults");
    public static string EditModelDeprecatedBanner(string? note) => AppLocalization.IsZh
        ? $"\n\n> **已弃用提醒**：{(string.IsNullOrWhiteSpace(note) ? "该模型已被厂商标记为弃用。" : note)}"
        : $"\n\n> **Deprecation Notice**: {(string.IsNullOrWhiteSpace(note) ? "This model is marked as deprecated by its provider." : note)}";
    public static string EditModelExistingHeader(string displayName, string providerName, string origin, string overrideSummary, string catalogVer, string deprecatedLine) => AppLocalization.IsZh
        ? $"### {displayName}\n\n- **服务商**：{providerName} · **来源**：{origin}\n- **当前模式**：{overrideSummary} · 目录版本：`v{catalogVer}`{deprecatedLine}"
        : $"### {displayName}\n\n- **Provider**: {providerName} · **Source**: {origin}\n- **Mode**: {overrideSummary} · Catalog: `v{catalogVer}`{deprecatedLine}";
    public static string EditModelReadOnlyIdText(string id) => AppLocalization.IsZh
        ? $"模型 ID：{id}（内置目录模型，不可修改）"
        : $"Model ID: {id} (Built-in catalog model, read-only)";
    public static string EditModelIdLabel => AppLocalization.T("模型 ID", "Model ID");
    public static string EditModelIdPlaceholder => AppLocalization.T(
        "例如：gpt-6.2-sol / claude-sonnet-5-5 / qwen2.5-coder:7b",
        "e.g., gpt-6.2-sol / claude-sonnet-5-5 / qwen2.5-coder:7b");
    public static string EditModelIdRequired => AppLocalization.T("模型 ID 不能为空", "Model ID is required");
    public static string EditModelAutoWithSource(string val, string src) => AppLocalization.IsZh
        ? $"自动 · {val}（{src}）"
        : $"Auto · {val} ({src})";
    public static string EditModelDisplayNamePlaceholderDefault => AppLocalization.T(
        "自动 · 跟随模型 ID 或目录名称",
        "Auto · Follow model ID or catalog name");
    public static string EditModelDisplayNameLabel => AppLocalization.T(
        "显示名称（留空跟随智能默认）",
        "Display Name (leave blank for smart default)");
    public static string EditModelCtxPlaceholderDefault => AppLocalization.T(
        "自动 · 支持 128K / 200K / 1M 写法",
        "Auto · Supports 128K / 200K / 1M format");
    public static string EditModelCtxLabel => AppLocalization.T(
        "上下文窗口（支持 128K / 1M，留空跟随智能默认）",
        "Context Window (supports 128K / 1M; blank for smart default)");
    public static string EditModelMaxOutPlaceholderDefault => AppLocalization.T(
        "自动 · 按目录或上下文比例智能估算",
        "Auto · Estimated from catalog or context ratio");
    public static string EditModelMaxOutLabel => AppLocalization.T(
        "最大输出 Token（支持 8K / 64K / 128K，留空跟随智能默认）",
        "Max Output Tokens (supports 8K / 64K / 128K; blank for smart default)");
    public static string EditModelReasoningAutoChoice(string lvl, string src) => AppLocalization.IsZh
        ? $"自动（智能默认：{lvl} · {src}）"
        : $"Auto (Smart default: {lvl} · {src})";
    public static string EditModelReasoningLabel(string strategyLabel) => AppLocalization.IsZh
        ? $"推理等级（{strategyLabel}）"
        : $"Reasoning Effort ({strategyLabel})";
    public static string EditModelTempPlaceholder(double globalTemp) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"自动 · {globalTemp:0.##}（全局默认）")
        : string.Create(CultureInfo.InvariantCulture, $"Auto · {globalTemp:0.##} (Global default)");
    public static string EditModelTempLabel => AppLocalization.T(
        "采样温度（可选，0.0 ~ 2.0，留空跟随全局默认）",
        "Temperature (optional, 0.0–2.0; blank follows global default)");
    public static string EditModelTempUnsupportedNote => AppLocalization.T(
        "采样温度：该模型不支持自定义温度参数，发送请求时自动省略。",
        "Temperature: This model does not support custom temperature and omits it automatically.");
    public static string EditModelCapVisionLabel => AppLocalization.T("视觉能力（图片与多模态理解）", "Vision (Images & Multimodal)");
    public static string EditModelCapReasoningLabel => AppLocalization.T("深度推理能力（思考过程与推理参数）", "Deep Reasoning (Thinking & Effort Params)");
    public static string EditModelCapToolsLabel => AppLocalization.T("工具调用能力（Function Calling）", "Tool Calling (Function Calling)");
    public static string EditModelCapAutoKnown(bool supported, string src) => AppLocalization.IsZh
        ? $"自动（智能默认：{(supported ? "支持" : "不支持")} · {src}）"
        : $"Auto (Smart default: {(supported ? "Supported" : "Not supported")} · {src})";
    public static string EditModelCapAutoFallback => AppLocalization.T("自动（跟随目录或推断规则）", "Auto (Follow catalog or heuristics)");
    public static string EditModelCapOverrideOn => AppLocalization.T("开启（用户覆盖）", "Enabled (User Override)");
    public static string EditModelCapOverrideOff => AppLocalization.T("关闭（用户覆盖）", "Disabled (User Override)");
    public static string EditModelInputPriceLabel => AppLocalization.T(
        "输入参考单价（USD / 1M Tokens，留空跟随智能默认）",
        "Input Reference Price (USD / 1M Tokens; blank for smart default)");
    public static string EditModelOutputPriceLabel => AppLocalization.T(
        "输出参考单价（USD / 1M Tokens，留空跟随智能默认）",
        "Output Reference Price (USD / 1M Tokens; blank for smart default)");
    public static string EditModelCachedPriceLabel => AppLocalization.T(
        "缓存读取参考单价（USD / 1M Tokens，留空跟随智能默认）",
        "Cached Input Price (USD / 1M Tokens; blank for smart default)");
    public static string EditModelPricePlaceholderAuto(string val, string src) => AppLocalization.IsZh
        ? $"自动 · ${val}（{src}）"
        : $"Auto · ${val} ({src})";
    public static string EditModelPricePlaceholderNone(string example) => AppLocalization.IsZh
        ? $"自动 · 暂无目录单价，例如 {example}"
        : $"Auto · No catalog price, e.g., {example}";
    public static string EditModelSaveButton => AppLocalization.T("保存", "Save");
    public static string EditModelResetButton => AppLocalization.T("恢复为智能默认", "Reset to Smart Defaults");
    public static string EditModelResetToast(string modelId) => AppLocalization.IsZh
        ? $"已将 {modelId} 恢复为智能默认"
        : $"Reset {modelId} to smart defaults";
    public static string EditModelInvalidCtxToast => AppLocalization.T(
        "上下文窗口格式无效，请输入如 128K、200K、1M 或正整数",
        "Invalid context window format. Enter e.g. 128K, 200K, 1M, or a positive integer.");
    public static string EditModelInvalidMaxOutToast => AppLocalization.T(
        "最大输出 Token 格式无效，请输入如 8K、64K 或正整数",
        "Invalid max output token format. Enter e.g. 8K, 64K, or a positive integer.");
    public static string EditModelInvalidTempToast => AppLocalization.T(
        "采样温度须在 0.0 至 2.0 之间",
        "Temperature must be between 0.0 and 2.0");
    public static string EditModelSavedToast(string displayName, string ctxBadge) => AppLocalization.IsZh
        ? $"已保存模型 {displayName}（{ctxBadge}）"
        : $"Saved model {displayName} ({ctxBadge})";

    // AddCustomProviderPage
    public static string AddCustomPageTitle => AppLocalization.T("添加自定义 AI 服务商", "Add Custom AI Provider");
    public static string AddCustomPagePlaceholder => AppLocalization.T(
        "选择预设模板（Ollama / OpenRouter / 硅基流动 / 火山方舟 / 自建网关）…",
        "Select a preset template (Ollama / OpenRouter / SiliconFlow / Volcengine / Custom Gateway)…");
    public static string AddCustomSectionCloud => AppLocalization.T("云端兼容平台与自建网关", "Cloud Platforms & Custom Gateways");
    public static string AddCustomSectionLocal => AppLocalization.T("本地私有部署", "Local & Self-Hosted");
    public static string AddCustomDetailsBody(string protocolDisplay, string baseUrl, string defaultModel, string alias) => AppLocalization.IsZh
        ? $"**默认 API 格式**：{protocolDisplay}（进入配置页后可自由切换）\n\n**默认地址**：`{baseUrl}`\n\n**默认模型**：`{defaultModel}`\n\n**快捷路由**：输入 `@{alias} 你的问题` 即可在极速提问台与主页直接调用该平台。"
        : $"**Default API Format**: {protocolDisplay} (changeable in the config page)\n\n**Default Base URL**: `{baseUrl}`\n\n**Default Model**: `{defaultModel}`\n\n**Quick Route**: Type `@{alias} your question` in Quick Ask or home search to route directly to this provider.";
    public static string AddCustomMetaFormatAlias => AppLocalization.T("API 格式与别名", "API Format & Alias");
    public static string AddCustomMetaKeyReq => AppLocalization.T("密钥要求", "API Key Requirement");
    public static string AddCustomRequiresKey => AppLocalization.T("需要 API Key", "API Key Required");
    public static string AddCustomNoKeyLocal => AppLocalization.T("本地免 API Key", "No API Key Required (Local)");

    // SwitchModelPage
    public static string SwitchModelGlobalName => AppLocalization.T("切换默认模型", "Switch Default Model");
    public static string SwitchModelSessionName => AppLocalization.T("切换当前会话模型", "Switch Session Model");
    public static string SwitchModelGlobalTitle => AppLocalization.T("选择全局默认模型", "Choose Global Default Model");
    public static string SwitchModelSessionTitle => AppLocalization.T("切换当前会话 AI 模型", "Switch Current Session AI Model");
    public static string SwitchModelPlaceholder => AppLocalization.T(
        "搜索模型名称、ID 或 AI 平台，回车立即生效…",
        "Search model name, ID, or provider — press Enter to apply…");
    public static string SwitchModelCurrentTag => AppLocalization.T("当前使用", "Current");
    public static string SwitchModelSelectCmd => AppLocalization.T("选用此模型", "Use This Model");
    public static string SwitchModelSessionToast(string provider, string model) => AppLocalization.IsZh
        ? $"当前会话已切换为 {provider} / {model}"
        : $"Session model switched to {provider} / {model}";
    public static string SwitchModelGlobalToast(string provider, string model) => AppLocalization.IsZh
        ? $"全局默认模型已切换为 {provider} / {model}"
        : $"Global default model switched to {provider} / {model}";
    public static string SwitchModelRowSubtitle(string model, string maxOutBadge, bool isDeprecated) => AppLocalization.IsZh
        ? $"{model} · 最大输出 {maxOutBadge}{(isDeprecated ? " · 已弃用" : string.Empty)}"
        : $"{model} · Max output {maxOutBadge}{(isDeprecated ? " · Deprecated" : string.Empty)}";
    public static string SwitchModelEmptyTitle => AppLocalization.T("暂无已启用的 AI 服务商", "No Enabled AI Providers");
    public static string SwitchModelEmptySubtitle => AppLocalization.T(
        "回车前往「模型与 API 配置」启用并配置至少一个平台",
        "Press Enter to open 'Models & API Config' and enable at least one provider");

    // ToolsListPage
    public static string ToolsPageTitle => AppLocalization.T("AI 工具管理 · Tools", "AI Tools Management");
    public static string ToolsPagePlaceholder => AppLocalization.T(
        "搜索工具名称 / 分组 / 只读 / 已停用 · Enter 配置 · Ctrl+D 快速启停…",
        "Search tools by name, group, readonly, or disabled · Enter to configure · Ctrl+D to toggle…");
    public static string ToolsResetFilterCmd => AppLocalization.T("重置筛选条件", "Reset Filters");
    public static string ToolsNoMatchTitle => AppLocalization.T("没有匹配的 AI 工具", "No Matching AI Tools");
    public static string ToolsNoMatchSubtitle => AppLocalization.T(
        "按 Enter 重置搜索与筛选条件以查看全部工具",
        "Press Enter to reset search and filters to view all tools");
    public static string ToolsGroupGlobalOnWithEngine(string engineShort) => AppLocalization.IsZh
        ? $"全局已开启（{engineShort}）"
        : $"Globally enabled ({engineShort})";
    public static string ToolsGroupGlobalOn => AppLocalization.T("全局已开启", "Globally enabled");
    public static string ToolsGroupGlobalOff => AppLocalization.T("全局已关闭", "Globally disabled");
    public static string ToolsOverviewBody(int enabled, int total, string webStatus, string todoStatus) => AppLocalization.IsZh
        ? $"统一管理提供给 AI 模型调用的 Function Calling 工具。对不支持工具调用的模型会自动降级，不影响普通对话。\n\n- **已启用工具**：{enabled} / {total}\n- **联网与网页工具**：{webStatus}\n- **Todo 待办工具**：{todoStatus}\n\n选中下方任意工具按 `Enter` 进行详细配置，或按 `Ctrl+D` 快速启用/停用。"
        : $"Manage Function Calling tools available to AI models. Models without tool support fall back seamlessly to standard chat.\n\n- **Enabled Tools**: {enabled} / {total}\n- **Web Search & Fetch Tools**: {webStatus}\n- **Todo Tools**: {todoStatus}\n\nSelect any tool below and press `Enter` to configure, or `Ctrl+D` to toggle quickly.";
    public static string ToolsEnableAllCmd => AppLocalization.T("全部启用", "Enable All");
    public static string ToolsEnabledAllToast(int total) => AppLocalization.IsZh
        ? $"已启用全部 {total} 个内置 AI 工具"
        : $"Enabled all {total} built-in AI tools";
    public static string ToolsResetAllCmd => AppLocalization.T("恢复全部工具默认配置", "Reset All Tools to Defaults");
    public static string ToolsResetAllConfirmTitle => AppLocalization.T("确认恢复全部 AI 工具为默认配置？", "Reset all AI tools to defaults?");
    public static string ToolsResetAllConfirmDesc => AppLocalization.T(
        "将重新启用全部内置工具并重置各工具的默认参数（已保存的搜索引擎 API Key 不会被清除）。",
        "Re-enables all built-in tools and resets parameters to defaults (saved search engine API keys are preserved).");
    public static string ToolsConfirmReset => AppLocalization.T("确认恢复默认", "Confirm Reset");
    public static string ToolsResetAllToast => AppLocalization.T("已恢复全部 AI 工具为默认配置", "Reset all AI tools to defaults");
    public static string ToolsSectionOverview => AppLocalization.T("工具总览", "Overview");
    public static string ToolsOverviewTitle(int enabled, int total) => AppLocalization.IsZh
        ? $"AI 工具总览 · 已启用 {enabled} / {total}"
        : $"AI Tools Overview · {enabled} / {total} Enabled";
    public static string ToolsOverviewSubtitle(string engineShort) => AppLocalization.IsZh
        ? $"Enter 配置联网搜索引擎（{engineShort}）· 右键可批量启停分组或重置默认"
        : $"Enter to configure web search ({engineShort}) · Context menu for batch toggles or reset";
    public static string ToolsOverviewDetailsTitle => AppLocalization.T("内置 AI 工具中心（Function Calling）", "Built-in AI Tools Hub (Function Calling)");
    public static string ToolsManageEnginesTitle(string engineShort) => AppLocalization.IsZh
        ? $"管理联网搜索引擎与 API Key（当前：{engineShort}）"
        : $"Manage Web Search Engines & API Keys (Current: {engineShort})";
    public static string ToolsManageEnginesSubtitle => AppLocalization.T(
        "配置 Bing / DuckDuckGo / Tavily / Brave / Serper / 博查 / SearXNG",
        "Configure Bing / DuckDuckGo / Tavily / Brave / Serper / Bocha / SearXNG");
    public static string ToolsEnableAllItemTitle => AppLocalization.T("一键启用全部内置工具", "Enable All Built-in Tools");
    public static string ToolsEnableAllWebTitle => AppLocalization.T("启用全部联网与网页工具", "Enable All Web & Fetch Tools");
    public static string ToolsDisableAllWebTitle => AppLocalization.T("停用全部联网与网页工具", "Disable All Web & Fetch Tools");
    public static string ToolsEnableAllTodoTitle => AppLocalization.T("启用全部 Todo 待办工具", "Enable All Todo Tools");
    public static string ToolsDisableAllTodoTitle => AppLocalization.T("停用全部 Todo 待办工具", "Disable All Todo Tools");
    public static string ToolsResetAllItemTitle => AppLocalization.T("恢复全部工具为默认配置", "Reset All Tools to Defaults");
    public static string ToolsToggleDisableName(string shortName) => AppLocalization.IsZh ? $"停用 {shortName}" : $"Disable {shortName}";
    public static string ToolsToggleEnableName(string shortName) => AppLocalization.IsZh ? $"启用 {shortName}" : $"Enable {shortName}";
    public static string ToolsEnabledSingleToast(string shortName, string toolId) => AppLocalization.IsZh
        ? $"已启用工具「{shortName}」（{toolId}）"
        : $"Enabled tool \"{shortName}\" ({toolId})";
    public static string ToolsDisabledSingleToast(string shortName, string toolId) => AppLocalization.IsZh
        ? $"已停用工具「{shortName}」（{toolId}）"
        : $"Disabled tool \"{shortName}\" ({toolId})";
    public static string ToolsTagReadOnly => AppLocalization.T("只读", "Read-only");
    public static string ToolsTagWritable => AppLocalization.T("可写", "Write");
    public static string ToolsDisableThisTitle => AppLocalization.T("停用此工具", "Disable This Tool");
    public static string ToolsEnableThisTitle => AppLocalization.T("启用此工具", "Enable This Tool");
    public static string ToolsDisableThisSub => AppLocalization.T(
        "停用后不再向 AI 模型暴露该工具，并拦截其调用",
        "Hides this tool from AI models and blocks invocation");
    public static string ToolsEnableWithGroupSub => AppLocalization.T(
        "将同步开启所属分组全局开关并启用此工具",
        "Also turns on the tool group's global toggle and enables this tool");
    public static string ToolsEnableThisSub => AppLocalization.T(
        "允许 AI 在对话中按需调用此工具",
        "Allows AI models to invoke this tool during conversations");
    public static string ToolsEditThisTitle => AppLocalization.T("编辑此工具配置", "Configure This Tool");
    public static string ToolsEditThisSub => AppLocalization.T(
        "调整启用状态与该工具的专属默认参数",
        "Adjust enabled state and default parameters for this tool");
    public static string ToolsManageEnginesAltTitle(string engineShort) => AppLocalization.IsZh
        ? $"管理搜索引擎与 API Key（当前：{engineShort}）"
        : $"Manage Search Engines & API Keys (Current: {engineShort})";
    public static string ToolsManageEnginesAltSub => AppLocalization.T(
        "切换 Auto / Bing / DuckDuckGo / Tavily / Brave / Serper / 博查 / SearXNG 并测试连通性",
        "Switch Auto / Bing / DuckDuckGo / Tavily / Brave / Serper / Bocha / SearXNG & test connection");
    public static string ToolsOpenTodoTitle => AppLocalization.T("打开 AI 待办清单 · Todo", "Open AI Todo List");
    public static string ToolsOpenTodoSub => AppLocalization.T("查看与管理本地待办事项", "View and manage local todo items");
    public static string ToolsEnableGroupTitle(string groupName) => AppLocalization.IsZh
        ? $"启用本组全部工具（{groupName}）"
        : $"Enable All Tools in Group ({groupName})";
    public static string ToolsDisableGroupTitle(string groupName) => AppLocalization.IsZh
        ? $"停用本组全部工具（{groupName}）"
        : $"Disable All Tools in Group ({groupName})";
    public static string ToolsTagEnabled => AppLocalization.T("已启用", "Enabled");
    public static string ToolsMetaStatusProps => AppLocalization.T("状态与属性", "Status & Access");
    public static string ToolsTagReadOnlyTool => AppLocalization.T("只读工具", "Read-only Tool");
    public static string ToolsTagWriteTool => AppLocalization.T("写入工具", "Write Tool");
    public static string ToolsMetaCurrentConfig => AppLocalization.T("当前配置", "Current Config");
    public static string ToolsBatchEnableName(string groupName) => AppLocalization.IsZh ? $"启用全部 {groupName}" : $"Enable All {groupName}";
    public static string ToolsBatchDisableName(string groupName) => AppLocalization.IsZh ? $"停用全部 {groupName}" : $"Disable All {groupName}";
    public static string ToolsBatchEnabledToast(string groupName) => AppLocalization.IsZh ? $"已启用全部「{groupName}」" : $"Enabled all \"{groupName}\"";
    public static string ToolsBatchDisabledToast(string groupName) => AppLocalization.IsZh ? $"已停用全部「{groupName}」" : $"Disabled all \"{groupName}\"";
    public static string ToolsDetailGroupOffBanner => AppLocalization.T(
        "> **[提示]** 该工具所属分组的全局总开关当前处于关闭状态。按 `Ctrl+D` 启用此工具或在编辑表单开启时，会自动重新开启对应全局开关。\n\n",
        "> **[Note]** This tool group's global toggle is currently off. Pressing `Ctrl+D` or enabling it in the config form will turn the group toggle back on.\n\n");
    public static string ToolsDetailDisabledBanner => AppLocalization.T(
        "> **[已停用]** 当前不会下发给 AI 模型，按 `Ctrl+D` 或 `Enter` 可随时重新启用。\n\n",
        "> **[Disabled]** Currently hidden from AI models. Press `Ctrl+D` or `Enter` to re-enable anytime.\n\n");
    public static string ToolsDetailConfigPrefix => AppLocalization.T("**当前配置**：", "**Current Config**: ");
    public static string ToolsDetailParamsHeader => AppLocalization.T("**Function Calling 参数**\n", "**Function Calling Parameters**\n");
    public static string ToolsParamRequired => AppLocalization.T("（必填）", " (required)");
    public static string ToolsParamOptional => AppLocalization.T("（可选）", " (optional)");
    public static string ToolsFilterAll => AppLocalization.T("全部工具", "All Tools");
    public static string ToolsFilterEnabled => AppLocalization.T("已启用", "Enabled");
    public static string ToolsFilterDisabled => AppLocalization.T("已停用", "Disabled");
    public static string ToolsFilterWeb => AppLocalization.T("联网与网页工具", "Web & Fetch Tools");
    public static string ToolsFilterTodo => AppLocalization.T("Todo 待办工具", "Todo Tools");

    // AiToolConfigFormPage
    public static string ToolFormName(string shortName) => AppLocalization.IsZh ? $"配置 {shortName}" : $"Configure {shortName}";
    public static string ToolFormTitle(string displayName) => AppLocalization.IsZh ? $"工具配置 · {displayName}" : $"Tool Config · {displayName}";
    public static string ToolFormManage8EnginesTitle => AppLocalization.T(
        "管理 8 种搜索引擎、API Key 与连通性测试",
        "Manage 8 Search Engines, API Keys & Connection Tests");
    public static string ToolFormManage8EnginesSub => AppLocalization.T(
        "配置 Bing / DuckDuckGo / Tavily / Brave / Serper / 博查 / SearXNG 密钥与自定义端点",
        "Configure API keys and custom endpoints for Bing / DuckDuckGo / Tavily / Brave / Serper / Bocha / SearXNG");
    public static string ToolFormGlobalSettingsSub => AppLocalization.T(
        "查看全局工具开关、HTTP 代理与通知策略",
        "View global tool toggles, HTTP proxy, and notification settings");
    public static string ToolFormStateEnabled => AppLocalization.T("**已启用**", "**Enabled**");
    public static string ToolFormStateGroupDisabled => AppLocalization.T("**已停用（所属分组全局总开关关闭）**", "**Disabled (Group Global Toggle Off)**");
    public static string ToolFormStateDisabled => AppLocalization.T("**已停用**", "**Disabled**");
    public static string ToolFormWebExtraHint => AppLocalization.T(
        "\n- 按 `Ctrl+T` 或右上角命令可进入**搜索引擎管理页**配置 Tavily / Brave / Serper / 博查 / SearXNG 密钥并测试连通性",
        "\n- Press `Ctrl+T` or use the top command to open **Web Search Engines** to configure API keys and test connectivity");
    public static string ToolFormStatusMarkdown(
        string displayName,
        string description,
        string stateLabel,
        string permLabel,
        string groupName,
        string summary,
        string extraHint) => AppLocalization.IsZh
        ? $"### {displayName}\n\n{description}\n\n- **当前状态**：{stateLabel} · `{permLabel}` · 所属分组：{groupName}\n- **当前配置**：{summary}{extraHint}"
        : $"### {displayName}\n\n{description}\n\n- **Status**: {stateLabel} · `{permLabel}` · Group: {groupName}\n- **Current Config**: {summary}{extraHint}";
    public static string ToolFormEnableToggle(string shortName, string toolId) => AppLocalization.IsZh
        ? $"启用 {shortName}（{toolId}）"
        : $"Enable {shortName} ({toolId})";
    public static string ToolFormResetButton => AppLocalization.T("恢复此工具默认设置", "Reset Tool to Defaults");
    public static string ToolFormResetBanner(string shortName) => AppLocalization.IsZh
        ? $"> [已恢复默认] **{shortName}** 已恢复默认配置。"
        : $"> [Reset] **{shortName}** restored to default settings.";
    public static string ToolFormResetToast(string shortName) => AppLocalization.IsZh
        ? $"已恢复 {shortName} 默认设置"
        : $"Restored default settings for {shortName}";
    public static string ToolFormSavedBanner(string shortName) => AppLocalization.IsZh
        ? $"> [已保存] **{shortName}** 配置已生效。"
        : $"> [Saved] **{shortName}** settings applied.";
    public static string ToolFormSavedToast(string shortName) => AppLocalization.IsZh
        ? $"{shortName} 配置已保存"
        : $"Saved settings for {shortName}";
    public static string ToolFormWebEngineLabel => AppLocalization.T(
        "默认联网搜索引擎（如需填写 API Key 或测试连通性请按 Ctrl+T）",
        "Default Web Search Engine (press Ctrl+T to set API keys or test connection)");
    public static string ToolFormWebMaxResultsLabel => AppLocalization.T("默认返回结果条数（1 ~ 10）", "Default Max Results (1–10)");
    public static string ToolFormWebTimeRangeLabel => AppLocalization.T(
        "默认时效范围（模型未指定 time_range 时生效）",
        "Default Time Range (used when model omits time_range)");
    public static string ToolFormTimeAny => AppLocalization.T("不限时间（默认）", "Any time (default)");
    public static string ToolFormTimeDay => AppLocalization.T("最近一天 (day)", "Past day (day)");
    public static string ToolFormTimeWeek => AppLocalization.T("最近一周 (week)", "Past week (week)");
    public static string ToolFormTimeMonth => AppLocalization.T("最近一月 (month)", "Past month (month)");
    public static string ToolFormTimeYear => AppLocalization.T("最近一年 (year)", "Past year (year)");
    public static string ToolFormFetchMaxCharsLabel => AppLocalization.T(
        "单次最大提取正文字符数（1000 ~ 15000，默认 8000）",
        "Max Extracted Characters per Page (1000–15000, default 8000)");
    public static string ToolFormFetchTimeoutLabel => AppLocalization.T(
        "单网页抓取超时时间（5 ~ 30 秒，默认 12）",
        "Page Fetch Timeout (5–30 seconds, default 12)");
    public static string ToolFormFetchBlockPrivateTitle => AppLocalization.T(
        "启用本机与内网地址 SSRF 安全拦截（强烈建议开启，防止提示词注入访问局域网）",
        "Block localhost & private network URLs (SSRF guard — strongly recommended)");
    public static string ToolFormTodoPriorityLabel => AppLocalization.T("未指定优先级时的默认优先级", "Default Priority (when unspecified)");
    public static string ToolFormPriorityLow => AppLocalization.T("低 (low)", "Low (low)");
    public static string ToolFormPriorityMedium => AppLocalization.T("中 (medium · 默认)", "Medium (medium · default)");
    public static string ToolFormPriorityHigh => AppLocalization.T("高 (high)", "High (high)");
    public static string ToolFormPriorityUrgent => AppLocalization.T("紧急 (urgent)", "Urgent (urgent)");
    public static string ToolFormTodoCategoryLabel => AppLocalization.T(
        "默认分类标签（可选，不含 #，例如 工作、学习；留空不自动加标签）",
        "Default Category Tag (optional, without #, e.g., work, study; blank for none)");
    public static string ToolFormLeaveBlank => AppLocalization.T("留空", "Leave blank");
    public static string ToolFormTodoAutoRemindTitle => AppLocalization.T(
        "当截止时间包含具体时刻（如 14:00）时自动开启本地桌面提醒",
        "Automatically enable desktop reminder when due date includes an explicit time (e.g., 14:00)");
    public static string ToolFormSearchTodoFilterLabel => AppLocalization.T("未指定筛选条件时的默认视图", "Default Filter View (when unspecified)");
    public static string ToolFormFilterOpen => AppLocalization.T("未完成 (open · 默认)", "Open (open · default)");
    public static string ToolFormFilterTodayOverdue => AppLocalization.T("今日与逾期 (today_overdue)", "Today & Overdue (today_overdue)");
    public static string ToolFormFilterHigh => AppLocalization.T("高优先级 (high)", "High Priority (high)");
    public static string ToolFormFilterInProgress => AppLocalization.T("进行中 (in_progress)", "In Progress (in_progress)");
    public static string ToolFormFilterCompleted => AppLocalization.T("已完成 (completed)", "Completed (completed)");
    public static string ToolFormFilterAll => AppLocalization.T("全部待办 (all)", "All Todos (all)");
    public static string ToolFormSearchTodoLimitLabel => AppLocalization.T(
        "默认最多返回待办条数（1 ~ 50，默认 20）",
        "Default Max Items Returned (1–50, default 20)");
    public static string ToolFormTodoFuzzyMatchTitle => AppLocalization.T(
        "允许 AI 按标题关键词模糊匹配待办（关闭后仅允许使用精确 todo_id 操作，防止误改）",
        "Allow fuzzy title keyword matching (disable to require exact todo_id only)");

    // WebSearchConfigListPage & WebSearchConfigFormPage
    public static string WebSearchListName => AppLocalization.T("联网搜索引擎配置", "Web Search Engine Config");
    public static string WebSearchListTitle => AppLocalization.T("联网搜索引擎配置 · Web Search", "Web Search Engine Config");
    public static string WebSearchListPlaceholder => AppLocalization.T(
        "选择搜索引擎配置 API Key / 实例地址、设为默认或测试连通性…",
        "Select a search engine to configure API key / endpoint, set default, or test connection…");
    public static string WebSearchTagZeroKey => AppLocalization.T("免 Key", "Zero-Key");
    public static string WebSearchTagKeyConfigured => AppLocalization.T("已配密钥", "Key Saved");
    public static string WebSearchTagSelfHosted => AppLocalization.T("自建实例", "Self-Hosted");
    public static string WebSearchTagNeedsUrl => AppLocalization.T("需配地址", "URL Needed");
    public static string WebSearchKeyZeroKeyDesc => AppLocalization.T("无需 API Key（开箱即用）", "No API key required (ready out of the box)");
    public static string WebSearchKeyMissingDesc => AppLocalization.T("尚未配置 API Key", "API key not configured");
    public static string WebSearchKeyOptionalDesc => AppLocalization.T("可选（未设置）", "Optional (not set)");
    public static string WebSearchDetailEndpointPrefix => AppLocalization.T("- **端点地址**：`", "- **Endpoint**: `");
    public static string WebSearchDetailKeyPrefix => AppLocalization.T("- **密钥状态**：", "- **API Key**: ");
    public static string WebSearchDetailSwitchPrefix => AppLocalization.T("- **工具开关**：", "- **Tool Toggle**: ");
    public static string WebSearchGlobalOnDesc(int maxResults) => AppLocalization.IsZh
        ? $"全局已启用 · 默认返回 {maxResults} 条"
        : $"Globally enabled · Default {maxResults} results";
    public static string WebSearchGlobalOffDesc => AppLocalization.T(
        "全局已关闭（`/web` 可单次触发）",
        "Globally disabled (use `/web` for one-off search)");
    public static string WebSearchSetDefaultCmd => AppLocalization.T("设为默认搜索引擎", "Set as Default Search Engine");
    public static string WebSearchSetDefaultToast(string shortName) => AppLocalization.IsZh
        ? $"已将「{shortName}」设为默认联网搜索引擎"
        : $"Set \"{shortName}\" as default web search engine";
    public static string WebSearchSetDefaultSub(string shortName) => AppLocalization.IsZh
        ? $"后续 AI 联网搜索将默认使用 {shortName}"
        : $"Future AI web searches will default to {shortName}";
    public static string WebSearchTestCmd => AppLocalization.T("测试搜索连通性", "Test Search Connection");
    public static string WebSearchTestSub => AppLocalization.T(
        "发送真实轻量搜索查询并检查返回结果与耗时",
        "Send a live lightweight search query and verify results & latency");
    public static string WebSearchSettingsSub => AppLocalization.T(
        "调整联网工具总开关、返回条数与 HTTP 代理",
        "Configure web search toggle, result count, and HTTP proxy");
    public static string WebSearchSectionFree => AppLocalization.T("免 Key 免费引擎（开箱即用）", "Free Zero-Key Engines");
    public static string WebSearchSectionPro => AppLocalization.T("专业搜索 API / 自建引擎", "Search APIs & Self-Hosted");
    public static string WebSearchMetaStatus => AppLocalization.T("引擎状态", "Engine Status");
    public static string WebSearchSectionGlobal => AppLocalization.T("全局设置", "Global Settings");
    public static string WebSearchOpenSettingsRowTitle => AppLocalization.T(
        "打开全局扩展设置（开关 / 返回条数 / HTTP 代理）",
        "Open Global Settings (Toggle / Result Count / HTTP Proxy)");
    public static string WebSearchGlobalOnRowSub(int maxResults) => AppLocalization.IsZh
        ? $"联网工具全局已开启 · 默认返回 {maxResults} 条"
        : $"Web search enabled globally · Default {maxResults} results";
    public static string WebSearchGlobalOffRowSub => AppLocalization.T(
        "联网工具全局已关闭（仍可通过 /web 单次触发）",
        "Web search disabled globally (still available via /web)");
    public static string WebSearchTestingStatus(string shortName) => AppLocalization.IsZh
        ? $"正在测试联网搜索引擎「{shortName}」连通性…"
        : $"Testing web search engine \"{shortName}\"…";
    public static string WebSearchTestExceptionToast(string err) => AppLocalization.IsZh
        ? $"搜索测试异常：{err}"
        : $"Search test error: {err}";

    public static string WebSearchFormTitle(string shortName) => AppLocalization.IsZh
        ? $"搜索引擎配置 · {shortName}"
        : $"Search Engine Config · {shortName}";
    public static string WebSearchFormDefaultBadge => AppLocalization.T("（**当前默认引擎**）", " (**Current Default**)");
    public static string WebSearchFormKeyZeroKey => AppLocalization.T("免 Key（无需配置密钥，开箱即用）", "Zero-Key (no API key needed)");
    public static string WebSearchFormKeyNotSaved => AppLocalization.T("尚未保存 API Key", "API key not saved");
    public static string WebSearchFormKeyOptionalUnset => AppLocalization.T("未配置（该引擎密钥为可选项）", "Not set (API key is optional for this engine)");
    public static string WebSearchFormEndpointLine(string endpoint) => AppLocalization.IsZh
        ? $"\n- **请求端点**：`{endpoint}`"
        : $"\n- **Endpoint**: `{endpoint}`";
    public static string WebSearchFormStatusMd(string displayName, string defaultBadge, string description, string keyInfo, string endpointLine) => AppLocalization.IsZh
        ? $"### {displayName} {defaultBadge}\n\n{description}\n\n- **密钥状态**：{keyInfo}{endpointLine}"
        : $"### {displayName} {defaultBadge}\n\n{description}\n\n- **API Key**: {keyInfo}{endpointLine}";
    public static string WebSearchFormKeyOptionalLabel => AppLocalization.T(
        "可选 Bearer Token / API Key（如实例开启鉴权时填写，DPAPI 加密保存）",
        "Optional Bearer Token / API Key (if instance requires auth; DPAPI-encrypted)");
    public static string WebSearchFormKeyEnterPlaceholder(string shortName) => AppLocalization.IsZh
        ? $"请输入 {shortName} API Key"
        : $"Enter {shortName} API Key";
    public static string WebSearchFormKeyOptionalPlaceholder => AppLocalization.T(
        "如实例无需鉴权请留空",
        "Leave blank if instance requires no auth");
    public static string WebSearchFormSearxngUrlLabel => AppLocalization.T(
        "SearXNG 实例地址（必填，例如 http://127.0.0.1:8080）",
        "SearXNG Instance URL (required, e.g., http://127.0.0.1:8080)");
    public static string WebSearchFormCustomUrlLabel => AppLocalization.T(
        "端点地址（可选自定义代理/镜像地址，留空恢复官方默认）",
        "Endpoint URL (optional mirror/proxy; leave blank for official default)");
    public static string WebSearchFormUrlRequired => AppLocalization.T("实例地址不能为空", "Instance URL is required");
    public static string WebSearchFormAutoExplain => AppLocalization.T(
        "自动模式无需额外配置：默认优先查询 Bing RSS，若网络异常或无命中自动回退至 DuckDuckGo HTML，并自动遵守全局 HTTP 代理设置。",
        "Auto mode needs no setup: queries Bing RSS first, automatically falls back to DuckDuckGo HTML on failure or empty results, and respects your global HTTP proxy.");
    public static string WebSearchFormSaveAndDefaultBtn => AppLocalization.T("保存并设为默认引擎", "Save & Set as Default");
    public static string WebSearchFormClearedKeyBanner => AppLocalization.T(
        "> [已清除] 本地加密保存的搜索 API Key 已移除。",
        "> [Cleared] Locally stored encrypted search API key has been removed.");
    public static string WebSearchFormSetDefaultBanner(string shortName) => AppLocalization.IsZh
        ? $"> [已设为默认] 联网搜索现在默认使用 **{shortName}**。"
        : $"> [Default Updated] Web search now defaults to **{shortName}**.";
    public static string WebSearchFormSavedAndDefaultBanner(string shortName) => AppLocalization.IsZh
        ? $"> [已保存并设为默认] **{shortName}** 配置已安全保存并设为当前默认搜索引擎。"
        : $"> [Saved & Set as Default] **{shortName}** settings saved securely and set as default.";
    public static string WebSearchFormSavedBanner(string shortName) => AppLocalization.IsZh
        ? $"> [已保存] **{shortName}** 配置已安全保存（API Key 已通过 DPAPI 加密持久化）。"
        : $"> [Saved] **{shortName}** settings saved securely (API key encrypted via DPAPI).";
    public static string WebSearchFormSavedAndDefaultToast(string shortName) => AppLocalization.IsZh
        ? $"{shortName} 已保存并设为默认搜索引擎"
        : $"{shortName} saved and set as default search engine";
    public static string WebSearchFormTestingBanner(string shortName) => AppLocalization.IsZh
        ? $"> 正在测试 **{shortName}** 联网搜索连通性，请稍候…"
        : $"> Testing **{shortName}** web search connection, please wait…";
    public static string WebSearchFormTestPassedBanner(string msg) => AppLocalization.IsZh
        ? $"> **[搜索测试通过]** {msg}"
        : $"> **[Search Test Passed]** {msg}";
    public static string WebSearchFormTestFailedBanner(string msg) => AppLocalization.IsZh
        ? $"> **[搜索测试失败]** {msg}"
        : $"> **[Search Test Failed]** {msg}";
    public static string WebSearchFormTestExceptionBanner(string err) => AppLocalization.IsZh
        ? $"> **[搜索测试异常]** {err}"
        : $"> **[Search Test Error]** {err}";

    // PromptTemplatesListPage & EditPromptTemplateFormPage
    public static string TmplListName => AppLocalization.T("快捷提示词模板库", "Prompt Templates");
    public static string TmplListTitle => AppLocalization.T("快捷提示词模板库（Slash Commands）", "Prompt Templates (Slash Commands)");
    public static string TmplListPlaceholder => AppLocalization.T(
        "搜索 /指令、标题或提示词内容 · Ctrl+N 新增自定义模板…",
        "Search /command, title, or prompt · Ctrl+N to create a custom template…");
    public static string TmplSectionActions => AppLocalization.T("模板操作", "Template Actions");
    public static string TmplAddTitle => AppLocalization.T("新增自定义快捷模板", "New Custom Prompt Template");
    public static string TmplAddSubtitle => AppLocalization.T(
        "创建专属 /pr、/sql、/commit 等斜杠指令并绑定常用模型",
        "Create custom /pr, /sql, /commit slash commands with optional model bindings");
    public static string TmplResetBuiltInCmd => AppLocalization.T("恢复默认内置模板", "Restore Built-in Templates");
    public static string TmplResetBuiltInToast => AppLocalization.T(
        "已恢复 6 条内置快捷模板为默认设置",
        "Restored all 6 built-in templates to defaults");
    public static string TmplResetBuiltInTitle => AppLocalization.T("重置全部内置模板为默认", "Reset All Built-in Templates to Defaults");
    public static string TmplTagClipboard => AppLocalization.T("附剪贴板", "+Clipboard");
    public static string TmplDeleteCmd => AppLocalization.T("删除自定义模板", "Delete Custom Template");
    public static string TmplDeleteItemTitle => AppLocalization.T("删除此自定义模板", "Delete This Custom Template");
    public static string TmplDeleteConfirmTitle(string cmd, string title) => AppLocalization.IsZh
        ? $"确认删除模板「{cmd} · {title}」？"
        : $"Delete template \"{cmd} · {title}\"?";
    public static string TmplDeleteConfirmDesc => AppLocalization.T(
        "删除后将无法通过该斜杠指令触发此模板。",
        "You will no longer be able to invoke this template using its slash command.");
    public static string TmplDeletedToast(string cmd) => AppLocalization.IsZh
        ? $"已删除模板 {cmd}"
        : $"Deleted template {cmd}";
    public static string TmplNoSystemPromptBody => AppLocalization.T(
        "*无额外 System Prompt（仅使用默认系统提示词）。*",
        "*No extra System Prompt (uses the default system prompt).*");
    public static string TmplSectionBuiltIn => AppLocalization.T("内置模板", "Built-in Templates");
    public static string TmplSectionCustom => AppLocalization.T("自定义模板", "Custom Templates");
    public static string TmplEditFallbackSub => AppLocalization.T("按 Enter 编辑模板配置", "Press Enter to edit template");
    public static string TmplMetaConfig => AppLocalization.T("指令配置", "Command Config");
    public static string TmplMetaType => AppLocalization.T("类型", "Type");
    public static string TmplTypeBuiltIn => AppLocalization.T("内置模板（可自由修改）", "Built-in Template (editable)");
    public static string TmplTypeCustom => AppLocalization.T("用户自定义模板", "Custom Template");

    public static string EditTmplNewName => AppLocalization.T("新增快捷模板", "New Prompt Template");
    public static string EditTmplEditName(string cmd) => AppLocalization.IsZh ? $"编辑模板 {cmd}" : $"Edit Template {cmd}";
    public static string EditTmplNewTitle => AppLocalization.T("新增快捷提示词模板", "New Prompt Template");
    public static string EditTmplEditTitle(string cmd) => AppLocalization.IsZh ? $"编辑模板 · {cmd}" : $"Edit Template · {cmd}";
    public static string EditTmplFollowDefaultModel => AppLocalization.T("跟随当前默认模型", "Follow Current Default Model");
    public static string EditTmplCmdLabel => AppLocalization.T("斜杠指令（例如 /pr /sql /commit）", "Slash Command (e.g., /pr, /sql, /commit)");
    public static string EditTmplCmdRequired => AppLocalization.T("斜杠指令不能为空", "Slash command is required");
    public static string EditTmplTitleLabel => AppLocalization.T("模板名称", "Template Name");
    public static string EditTmplTitlePlaceholder => AppLocalization.T(
        "例如：生成 Conventional Commit 信息",
        "e.g., Generate Conventional Commit Message");
    public static string EditTmplTitleRequired => AppLocalization.T("模板名称不能为空", "Template name is required");
    public static string EditTmplSubtitleLabel => AppLocalization.T("简短说明（可选）", "Short Description (Optional)");
    public static string EditTmplSubtitlePlaceholder => AppLocalization.T(
        "在启动台与补全列表中展示的一句话描述",
        "One-line description shown in Quick Ask and autocomplete");
    public static string EditTmplPromptLabel => AppLocalization.T("System Prompt（角色与输出规范）", "System Prompt (Role & Output Rules)");
    public static string EditTmplPromptPlaceholder => AppLocalization.T("输入发给模型的系统提示词…", "Enter the system prompt sent to the model…");
    public static string EditTmplModelLabel => AppLocalization.T("绑定专属模型（可选）", "Bind Dedicated Model (Optional)");
    public static string EditTmplAttachClipToggle => AppLocalization.T(
        "默认自动附带当前剪贴板内容",
        "Automatically attach current clipboard content by default");
    public static string EditTmplSaveBtn => AppLocalization.T("保存模板", "Save Template");
    public static string EditTmplEmptyFieldsToast => AppLocalization.T(
        "斜杠指令与模板名称均不能为空",
        "Both slash command and template name are required");
    public static string EditTmplNoSpacesToast => AppLocalization.T(
        "斜杠指令不能包含空格（示例：/pr 或 /commit）",
        "Slash command cannot contain spaces (e.g., /pr or /commit)");
    public static string EditTmplSaveFailedToast(string err) => AppLocalization.IsZh
        ? $"保存模板失败（指令可能重复）：{err}"
        : $"Failed to save template (command may already exist): {err}";
    public static string EditTmplSavedToast(string cmd, string title) => AppLocalization.IsZh
        ? $"已保存快捷模板 {cmd} · {title}"
        : $"Saved prompt template {cmd} · {title}";
}
