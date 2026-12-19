using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;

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

    /// <summary>
    /// Optional override for connection and first-byte timeout. When null, derived from <see cref="GlobalChatSettings.TimeoutSeconds"/>.
    /// </summary>
    public TimeSpan? ConnectTimeoutOverride { get; init; }

    /// <summary>
    /// Optional override for per-chunk stream idle timeout. When null, derived from <see cref="GlobalChatSettings.TimeoutSeconds"/>.
    /// </summary>
    public TimeSpan? StreamIdleTimeoutOverride { get; init; }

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
        var targetModel = string.IsNullOrWhiteSpace(overrideModel) ? config.DefaultModel : overrideModel.Trim();
        Uri.TryCreate(config.BaseUrl?.Trim(), UriKind.Absolute, out var targetUri);
        var proxyInfo = NetworkProxyResolver.ResolveEffectiveProxy(config.ProxyUrl, globalSettings.HttpProxy, targetUri, throwOnInvalid: false);
        var endpointPreview = ProviderProtocols.ResolveEndpointPreview(config.Protocol, config.BaseUrl, targetModel, config.ProviderId);

        DiagnosticLogger.Log(
            "ConnectivityTest",
            $"START provider={config.ProviderId} protocol={config.Protocol} model={targetModel} endpoint={endpointPreview} proxy={proxyInfo.DisplayLabel}");

        try
        {
            ValidateConfigBeforeRequest(config, apiKey);

            var resolved = ModelCatalogService.Default.ResolveModel(config, targetModel, globalSettings);
            var testMaxOut = Math.Min(resolved.MaxOutputTokens.Value, 2048);
            var testReasoningLevel = SelectLightestTestReasoningLevel(resolved);
            var testReasoningStrategy = resolved.SupportsReasoning.Value && testReasoningLevel is not null
                ? resolved.ReasoningStrategy
                : ReasoningMappingStrategy.None;
            var testRequest = new AiChatRequest(
                Model: targetModel,
                SystemPrompt: null,
                Messages: [new AiChatMessage(ChatMessageRole.User, "Hi. Reply with OK.")],
                Temperature: resolved.SupportsTemperature.Value ? 0.1 : null,
                MaxOutputTokens: testMaxOut,
                ReasoningEffort: testReasoningLevel,
                IsReasoningEffortExplicit: testReasoningLevel is not null,
                ReasoningStrategy: testReasoningStrategy,
                SupportsTemperature: resolved.SupportsTemperature.Value);

            var testTimeoutSeconds = Math.Clamp(globalSettings.TimeoutSeconds, 10, 20);
            var testSettings = globalSettings with
            {
                TimeoutSeconds = testTimeoutSeconds,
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
                var emptyMsg = $"接口返回了 HTTP 200，但未解析到任何有效回复内容。请检查 Base URL（{config.BaseUrl}）与所选 API 格式/模型（{targetModel}）是否匹配。（代理：{proxyInfo.DisplayLabel}）";
                DiagnosticLogger.Log("ConnectivityTest", $"EMPTY_200 elapsed={sw.ElapsedMilliseconds}ms {emptyMsg}");
                return new ConnectionTestResult(
                    Success: false,
                    Message: emptyMsg,
                    ElapsedMs: sw.ElapsedMilliseconds,
                    HttpStatusCode: 200);
            }

            var okMsg = $"连接成功（模型：{targetModel}，首字延迟 {sw.ElapsedMilliseconds} ms，{proxyInfo.DisplayLabel}）";
            DiagnosticLogger.Log("ConnectivityTest", $"OK elapsed={sw.ElapsedMilliseconds}ms provider={config.ProviderId} model={targetModel}");
            return new ConnectionTestResult(
                Success: true,
                Message: okMsg,
                ElapsedMs: sw.ElapsedMilliseconds,
                HttpStatusCode: 200);
        }
        catch (AiProviderException ex)
        {
            sw.Stop();
            var diagMsg = AppendNetworkDiagnosticHint(ex.Message, ex.StatusCode, proxyInfo, endpointPreview, sw.ElapsedMilliseconds);
            DiagnosticLogger.Log("ConnectivityTest", $"FAIL status={ex.StatusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"} elapsed={sw.ElapsedMilliseconds}ms msg={diagMsg} inner={ex.InnerException?.GetType().Name}:{ex.InnerException?.Message}");
            return new ConnectionTestResult(false, diagMsg, sw.ElapsedMilliseconds, ex.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            var msg = sw.Elapsed >= TimeSpan.FromSeconds(10)
                ? $"连接超时未响应（耗时 {sw.Elapsed.TotalSeconds:0.1}s · {proxyInfo.DisplayLabel} · 端点：{endpointPreview}）。如访问海外接口，请在配置页填写本地代理地址（如 http://127.0.0.1:7890）。"
                : "连通性测试已取消。";
            DiagnosticLogger.Log("ConnectivityTest", $"CANCELED elapsed={sw.ElapsedMilliseconds}ms msg={msg}");
            return new ConnectionTestResult(false, msg, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var formatted = AppendNetworkDiagnosticHint(
                FormatNetworkError(ex, Math.Clamp(globalSettings.TimeoutSeconds, 10, 20)),
                statusCode: null,
                proxyInfo,
                endpointPreview,
                sw.ElapsedMilliseconds);
            DiagnosticLogger.Log("ConnectivityTest", $"EXCEPTION elapsed={sw.ElapsedMilliseconds}ms type={ex.GetType().Name} msg={formatted} raw={ex.Message}");
            return new ConnectionTestResult(false, formatted, sw.ElapsedMilliseconds);
        }
    }

    private static string AppendNetworkDiagnosticHint(
        string message,
        int? statusCode,
        EffectiveProxyInfo proxyInfo,
        string endpointPreview,
        long elapsedMs)
    {
        if (statusCode.HasValue)
        {
            return message;
        }

        var extra = $"（耗时 {elapsedMs / 1000.0:0.1}s · {proxyInfo.DisplayLabel} · 端点：{endpointPreview}）";
        return message.Contains(proxyInfo.DisplayLabel, StringComparison.Ordinal)
            ? message
            : $"{message} {extra}";
    }

    private static string? SelectLightestTestReasoningLevel(ResolvedModelConfig resolved)
    {
        if (!resolved.SupportsReasoning.Value || resolved.SupportedReasoningLevels.Count == 0)
        {
            return null;
        }

        foreach (var candidate in new[] { "off", "minimal", "low" })
        {
            if (resolved.SupportedReasoningLevels.Any(l => string.Equals(l, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return null;
    }

    public abstract Task<ModelFetchResult> FetchModelsAsync(
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken);

    public static HttpClient GetPooledHttpClient(GlobalChatSettings settings, ProviderConfig? config = null)
    {
        Uri? targetUri = null;
        if (!string.IsNullOrWhiteSpace(config?.BaseUrl))
        {
            Uri.TryCreate(config.BaseUrl.Trim(), UriKind.Absolute, out targetUri);
        }

        EffectiveProxyInfo proxyInfo;
        try
        {
            proxyInfo = NetworkProxyResolver.ResolveEffectiveProxy(
                config?.ProxyUrl,
                settings.HttpProxy,
                targetUri,
                throwOnInvalid: true);
        }
        catch (ArgumentException ex)
        {
            throw new AiProviderException(ex.Message, innerException: ex);
        }

        return PooledClients.GetOrAdd(proxyInfo.PoolKey, _ =>
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                EnableMultipleHttp2Connections = true,
                ConnectTimeout = TimeSpan.FromSeconds(15),
            };

            if (proxyInfo.Mode == ProxyResolutionMode.ForceDirect)
            {
                handler.UseProxy = false;
            }
            else if (proxyInfo.ProxyUri is not null)
            {
                handler.Proxy = CreateLoopbackBypassProxy(proxyInfo.ProxyUri);
                handler.UseProxy = true;
            }

            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        });
    }

    internal static int GetPooledClientCountForTesting() => PooledClients.Count;

    protected HttpClient CreateHttpClient(GlobalChatSettings settings, out bool shouldDispose) =>
        CreateHttpClient(settings, config: null, out shouldDispose);

    protected HttpClient CreateHttpClient(GlobalChatSettings settings, ProviderConfig? config, out bool shouldDispose)
    {
        if (_httpClientFactory is not null)
        {
            shouldDispose = false;
            return _httpClientFactory(settings);
        }

        shouldDispose = false;
        return GetPooledHttpClient(settings, config);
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

    public static IWebProxy CreateLoopbackBypassProxy(Uri proxyUri) =>
        new LocalBypassWebProxy(proxyUri);

    public static bool IsLoopbackUri(Uri? uri) =>
        LocalBypassWebProxy.IsLocalBypassDestination(uri);

    protected static CancellationTokenSource CreateTimeoutTokenSource(GlobalChatSettings settings, CancellationToken userToken)
    {
        var timeoutSeconds = Math.Clamp(settings.TimeoutSeconds, 5, 600);
        return CreatePhaseTimeoutTokenSource(TimeSpan.FromSeconds(timeoutSeconds), userToken);
    }

    protected static CancellationTokenSource CreatePhaseTimeoutTokenSource(TimeSpan timeout, CancellationToken userToken)
    {
        var effective = timeout > TimeSpan.Zero ? timeout : TimeSpan.FromMilliseconds(50);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(userToken);
        cts.CancelAfter(effective);
        return cts;
    }

    protected TimeSpan ResolveConnectTimeout(GlobalChatSettings settings)
    {
        if (ConnectTimeoutOverride is { } ov && ov > TimeSpan.Zero)
        {
            return ov;
        }

        return TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 5, 600));
    }

    protected TimeSpan ResolveStreamIdleTimeout(GlobalChatSettings settings)
    {
        if (StreamIdleTimeoutOverride is { } ov && ov > TimeSpan.Zero)
        {
            return ov;
        }

        var connectSeconds = Math.Clamp(settings.TimeoutSeconds, 5, 600);
        var idleSeconds = connectSeconds <= 60
            ? connectSeconds
            : Math.Clamp(connectSeconds / 2, 45, 120);
        return TimeSpan.FromSeconds(idleSeconds);
    }

    protected static int ResolveDisplayTimeoutSeconds(TimeSpan timeout, int fallbackSeconds)
    {
        if (timeout <= TimeSpan.Zero)
        {
            return Math.Clamp(fallbackSeconds, 1, 600);
        }

        return Math.Max(1, (int)Math.Ceiling(timeout.TotalSeconds));
    }

    protected static TimeSpan ComputeRemainingFirstChunkTimeout(TimeSpan connectTimeout, TimeSpan elapsed)
    {
        var remaining = connectTimeout - elapsed;
        if (remaining <= TimeSpan.Zero)
        {
            return TimeSpan.FromMilliseconds(1);
        }

        return remaining;
    }

    protected static async Task<string> ReadResponseStringWithTimeoutAsync(
        HttpContent content,
        TimeSpan connectTimeout,
        CancellationToken phaseToken,
        CancellationToken userCancellationToken)
    {
        try
        {
            return await content.ReadAsStringAsync(phaseToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!userCancellationToken.IsCancellationRequested)
        {
            var seconds = ResolveDisplayTimeoutSeconds(connectTimeout, 120);
            throw new AiProviderException(FormatNetworkError(ex, seconds), innerException: ex);
        }
    }

    protected static async Task<Stream> ReadResponseStreamWithTimeoutAsync(
        HttpContent content,
        TimeSpan connectTimeout,
        CancellationToken phaseToken,
        CancellationToken userCancellationToken)
    {
        try
        {
            return await content.ReadAsStreamAsync(phaseToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!userCancellationToken.IsCancellationRequested)
        {
            var seconds = ResolveDisplayTimeoutSeconds(connectTimeout, 120);
            throw new AiProviderException(FormatNetworkError(ex, seconds), innerException: ex);
        }
    }

    protected static async IAsyncEnumerable<SseEvent> ReadSseEventsWithIdleTimeoutAsync(
        Stream rawStream,
        TimeSpan firstChunkTimeout,
        TimeSpan chunkIdleTimeout,
        TimeSpan configuredConnectTimeout,
        [EnumeratorCancellation] CancellationToken userCancellationToken)
    {
        var effectiveFirstTimeout = firstChunkTimeout > TimeSpan.Zero
            ? firstChunkTimeout
            : TimeSpan.FromMilliseconds(50);
        var effectiveIdleTimeout = chunkIdleTimeout > TimeSpan.Zero
            ? chunkIdleTimeout
            : TimeSpan.FromSeconds(60);

        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(userCancellationToken);
        idleCts.CancelAfter(effectiveFirstTimeout);

        using var trackedStream = new IdleTimeoutTrackingStream(rawStream, idleCts, effectiveIdleTimeout);
        await using var enumerator = SseStreamReader.ReadEventsAsync(trackedStream, idleCts.Token)
            .GetAsyncEnumerator(idleCts.Token);

        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!userCancellationToken.IsCancellationRequested && idleCts.IsCancellationRequested)
            {
                throw CreateStreamTimeoutException(trackedStream.HasReceivedAnyBytes, configuredConnectTimeout, effectiveIdleTimeout, ex);
            }
            catch (IOException ex) when (!userCancellationToken.IsCancellationRequested && idleCts.IsCancellationRequested)
            {
                throw CreateStreamTimeoutException(trackedStream.HasReceivedAnyBytes, configuredConnectTimeout, effectiveIdleTimeout, ex);
            }

            if (!hasNext)
            {
                break;
            }

            trackedStream.RefreshIdleTimer();
            yield return enumerator.Current;
        }
    }

    private static AiProviderException CreateStreamTimeoutException(
        bool hasReceivedAnyBytes,
        TimeSpan configuredConnectTimeout,
        TimeSpan chunkIdleTimeout,
        Exception innerException)
    {
        if (!hasReceivedAnyBytes)
        {
            var seconds = ResolveDisplayTimeoutSeconds(configuredConnectTimeout, 120);
            return new AiProviderException(FormatNetworkError(new TimeoutException("First-byte timeout", innerException), seconds), innerException: innerException);
        }

        var idleSeconds = ResolveDisplayTimeoutSeconds(chunkIdleTimeout, 60);
        return new AiProviderException(
            $"流式响应空闲超时（连续超过 {idleSeconds} 秒未收到新数据），已保留已生成内容，可点击继续生成或稍后重试。",
            innerException: innerException);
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

        return IsLoopbackUri(uri);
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

        if (ex is TaskCanceledException or OperationCanceledException or TimeoutException)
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
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                root = root[0];
            }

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
        var sanitized = SanitizeErrorText(compact);
        if (sanitized.Length > 200)
        {
            sanitized = sanitized[..200] + "…";
        }

        return sanitized;
    }

    public static string SanitizeErrorText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        // Redact secrets BEFORE truncating to 260 characters so credentials spanning the
        // truncation boundary cannot leak partial prefixes.
        var working = text.Length > 4096 ? text[..4096] : text;
        var sanitized = SecretRedactor.Redact(working);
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

    private sealed class IdleTimeoutTrackingStream : Stream
    {
        private readonly Stream _inner;
        private readonly CancellationTokenSource _idleCts;
        private readonly TimeSpan _idleTimeout;
        private volatile bool _hasReceivedAnyBytes;
        private volatile bool _disposed;

        public IdleTimeoutTrackingStream(Stream inner, CancellationTokenSource idleCts, TimeSpan idleTimeout)
        {
            _inner = inner;
            _idleCts = idleCts;
            _idleTimeout = idleTimeout;
        }

        public bool HasReceivedAnyBytes => _hasReceivedAnyBytes;

        public override bool CanRead => _inner.CanRead;

        public override bool CanSeek => _inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public void RefreshIdleTimer()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (!_idleCts.IsCancellationRequested)
                {
                    _idleCts.CancelAfter(_idleTimeout);
                }
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public override void Flush() => _inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                MarkActivity();
            }

            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = _inner.Read(buffer);
            if (read > 0)
            {
                MarkActivity();
            }

            return read;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var read = await _inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
            if (read > 0)
            {
                MarkActivity();
            }

            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read > 0)
            {
                MarkActivity();
            }

            return read;
        }

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            base.Dispose(disposing);
        }

        private void MarkActivity()
        {
            _hasReceivedAnyBytes = true;
            RefreshIdleTimer();
        }
    }
}
