using ExtensionQuickAsk.Core.Localization;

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
    private static readonly (string EngineId, string DefaultBaseUrl, bool RequiresApiKey, bool RequiresBaseUrl, bool IsFreeZeroKey)[] EngineSpecs =
    [
        (WebSearchEngineIds.Auto, string.Empty, false, false, true),
        (WebSearchEngineIds.Bing, "https://www.bing.com/search", false, false, true),
        (WebSearchEngineIds.DuckDuckGo, "https://html.duckduckgo.com/html/", false, false, true),
        (WebSearchEngineIds.Tavily, "https://api.tavily.com/search", true, false, false),
        (WebSearchEngineIds.Brave, "https://api.search.brave.com/res/v1/web/search", true, false, false),
        (WebSearchEngineIds.Serper, "https://google.serper.dev/search", true, false, false),
        (WebSearchEngineIds.Bocha, "https://api.bochaai.com/v1/web-search", true, false, false),
        (WebSearchEngineIds.SearXng, "http://127.0.0.1:8080", false, true, false),
    ];

    public static IReadOnlyList<WebSearchEngineDescriptor> AllEngines => BuildAllEngines();

    private static WebSearchEngineDescriptor[] BuildAllEngines()
    {
        var list = new WebSearchEngineDescriptor[EngineSpecs.Length];
        for (var i = 0; i < EngineSpecs.Length; i++)
        {
            var s = EngineSpecs[i];
            list[i] = new WebSearchEngineDescriptor(
                EngineId: s.EngineId,
                DisplayName: CoreStrings.WebSearchEngineDisplayName(s.EngineId),
                ShortName: CoreStrings.WebSearchEngineShortName(s.EngineId),
                Subtitle: CoreStrings.WebSearchEngineSubtitle(s.EngineId),
                DefaultBaseUrl: s.DefaultBaseUrl,
                RequiresApiKey: s.RequiresApiKey,
                RequiresBaseUrl: s.RequiresBaseUrl,
                IsFreeZeroKey: s.IsFreeZeroKey,
                Description: CoreStrings.WebSearchEngineDescription(s.EngineId));
        }

        return list;
    }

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
