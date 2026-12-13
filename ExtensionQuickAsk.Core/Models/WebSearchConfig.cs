namespace ExtensionQuickAsk.Core.Models;

public static class WebSearchEngineIds
{
    public const string Auto = "auto";
    public const string Bing = "bing";
    public const string DuckDuckGo = "duckduckgo";
    public const string Tavily = "tavily";
    public const string Brave = "brave";
    public const string Serper = "serper";
    public const string Bocha = "bocha";
    public const string SearXng = "searxng";
}

public sealed record WebSearchEngineDescriptor(
    string EngineId,
    string DisplayName,
    string ShortName,
    string Subtitle,
    string DefaultBaseUrl,
    bool RequiresApiKey,
    bool RequiresBaseUrl,
    bool IsFreeZeroKey,
    string Description);

public static class WebSearchEngineMetadata
{
    public static readonly IReadOnlyList<WebSearchEngineDescriptor> AllEngines =
    [
        new(
            EngineId: WebSearchEngineIds.Auto,
            DisplayName: "自动（免 Key · Bing RSS 优先，DuckDuckGo 回退）",
            ShortName: "自动 (Bing/DDG)",
            Subtitle: "零配置开箱即用 · 优先 Bing RSS，失败或空结果时自动回退 DuckDuckGo",
            DefaultBaseUrl: string.Empty,
            RequiresApiKey: false,
            RequiresBaseUrl: false,
            IsFreeZeroKey: true,
            Description: "推荐默认模式，无需申请任何 API Key。自动复用全局 HTTP 代理设置；优先查询 Bing RSS，若网络异常或无命中自动回退至 DuckDuckGo HTML。"),
        new(
            EngineId: WebSearchEngineIds.Bing,
            DisplayName: "Bing RSS（免 Key）",
            ShortName: "Bing RSS",
            Subtitle: "结构化 XML 搜索源 · 国内外直连较稳，无需密钥",
            DefaultBaseUrl: "https://www.bing.com/search",
            RequiresApiKey: false,
            RequiresBaseUrl: false,
            IsFreeZeroKey: true,
            Description: "通过 Bing 官方 RSS 输出获取标题、链接、摘要与发布时间，无需 API Key，支持自定义端点地址（如反代镜像）。"),
        new(
            EngineId: WebSearchEngineIds.DuckDuckGo,
            DisplayName: "DuckDuckGo HTML（免 Key）",
            ShortName: "DuckDuckGo",
            Subtitle: "注重隐私的免密钥搜索源（海外访问或配合代理效果更佳）",
            DefaultBaseUrl: "https://html.duckduckgo.com/html/",
            RequiresApiKey: false,
            RequiresBaseUrl: false,
            IsFreeZeroKey: true,
            Description: "通过 DuckDuckGo 轻量 HTML 端点获取搜索结果，无需 API Key，支持按天/周/月/年筛选时效。"),
        new(
            EngineId: WebSearchEngineIds.Tavily,
            DisplayName: "Tavily Search API",
            ShortName: "Tavily",
            Subtitle: "专为 LLM 打造的 AI 搜索 API · 每月 1000 次免费额度，含答案摘要",
            DefaultBaseUrl: "https://api.tavily.com/search",
            RequiresApiKey: true,
            RequiresBaseUrl: false,
            IsFreeZeroKey: false,
            Description: "面向 AI Agent 优化的高质量搜索接口，直接返回清洗后的正文片段与综合摘要，并支持按时间范围检索。API Key 通过 DPAPI 加密保存。"),
        new(
            EngineId: WebSearchEngineIds.Brave,
            DisplayName: "Brave Search API",
            ShortName: "Brave",
            Subtitle: "独立索引的高速 REST JSON 搜索接口，支持时效过滤",
            DefaultBaseUrl: "https://api.search.brave.com/res/v1/web/search",
            RequiresApiKey: true,
            RequiresBaseUrl: false,
            IsFreeZeroKey: false,
            Description: "Brave 官方 Web Search API，具备独立网页索引与清晰的 freshness 时间过滤（天/周/月/年），延迟低且稳定。"),
        new(
            EngineId: WebSearchEngineIds.Serper,
            DisplayName: "Serper (Google Search API)",
            ShortName: "Serper",
            Subtitle: "高速直出 Google 搜索结果与 Knowledge Graph / Answer Box",
            DefaultBaseUrl: "https://google.serper.dev/search",
            RequiresApiKey: true,
            RequiresBaseUrl: false,
            IsFreeZeroKey: false,
            Description: "低延迟 Google 搜索 JSON API，返回自然搜索结果及 Google 答案框/知识图谱摘要，注册即赠免费查询额度。"),
        new(
            EngineId: WebSearchEngineIds.Bocha,
            DisplayName: "博查 Bocha AI Search",
            ShortName: "博查 Bocha",
            Subtitle: "中文与国内资讯检索表现优异 · 国内直连无需代理",
            DefaultBaseUrl: "https://api.bochaai.com/v1/web-search",
            RequiresApiKey: true,
            RequiresBaseUrl: false,
            IsFreeZeroKey: false,
            Description: "专为 AI 场景优化的中文友好搜索 API，国内直连低延迟，返回完整网页摘要与站点来源，支持按时效筛选。"),
        new(
            EngineId: WebSearchEngineIds.SearXng,
            DisplayName: "自建 SearXNG 实例",
            ShortName: "SearXNG",
            Subtitle: "开源自托管元搜索引擎 JSON API · 需填写实例 URL（密钥可选）",
            DefaultBaseUrl: "http://127.0.0.1:8080",
            RequiresApiKey: false,
            RequiresBaseUrl: true,
            IsFreeZeroKey: false,
            Description: "连接您本地或私有部署的 SearXNG 实例（需在实例 settings.yml 中启用 json 输出格式），数据完全可控；若实例开启了鉴权，可填写可选 Bearer Key。"),
    ];

