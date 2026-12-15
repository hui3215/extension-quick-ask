using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Providers;

public abstract class AiProviderBase : IAiChatProvider
{
    private static readonly ConcurrentDictionary<string, HttpClient> PooledClients = new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<GlobalChatSettings, HttpClient>? _httpClientFactory;

    protected AiProviderBase(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
    {
        _httpClientFactory = httpClientFactory;
    }

    protected Func<GlobalChatSettings, HttpClient>? HttpClientFactory => _httpClientFactory;

    public abstract AiProviderType ProviderType { get; }

    public abstract IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
        AiChatRequest request,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken);

    public virtual async Task<ConnectionTestResult> TestConnectionAsync(
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken,
        string? overrideModel = null)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var targetModel = string.IsNullOrWhiteSpace(overrideModel) ? config.DefaultModel : overrideModel.Trim();
            ValidateConfigBeforeRequest(config, apiKey);

            var resolved = ModelCatalogService.Default.ResolveModel(config, targetModel, globalSettings);
            var testMaxOut = Math.Min(resolved.MaxOutputTokens.Value, 1024);
            var testRequest = new AiChatRequest(
                Model: targetModel,
                SystemPrompt: null,
                Messages: [new AiChatMessage(ChatMessageRole.User, "Hi. Reply with OK.")],
                Temperature: resolved.SupportsTemperature.Value ? 0.1 : null,
                MaxOutputTokens: testMaxOut,
                ReasoningEffort: null,
                IsReasoningEffortExplicit: false,
                ReasoningStrategy: ReasoningMappingStrategy.None,
                SupportsTemperature: resolved.SupportsTemperature.Value);

            var testSettings = globalSettings with
            {
                TimeoutSeconds = Math.Clamp(globalSettings.TimeoutSeconds, 10, 30),
            };

            var receivedAny = false;
            await foreach (var chunk in StreamChatAsync(testRequest, config, apiKey, testSettings, cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(chunk.Text))
                {
                    receivedAny = true;
                    break;
                }
            }

            sw.Stop();
            if (!receivedAny)
            {
                return new ConnectionTestResult(
                    Success: false,
                    Message: $"接口返回了 HTTP 200，但未解析到任何有效回复内容。请检查 Base URL（{config.BaseUrl}）与所选平台协议/模型（{targetModel}）是否匹配。",
                    ElapsedMs: sw.ElapsedMilliseconds,
                    HttpStatusCode: 200);
            }

