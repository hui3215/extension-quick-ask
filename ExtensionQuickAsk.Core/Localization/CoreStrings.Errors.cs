using System.Globalization;
using System.Net;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    // AiProviderBase & Provider implementations
    public static string ProviderEmpty200(string? baseUrl, string targetModel, string proxyLabel) => AppLocalization.IsZh
        ? $"接口返回了 HTTP 200，但未解析到任何有效回复内容。请检查 Base URL（{baseUrl}）与所选 API 格式/模型（{targetModel}）是否匹配。（代理：{proxyLabel}）"
        : $"Endpoint returned HTTP 200 but no readable reply content was parsed. Verify Base URL ({baseUrl}) matches the selected API format and model ({targetModel}). (Proxy: {proxyLabel})";

    public static string ProviderConnectionSuccess(string targetModel, long elapsedMs, string proxyLabel) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"连接成功（模型：{targetModel}，首字延迟 {elapsedMs} ms，{proxyLabel}）")
        : string.Create(CultureInfo.InvariantCulture, $"Connected (Model: {targetModel}, TTFB {elapsedMs} ms, {proxyLabel})");

    public static string ProviderConnectionTimeout(double elapsedSeconds, string proxyLabel, string endpointPreview) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"连接超时未响应（耗时 {elapsedSeconds:0.1}s · {proxyLabel} · 端点：{endpointPreview}）。如访问海外接口，请在配置页填写本地代理地址（如 http://127.0.0.1:7890）。")
        : string.Create(CultureInfo.InvariantCulture, $"Connection timed out ({elapsedSeconds:0.1}s · {proxyLabel} · Endpoint: {endpointPreview}). If a proxy is required, configure an HTTP proxy URL (e.g. http://127.0.0.1:7890).");

    public static string ProviderConnectionCanceled => AppLocalization.T("连通性测试已取消。", "Connectivity test canceled.");

    public static string ProviderNetworkDiagSuffix(double elapsedSeconds, string proxyLabel, string endpointPreview) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"（耗时 {elapsedSeconds:0.1}s · {proxyLabel} · 端点：{endpointPreview}）")
        : string.Create(CultureInfo.InvariantCulture, $"({elapsedSeconds:0.1}s · {proxyLabel} · Endpoint: {endpointPreview})");

    public static string ProviderStreamIdleTimeout(int idleSeconds) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"流式响应空闲超时（连续超过 {idleSeconds} 秒未收到新数据），已保留已生成内容，可点击继续生成或稍后重试。")
        : string.Create(CultureInfo.InvariantCulture, $"Streaming idle timeout (no data received for over {idleSeconds}s). Generated content has been preserved — click Continue or retry later.");

    public static string ProviderInvalidBaseUrl(string displayName) => AppLocalization.IsZh
        ? $"[{displayName}] Base URL 无效，请在「模型与 API 配置」中检查地址。"
        : $"[{displayName}] Invalid Base URL. Please check the URL in 'AI Models & API Config'.";

    public static string ProviderMissingDefaultModel(string displayName) => AppLocalization.IsZh
        ? $"[{displayName}] 未配置默认模型名称。"
        : $"[{displayName}] Default model name is not configured.";

    public static string ProviderMissingApiKey(string displayName) => AppLocalization.IsZh
        ? $"[{displayName}] 尚未配置 API Key，请前往「模型与 API 配置」填写密钥。"
        : $"[{displayName}] API key is not configured. Please enter it in 'AI Models & API Config'.";

    public static string ErrorDetailSuffix(string? detail) => string.IsNullOrWhiteSpace(detail)
        ? string.Empty
        : (AppLocalization.IsZh ? $" 详情：{detail}" : $" Details: {detail}");

    public static string ProviderHttpStatusError(int statusCode, string providerName, string model, string? detail)
    {
        var suffix = ErrorDetailSuffix(detail);
        if (AppLocalization.IsZh)
        {
            return statusCode switch
            {
                400 => $"[{providerName}] 请求参数错误 (400)，请检查模型名称（{model}）或请求参数。{suffix}",
                401 => $"[{providerName}] API Key 认证失败 (401)：密钥无效或已过期，请检查配置。{suffix}",
                403 => $"[{providerName}] 访问被拒绝 (403)：当前密钥无权访问此接口或模型（{model}）。{suffix}",
                404 => $"[{providerName}] 接口或模型不存在 (404)：请检查 Base URL 与模型名称（{model}）。{suffix}",
                429 => $"[{providerName}] 触发限流或余额不足 (429)：请求过于频繁或配额已用尽，请稍后重试。{suffix}",
                >= 500 and < 600 => $"[{providerName}] 服务端暂时异常 ({statusCode})，请稍后重试。{suffix}",
                _ => $"[{providerName}] 请求失败 (HTTP {statusCode})。{suffix}",
            };
        }

        return statusCode switch
        {
            400 => $"[{providerName}] Bad Request (400). Check model name ({model}) or request parameters.{suffix}",
            401 => $"[{providerName}] Authentication Failed (401): Invalid or expired API key.{suffix}",
            403 => $"[{providerName}] Access Denied (403): API key lacks access to this endpoint or model ({model}).{suffix}",
            404 => $"[{providerName}] Not Found (404): Check Base URL and model name ({model}).{suffix}",
            429 => $"[{providerName}] Rate Limited or Quota Exceeded (429): Please retry later.{suffix}",
            >= 500 and < 600 => $"[{providerName}] Server Error ({statusCode}): Please retry later.{suffix}",
            _ => $"[{providerName}] Request Failed (HTTP {statusCode}).{suffix}",
        };
    }

    public static string ProviderRequestTimeout(int timeoutSeconds) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"请求超时（超过 {timeoutSeconds} 秒未响应），请检查网络连接、Base URL 或 HTTP 代理设置。")
        : string.Create(CultureInfo.InvariantCulture, $"Request timed out (no response after {timeoutSeconds}s). Check your network, Base URL, or HTTP proxy settings.");

    public static string ProviderNetworkFailed(string sanitizedReason) => AppLocalization.IsZh
        ? $"网络连接失败：{sanitizedReason}。请检查 Base URL、网络或 HTTP 代理配置。"
        : $"Network connection failed: {sanitizedReason}. Check Base URL, network, or HTTP proxy settings.";

    public static string ProviderRequestException(string sanitizedMessage) => AppLocalization.IsZh
        ? $"请求发生异常：{sanitizedMessage}"
        : $"Request error: {sanitizedMessage}";

    public static string ProviderFetchedModels(int count) => AppLocalization.IsZh
        ? $"已自动获取 {count} 个模型"
        : $"Fetched {count} {(count == 1 ? "model" : "models")}";

    public static string ProviderFetchedGeminiModels(int count) => AppLocalization.IsZh
        ? $"已自动获取 {count} 个 Gemini 模型"
        : $"Fetched {count} Gemini {(count == 1 ? "model" : "models")}";

    public static string ProviderNoModelsReturned(string displayName) => AppLocalization.IsZh
        ? $"[{displayName}] 接口未返回任何可用模型列表。"
        : $"[{displayName}] Endpoint returned no available models.";

    public static string UnknownError => AppLocalization.T("未知错误", "Unknown error");
    public static string StreamResponseErrorFallback => AppLocalization.T("流式响应返回错误", "Stream response error");
    public static string ProviderApiReturnedError(string detail) => AppLocalization.IsZh
        ? $"接口返回错误：{(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}"
        : $"API returned error: {(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}";
    public static string ProviderResponsesApiError(string detail) => AppLocalization.IsZh
        ? $"Responses API 返回错误：{(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}"
        : $"Responses API error: {(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}";
    public static string AnthropicStreamError(string detail) => AppLocalization.IsZh
        ? $"[Anthropic] 流式返回错误：{(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}"
        : $"[Anthropic] Stream error: {(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}";
    public static string AnthropicApiError(string detail) => AppLocalization.IsZh
        ? $"[Anthropic] 接口返回错误：{(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}"
        : $"[Anthropic] API error: {(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}";
    public static string GeminiApiError(string detail) => AppLocalization.IsZh
        ? $"[Gemini] 接口返回错误：{(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}"
        : $"[Gemini] API error: {(string.IsNullOrWhiteSpace(detail) ? UnknownError : detail)}";

    // NetworkSafetyHelper & Proxy Resolver
    public static string SsrfInvalidUri => AppLocalization.T("安全限制：目标链接格式无效。", "Security block: Invalid target URL format.");
    public static string SsrfHttpOnly => AppLocalization.T("安全限制：仅允许访问 http/https 链接。", "Security block: Only http/https URLs are allowed.");
    public static string SsrfPrivateNetwork => AppLocalization.T("安全限制：禁止访问本机或内网/保留网段地址。", "Security block: Access to localhost, private, or reserved network addresses is blocked.");
    public static string SsrfNoPublicIp => AppLocalization.T("安全限制：目标域名未解析到有效公网地址，已拒绝访问。", "Security block: Hostname did not resolve to a valid public IP; access blocked.");
    public static string SsrfResolvedPrivateIp => AppLocalization.T("安全限制：目标域名解析到本机或内网地址，已拒绝访问。", "Security block: Hostname resolved to a localhost or private IP; access blocked.");
    public static string SsrfDnsTimeout => AppLocalization.T("安全限制：目标域名解析超时，已拒绝访问。", "Security block: DNS resolution timed out; access blocked.");
    public static string SsrfDnsFailed => AppLocalization.T("安全限制：无法解析目标域名，已拒绝访问。", "Security block: Failed to resolve hostname; access blocked.");
    public static string SsrfInvalidHost => AppLocalization.T("安全限制：目标主机名格式无效。", "Security block: Invalid target hostname.");
    public static string SsrfRedirectSchemeBlocked => AppLocalization.T("安全限制：重定向目标仅允许 http/https 协议，已拦截。", "Security block: Redirect target must use http/https; blocked.");
    public static string SsrfRedirectPrivateBlocked => AppLocalization.T("安全限制：目标链接重定向到了本机或内网地址，已拦截。", "Security block: URL redirected to a localhost or private address; blocked.");
    public static string SsrfTooManyRedirects(int maxRedirects) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"安全限制：重定向次数超过上限（{maxRedirects} 次），已中止请求。")
        : string.Create(CultureInfo.InvariantCulture, $"Security block: Exceeded maximum redirects ({maxRedirects}); request aborted.");
    public static string SsrfInvalidRedirectTarget => AppLocalization.T("安全限制：重定向目标地址无效，已拦截。", "Security block: Invalid redirect target URL; blocked.");

    public static string ProxyLabelLocalDirect => AppLocalization.T("本地地址直连", "Local direct");
    public static string ProxyLabelProviderForceDirect => AppLocalization.T("服务商独立设置：强制直连", "Provider override: Direct");
    public static string ProxyLabelProviderProxy(string safeProxy) => AppLocalization.IsZh
        ? $"独立代理：{safeProxy}"
        : $"Provider proxy: {safeProxy}";
    public static string ProxyLabelGlobalForceDirect => AppLocalization.T("全局设置：强制直连", "Global setting: Direct");
    public static string ProxyLabelGlobalProxy(string safeProxy) => AppLocalization.IsZh
        ? $"全局代理：{safeProxy}"
        : $"Global proxy: {safeProxy}";
    public static string ProxyLabelSystemProxy(string safeProxy) => AppLocalization.IsZh
        ? $"系统代理：{safeProxy}"
        : $"System proxy: {safeProxy}";
    public static string ProxyLabelDirectDefault => AppLocalization.T("直连（未配置代理且未检测到系统代理）", "Direct (no proxy configured or detected)");
    public static string InvalidProviderProxyFormat(string raw) => AppLocalization.IsZh
        ? $"服务商代理地址格式无效：{raw}（示例：http://127.0.0.1:7890 或 127.0.0.1:7897 或 direct）。"
        : $"Invalid provider proxy URL: {raw} (e.g. http://127.0.0.1:7890, 127.0.0.1:7897, or direct).";
    public static string InvalidGlobalProxyFormat(string raw) => AppLocalization.IsZh
        ? $"HTTP 代理地址格式无效：{raw}（示例：http://127.0.0.1:7890 或 127.0.0.1:7897）。"
        : $"Invalid HTTP proxy URL: {raw} (e.g. http://127.0.0.1:7890 or 127.0.0.1:7897).";

    // WebSearchService
    public static string WebSearchQueryEmpty => AppLocalization.T("搜索关键词不能为空。", "Search query cannot be empty.");
    public static string WebSearchTimeout(string engineShort, int seconds) => AppLocalization.IsZh
        ? $"[{engineShort}] 搜索请求超时（{seconds} 秒），请检查网络连接或 HTTP 代理配置。"
        : $"[{engineShort}] Search request timed out ({seconds}s). Check your network or HTTP proxy settings.";
    public static string WebSearchFailedWithReason(string engineShort, string reason) => AppLocalization.IsZh
        ? $"[{engineShort}] 搜索失败：{reason}"
        : $"[{engineShort}] Search failed: {reason}";
    public static string WebSearchTestFailedFallback => AppLocalization.T("搜索测试失败。", "Search test failed.");
    public static string WebSearchTestEmpty(string engineDisplayName, long elapsedMs) => AppLocalization.IsZh
        ? $"[{engineDisplayName}] 接口已响应但未返回任何搜索结果（耗时 {elapsedMs} ms）。"
        : $"[{engineDisplayName}] Responded with no search results ({elapsedMs} ms).";
    public static string WebSearchTestPassed(string engineDisplayName, int count, long elapsedMs) => AppLocalization.IsZh
        ? $"搜索测试通过（{engineDisplayName} · 命中 {count} 条 · 耗时 {elapsedMs} ms）"
        : $"Search test passed ({engineDisplayName} · {count} {(count == 1 ? "result" : "results")} · {elapsedMs} ms)";
    public static string WebSearchAutoBothFailed(string? bingErr, string? ddgErr) => AppLocalization.IsZh
        ? $"免 Key 搜索均未成功。Bing：{bingErr}；DuckDuckGo：{ddgErr}"
        : $"Keyless search engines failed. Bing: {bingErr}; DuckDuckGo: {ddgErr}";
    public static string WebSearchNoResults => AppLocalization.T("未检索到相关网页结果。", "No relevant web results found.");
    public static string WebSearchHttpErrorCheckProxy(int statusCode) => AppLocalization.IsZh
        ? $"HTTP {statusCode}，请检查网络或代理设置。"
        : $"HTTP {statusCode}. Please check your network or proxy settings.";
    public static string WebSearchDdgRateLimited => AppLocalization.T(
        "DuckDuckGo 触发频率/人机校验限制（HTTP 202），建议稍后重试或切换其他搜索引擎。",
        "DuckDuckGo rate-limited or challenged the request (HTTP 202). Retry later or switch search engines.");
    public static string WebSearchDdgChallenge => AppLocalization.T(
        "DuckDuckGo 返回了人机验证页面，建议切换 Bing RSS 或专业搜索 API。",
        "DuckDuckGo returned a bot verification page. Switch to Bing RSS or an API-based search engine.");
    public static string WebSearchMissingSearXngUrl => AppLocalization.T(
        "未配置有效的 SearXNG 实例地址，请前往「联网搜索引擎配置」填写实例 URL（例如 http://127.0.0.1:8080）。",
        "No valid SearXNG instance URL configured. Set it in 'Web Search Engine Config' (e.g. http://127.0.0.1:8080).");
    public static string WebSearchMissingApiKey(string engineName) => AppLocalization.IsZh
        ? $"尚未配置 {engineName} API Key，请前往「模型与 API 配置 → 联网搜索引擎配置」填写密钥，或切换回免 Key 引擎（Auto / Bing RSS）。"
        : $"{engineName} API key is not configured. Add it in 'AI Models & API Config → Web Search Engine Config', or switch to a keyless engine (Auto / Bing RSS).";
    public static string WebSearchApiHttpError(int statusCode, string? detail)
    {
        var suffix = ErrorDetailSuffix(detail);
        if (AppLocalization.IsZh)
        {
            return statusCode switch
            {
                401 or 403 => $"API Key 认证失败或无权访问（HTTP {statusCode}），请检查搜索引擎密钥配置。{suffix}",
                429 => $"请求频率受限或额度已耗尽（HTTP 429），请稍后重试或切换其他搜索引擎。{suffix}",
                _ => $"搜索接口返回 HTTP {statusCode}。{suffix}",
            };
        }

        return statusCode switch
        {
            401 or 403 => $"API key authentication failed or access denied (HTTP {statusCode}). Check your search engine key.{suffix}",
            429 => $"Rate limit or quota exceeded (HTTP 429). Retry later or switch search engines.{suffix}",
            _ => $"Search endpoint returned HTTP {statusCode}.{suffix}",
        };
    }

    // WebPageContentFetcher
    public static string WebFetchHttpOnly => AppLocalization.T("仅支持抓取 http/https 网页链接。", "Only http/https webpage URLs are supported.");
    public static string WebFetchPrivateBlocked => AppLocalization.T("安全限制：AI 工具禁止访问本机或内网/保留网段地址。", "Security block: AI tools cannot access localhost, private, or reserved network addresses.");
    public static string WebFetchHttpStatus(int statusCode) => AppLocalization.IsZh
        ? $"网页返回 HTTP {statusCode}。"
        : $"Webpage returned HTTP {statusCode}.";
    public static string WebFetchNoReadableText => AppLocalization.T(
        "未能从该网页提取到有效正文（可能是纯前端动态渲染页面）。",
        "Could not extract readable text from this page (it may require client-side JavaScript rendering).");
    public static string WebFetchEmptyBody => AppLocalization.T("目标页面正文为空。", "Target page body is empty.");
    public static string WebFetchTimeout(int seconds) => AppLocalization.IsZh
        ? $"抓取网页超时（{seconds} 秒）。"
        : $"Fetching webpage timed out ({seconds}s).";
    public static string WebFetchFailed(string redacted) => AppLocalization.IsZh
        ? $"抓取网页失败：{redacted}"
        : $"Failed to fetch webpage: {redacted}";
    public static string WebFetchPrimaryImageAlt => AppLocalization.T("主图", "Hero image");
    public static string WebFetchPageImagesHeader => AppLocalization.T("[页面图片直链]", "[Page Image URLs]");
    public static string WebFetchContentTruncated => AppLocalization.T("[正文已截断]", "[Content truncated]");

    // MermaidDiagramRenderer
    public static string MermaidEmptyContent => AppLocalization.T("Mermaid 内容为空", "Mermaid diagram source is empty");
    public static string MermaidOfflineNoImage => AppLocalization.T("离线渲染未返回有效图像（已严格拦截外网请求）", "Offline renderer returned no valid image (external requests blocked)");
    public static string MermaidInvalidPng => AppLocalization.T("未能生成有效的 Mermaid PNG 图像", "Failed to render a valid Mermaid PNG image");

    // RemoteImageCacheService
    public static string RemoteImageDisabled => AppLocalization.T("已关闭远程图片自动加载", "Remote image auto-loading is disabled");
    public static string RemoteImagePrivateBlocked => AppLocalization.T("安全限制：禁止访问本机或内网图片地址", "Security block: Localhost and private network images are blocked");
    public static string RemoteImageTooLarge => AppLocalization.T("图片超过 16 MB 限制", "Image exceeds 16 MB limit");
    public static string RemoteImageEmpty => AppLocalization.T("返回的图片内容为空", "Returned image content is empty");
    public static string RemoteImageUnrecognizedFormat => AppLocalization.T("无法识别的图片格式", "Unrecognized image format");
    public static string RemoteImageTimeout => AppLocalization.T("图片加载超时", "Image download timed out");
    public static string RemoteImageNetworkFailed => AppLocalization.T("网络请求失败（可检查代理或重试）", "Network request failed (check proxy or retry)");
    public static string RemoteImageSaveFailed => AppLocalization.T("图片下载或保存失败", "Failed to download or save image");
    public static string RemoteImageUnsupportedTiff => AppLocalization.T("不支持 TIFF 格式（可点击浏览器打开）", "TIFF format unsupported (open in browser)");
    public static string RemoteImageHtmlNotImage => AppLocalization.T("链接返回网页而非图片", "URL returned a webpage instead of an image");

    public static string RemoteImageHttpError(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.NotFound => AppLocalization.T("图片不存在 (HTTP 404)", "Image not found (HTTP 404)"),
        HttpStatusCode.Forbidden => AppLocalization.T("访问受限或防盗链 (HTTP 403)", "Access denied or hotlink blocked (HTTP 403)"),
        HttpStatusCode.Unauthorized => AppLocalization.T("需要登录权限 (HTTP 401)", "Authentication required (HTTP 401)"),
        HttpStatusCode.TooManyRequests => AppLocalization.T("请求过于频繁 (HTTP 429)", "Too many requests (HTTP 429)"),
        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => AppLocalization.T("服务器响应超时", "Server response timed out"),
        _ => AppLocalization.IsZh
            ? string.Create(CultureInfo.InvariantCulture, $"加载失败 (HTTP {(int)statusCode})")
            : string.Create(CultureInfo.InvariantCulture, $"Load failed (HTTP {(int)statusCode})"),
    };

    // Backup, Restore & Log Export
    public static string BackupFileNotFound => AppLocalization.T(
        "未找到指定的备份文件。",
        "The selected backup file was not found.");
    public static string BackupNotValidZip => AppLocalization.T(
        "所选文件不是有效的 ZIP 备份包。",
        "The selected file is not a valid ZIP backup archive.");
    public static string BackupMissingManifest => AppLocalization.T(
        "备份包缺少 manifest.json 清单文件，无法识别。",
        "Backup archive is missing manifest.json and cannot be recognized.");
    public static string BackupInvalidManifest => AppLocalization.T(
        "备份清单 manifest.json 格式无效或版本不受支持。",
        "Backup manifest.json is invalid or has an unsupported format.");
    public static string BackupUnsupportedSchemaVersion(int version) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"该备份包版本（v{version}）高于当前插件支持的版本，请先更新插件后再还原。")
        : string.Create(CultureInfo.InvariantCulture, $"Backup schema version (v{version}) is newer than this version of the extension. Please update before restoring.");
    public static string BackupUnsafeArchivePath(string entryName) => AppLocalization.IsZh
        ? $"检测到不安全的归档路径（{entryName}），已拦截还原。"
        : $"Unsafe archive entry path detected ({entryName}); restore blocked.";
    public static string BackupArchiveTooLarge => AppLocalization.T(
        "备份包解压后体积超出安全上限，已中止还原。",
        "Backup archive exceeds the maximum safe uncompressed size; restore aborted.");
    public static string BackupMissingDatabase => AppLocalization.T(
        "备份包中缺少核心数据库文件（database/quickask.db）。",
        "Backup archive is missing the core database file (database/quickask.db).");
    public static string BackupMissingSecretsFile => AppLocalization.T(
        "该备份声明包含加密密钥，但归档中缺少 secrets.enc.json。",
        "Backup manifest declares encrypted secrets, but secrets.enc.json is missing.");
    public static string BackupChecksumMismatch(string path) => AppLocalization.IsZh
        ? $"备份文件完整性校验失败（{path} 的 SHA-256 不匹配），文件可能已损坏。"
        : $"Backup integrity check failed (SHA-256 mismatch for {path}); the archive may be corrupted.";
    public static string BackupDatabaseIntegrityFailed => AppLocalization.T(
        "备份中的 SQLite 数据库完整性校验未通过，已中止还原以保护现有数据。",
        "SQLite integrity check failed for the backup database; restore aborted to protect existing data.");
    public static string BackupPassphraseRequired => AppLocalization.T(
        "此备份包包含密码加密的 API Key，请先输入备份密码再还原。",
        "This backup contains passphrase-encrypted API keys. Please enter the backup passphrase before restoring.");
    public static string BackupPassphraseIncorrect => AppLocalization.T(
        "备份密码不正确或密钥数据已被篡改，未修改当前任何数据。",
        "Incorrect backup passphrase or corrupted secret payload. No existing data was modified.");
    public static string BackupUnsupportedCryptoAlgorithm(string alg) => AppLocalization.IsZh
        ? $"不支持的密钥加密算法：{alg}"
        : $"Unsupported secret encryption algorithm: {alg}";
    public static string BackupInvalidCryptoParams => AppLocalization.T(
        "备份密钥加密参数无效。",
        "Invalid secret encryption parameters in backup.");
    public static string BackupCorruptedSecretPayload => AppLocalization.T(
        "备份中的密钥数据已损坏，无法解析。",
        "Encrypted secret payload in backup is corrupted.");
    public static string LogExportReadmeContent => AppLocalization.T(
        """
        AI Chat (QuickAsk) 诊断日志导出包
        ====================================
        本压缩包包含用于排查问题的脱敏日志与运行环境摘要：
        - environment.json          : 插件版本、系统与运行时信息、存储大小与各表记录数
        - settings-redacted.json    : 已脱敏的全局设置快照（已隐藏代理凭据与自定义系统提示词）
        - providers-redacted.json   : 已脱敏的服务商 / 搜索引擎 / AI 工具状态（不含任何 API Key）
        - render-telemetry.md       : 本地原生渲染引擎遥测统计
        - recent-errors-redacted.json: 近期脱敏异常摘要（不含任何聊天正文）
        - logs/                     : 插件滚动日志文件与运行期尾日志（已做 SecretRedactor 二次脱敏）

        隐私承诺：本日志包不包含 API Key、DPAPI 密文、聊天对话正文、长期记忆内容或待办正文。
        """,
        """
        AI Chat (QuickAsk) Diagnostic Log Bundle
        ========================================
        This archive contains redacted logs and runtime diagnostics for troubleshooting:
        - environment.json          : Extension version, OS/runtime info, storage sizes, and entity counts
        - settings-redacted.json    : Redacted global settings snapshot (proxy credentials & custom prompts redacted)
        - providers-redacted.json   : Redacted provider / web search / AI tool summary (NO API keys)
        - render-telemetry.md       : Local native rendering telemetry summary
        - recent-errors-redacted.json: Recent redacted error metadata (NO conversation text)
        - logs/                     : Rolling log files and in-memory tail buffer (re-redacted via SecretRedactor)

        Privacy guarantee: No API keys, DPAPI blobs, chat prompts/replies, memories, or todo contents are included.
        """);
}