    public static string NormalizeEngineId(string? engineId) => engineId?.Trim().ToLowerInvariant() switch
    {
        WebSearchEngineIds.Bing => WebSearchEngineIds.Bing,
        WebSearchEngineIds.DuckDuckGo => WebSearchEngineIds.DuckDuckGo,
        WebSearchEngineIds.Tavily => WebSearchEngineIds.Tavily,
        WebSearchEngineIds.Brave => WebSearchEngineIds.Brave,
        WebSearchEngineIds.Serper => WebSearchEngineIds.Serper,
        WebSearchEngineIds.Bocha => WebSearchEngineIds.Bocha,
        WebSearchEngineIds.SearXng => WebSearchEngineIds.SearXng,
        _ => WebSearchEngineIds.Auto,
    };

    public static WebSearchEngineDescriptor GetDescriptor(string? engineId)
    {
        var normalized = NormalizeEngineId(engineId);
        foreach (var item in AllEngines)
        {
            if (string.Equals(item.EngineId, normalized, StringComparison.Ordinal))
            {
                return item;
            }
        }

        return AllEngines[0];
    }

    public static string GetShortName(string? engineId) => GetDescriptor(engineId).ShortName;

    public static string GetDisplayName(string? engineId) => GetDescriptor(engineId).DisplayName;

    public static WebSearchEngineConfig CreateDefaultConfig(string? engineId)
    {
        var desc = GetDescriptor(engineId);
        return new WebSearchEngineConfig
        {
            EngineId = desc.EngineId,
            BaseUrl = desc.DefaultBaseUrl,
            EncryptedApiKey = null,
            ApiKeyHint = null,
            UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }
}

public sealed class WebSearchEngineConfig
{
    public string EngineId { get; set; } = WebSearchEngineIds.Auto;

    public string BaseUrl { get; set; } = string.Empty;

    public string? EncryptedApiKey { get; set; }

    public string? ApiKeyHint { get; set; }

    public long UpdatedAtUtc { get; set; }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(EncryptedApiKey);
}