            return new ConnectionTestResult(
                Success: true,
                Message: $"连接成功（模型：{targetModel}，首字延迟 {sw.ElapsedMilliseconds} ms）",
                ElapsedMs: sw.ElapsedMilliseconds,
                HttpStatusCode: 200);
        }
        catch (AiProviderException ex)
        {
            sw.Stop();
            return new ConnectionTestResult(false, ex.Message, sw.ElapsedMilliseconds, ex.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return new ConnectionTestResult(false, "连通性测试已取消。", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ConnectionTestResult(false, FormatNetworkError(ex, globalSettings.TimeoutSeconds), sw.ElapsedMilliseconds);
        }
    }

    public abstract Task<ModelFetchResult> FetchModelsAsync(
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken);

    public static HttpClient GetPooledHttpClient(GlobalChatSettings settings)
    {
        var proxyKey = settings.HttpProxy?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(proxyKey) && !Uri.TryCreate(proxyKey, UriKind.Absolute, out _))
        {
            throw new AiProviderException($"HTTP 代理地址格式无效：{settings.HttpProxy}（示例：http://127.0.0.1:7890）。");
        }

        return PooledClients.GetOrAdd(proxyKey, static key =>
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                EnableMultipleHttp2Connections = true,
                ConnectTimeout = TimeSpan.FromSeconds(25),
            };

            if (!string.IsNullOrEmpty(key) && Uri.TryCreate(key, UriKind.Absolute, out var proxyUri))
            {
                handler.Proxy = new WebProxy(proxyUri);
                handler.UseProxy = true;
            }

            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        });
    }

    internal static int GetPooledClientCountForTesting() => PooledClients.Count;

    protected HttpClient CreateHttpClient(GlobalChatSettings settings, out bool shouldDispose)
    {
        if (_httpClientFactory is not null)
        {
            shouldDispose = false;
            return _httpClientFactory(settings);
        }

        shouldDispose = false;
        return GetPooledHttpClient(settings);
    }

    protected static async Task<HttpResponseMessage> SendWithRetryAsync(
        HttpClient client,
        Func<HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken,
        int maxRetries = 1,
        int defaultRetryDelayMs = 1200)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = requestFactory();
            HttpResponseMessage? response = null;
            try
            {
                response = await client.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
                if (attempt < maxRetries && IsTransientStatusCode(response.StatusCode))
                {
                    var delayMs = ResolveRetryDelayMs(response, defaultRetryDelayMs);
                    response.Dispose();
                    if (delayMs > 0)
                    {
                        await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
                    }

                    continue;
                }

                return response;
            }
            catch (HttpRequestException) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
            {
                response?.Dispose();
                if (defaultRetryDelayMs > 0)
                {
                    await Task.Delay(Math.Min(defaultRetryDelayMs, 1500), cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private static bool IsTransientStatusCode(HttpStatusCode code) => code is
        HttpStatusCode.TooManyRequests or
        HttpStatusCode.BadGateway or
        HttpStatusCode.ServiceUnavailable or
        HttpStatusCode.GatewayTimeout;

    private static int ResolveRetryDelayMs(HttpResponseMessage response, int fallbackMs)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
        {
            return (int)Math.Clamp(delta.TotalMilliseconds, 100, 3000);
        }

        if (retryAfter?.Date is DateTimeOffset date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            if (diff > TimeSpan.Zero)
            {
                return (int)Math.Clamp(diff.TotalMilliseconds, 100, 3000);
            }
        }

        return Math.Clamp(fallbackMs, 0, 3000);
    }

    protected static CancellationTokenSource CreateTimeoutTokenSource(GlobalChatSettings settings, CancellationToken userToken)
    {
        var timeoutSeconds = Math.Clamp(settings.TimeoutSeconds, 5, 600);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(userToken);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        return cts;
    }

    protected virtual void ValidateConfigBeforeRequest(ProviderConfig config, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(config.BaseUrl) || !Uri.TryCreate(config.BaseUrl.Trim(), UriKind.Absolute, out _))
        {
            throw new AiProviderException($"[{config.DisplayName}] Base URL 无效，请在「模型与 API 配置」中检查地址。");
        }

        if (string.IsNullOrWhiteSpace(config.DefaultModel))
        {
            throw new AiProviderException($"[{config.DisplayName}] 未配置默认模型名称。");
        }

        if (string.IsNullOrWhiteSpace(apiKey) && !IsLocalEndpoint(config.BaseUrl))
        {
            throw new AiProviderException($"[{config.DisplayName}] 尚未配置 API Key，请前往「模型与 API 配置」填写密钥。");
        }
    }

    protected static bool IsLocalEndpoint(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "::1", StringComparison.OrdinalIgnoreCase);
    }

    protected static async Task EnsureSuccessStatusCodeAsync(
        HttpResponseMessage response,
        string providerName,
        string model,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var statusCode = (int)response.StatusCode;
        var rawBody = string.Empty;
        try
        {
            rawBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // ignore body read failures
        }

        var detail = ExtractServerErrorMessage(rawBody);
        var detailSuffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" 详情：{detail}";

        var friendly = statusCode switch
        {
            400 => $"[{providerName}] 请求参数错误 (400)，请检查模型名称（{model}）或请求参数。{detailSuffix}",
            401 => $"[{providerName}] API Key 认证失败 (401)：密钥无效或已过期，请检查配置。{detailSuffix}",
            403 => $"[{providerName}] 访问被拒绝 (403)：当前密钥无权访问此接口或模型（{model}）。{detailSuffix}",
            404 => $"[{providerName}] 接口或模型不存在 (404)：请检查 Base URL 与模型名称（{model}）。{detailSuffix}",
            429 => $"[{providerName}] 触发限流或余额不足 (429)：请求过于频繁或配额已用尽，请稍后重试。{detailSuffix}",
            >= 500 and < 600 => $"[{providerName}] 服务端暂时异常 ({statusCode})，请稍后重试。{detailSuffix}",
            _ => $"[{providerName}] 请求失败 (HTTP {statusCode})。{detailSuffix}",
        };

        throw new AiProviderException(friendly, statusCode);
    }

    protected static string FormatNetworkError(Exception ex, int timeoutSeconds)
    {
        if (ex is AiProviderException providerEx)
        {
            return providerEx.Message;
        }

        if (ex is TaskCanceledException or OperationCanceledException)
        {
            return $"请求超时（超过 {timeoutSeconds} 秒未响应），请检查网络连接、Base URL 或 HTTP 代理设置。";
        }

        if (ex is HttpRequestException httpEx)
        {
            var reason = httpEx.InnerException?.Message ?? httpEx.Message;
            return $"网络连接失败：{SanitizeErrorText(reason)}。请检查 Base URL、网络或 HTTP 代理配置。";
        }

        return $"请求发生异常：{SanitizeErrorText(ex.Message)}";
    }

    protected static string ExtractServerErrorMessage(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return string.Empty;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var err))
                {
                    if (err.ValueKind == JsonValueKind.String)
                    {
                        return SanitizeErrorText(err.GetString() ?? string.Empty);
                    }

                    if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                    {
                        return SanitizeErrorText(msg.GetString() ?? string.Empty);
                    }
                }

                if (root.TryGetProperty("message", out var topMsg) && topMsg.ValueKind == JsonValueKind.String)
                {
                    return SanitizeErrorText(topMsg.GetString() ?? string.Empty);
                }
            }
        }
        catch (JsonException)
        {
            // fallback to plain snippet
        }

        var compact = rawBody.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        if (compact.Length > 200)
        {
            compact = compact[..200] + "…";
        }

        return SanitizeErrorText(compact);
    }

    protected static string SanitizeErrorText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        // Prevent accidental key echoing if an upstream server reflects bearer tokens or keys
        var sanitized = text;
        if (sanitized.Length > 260)
        {
            sanitized = sanitized[..260] + "…";
        }

        return sanitized;
    }

    protected static StringContent CreateJsonContent(string json) =>
        new(json, Encoding.UTF8, "application/json");

    protected static void ApplyCustomHeaders(HttpRequestMessage request, ProviderConfig config)
    {
        if (config.CustomHeaders is not { Count: > 0 })
        {
            return;
        }

        foreach (var (rawKey, rawValue) in config.CustomHeaders)
        {
            var key = rawKey?.Trim();
            var value = rawValue?.Trim();
            if (string.IsNullOrWhiteSpace(key) ||
                string.IsNullOrWhiteSpace(value) ||
                string.Equals(key, "Host", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "Content-Length", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            request.Headers.Remove(key);
            request.Headers.TryAddWithoutValidation(key, value);
        }
    }
}
