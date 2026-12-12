using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Providers;

public sealed class GeminiProvider : AiProviderBase
{
    public GeminiProvider(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
        : base(httpClientFactory)
    {
    }

    public override AiProviderType ProviderType => AiProviderType.Gemini;

    public override async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
        AiChatRequest request,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateConfigBeforeRequest(config, apiKey);

        var endpoint = ResolveStreamEndpoint(config.BaseUrl, request.Model);
        var jsonPayload = BuildGeminiPayload(request);
        var client = CreateHttpClient(globalSettings, out var shouldDispose);
        try
        {
            using var timeoutCts = CreateTimeoutTokenSource(globalSettings, cancellationToken);
            HttpResponseMessage response;
            try
            {
                response = await SendWithRetryAsync(
                    client,
                    () =>
                    {
                        var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                        {
                            Content = CreateJsonContent(jsonPayload),
                        };
                        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                        req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
                        ApplyCustomHeaders(req, config);
                        return req;
                    },
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutCts.Token,
                    maxRetries: 1,
                    defaultRetryDelayMs: HttpClientFactory is null ? 1000 : 10).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new AiProviderException(FormatNetworkError(ex, globalSettings.TimeoutSeconds), innerException: ex);
            }

            using (response)
            {
                await EnsureSuccessStatusCodeAsync(response, config.DisplayName, request.Model, timeoutCts.Token).ConfigureAwait(false);

                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (!string.IsNullOrWhiteSpace(mediaType) &&
                    mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) &&
                    !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
                {
                    var jsonBody = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                    foreach (var chunk in ParseGeminiEvent(jsonBody))
                    {
                        yield return chunk;
                    }

                    yield break;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                await foreach (var sse in SseStreamReader.ReadEventsAsync(stream, timeoutCts.Token).ConfigureAwait(false))
                {
                    var data = sse.Data.Trim();
                    if (string.IsNullOrEmpty(data) || string.Equals(data, "[DONE]", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (var chunk in ParseGeminiEvent(data))
                    {
                        yield return chunk;
                    }
                }
            }
        }
        finally
        {
            if (shouldDispose)
            {
                client.Dispose();
            }
        }
    }

    public override async Task<ModelFetchResult> FetchModelsAsync(
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken)
    {
        try
        {
            ValidateConfigBeforeRequest(config, apiKey);
            var trimmed = config.BaseUrl.Trim().TrimEnd('/');
            var endpoint = trimmed.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                ? $"{trimmed}/models"
                : $"{trimmed}/v1beta/models";

            var client = CreateHttpClient(globalSettings, out var shouldDispose);
            try
            {
                using var timeoutCts = CreateTimeoutTokenSource(globalSettings with { TimeoutSeconds = Math.Clamp(globalSettings.TimeoutSeconds, 10, 30) }, cancellationToken);
                using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
                req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
                ApplyCustomHeaders(req, config);

                using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
                await EnsureSuccessStatusCodeAsync(resp, config.DisplayName, "models", timeoutCts.Token).ConfigureAwait(false);

                var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                var models = ParseGeminiModelList(body);
                return models.Count > 0
                    ? new ModelFetchResult(true, models, $"已自动获取 {models.Count} 个 Gemini 模型")
                    : new ModelFetchResult(false, [], $"[{config.DisplayName}] 未返回可用模型列表。");
            }
            finally
            {
                if (shouldDispose)
                {
                    client.Dispose();
                }
            }
        }
        catch (AiProviderException ex)
        {
            return new ModelFetchResult(false, [], ex.Message);
        }
        catch (Exception ex)
        {
            return new ModelFetchResult(false, [], FormatNetworkError(ex, globalSettings.TimeoutSeconds));
        }
    }

    private static List<AiModelInfo> ParseGeminiModelList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("models", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<AiModelInfo>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array)
            {
                var supportsGenerate = methods.EnumerateArray().Any(m =>
                    m.ValueKind == JsonValueKind.String &&
                    string.Equals(m.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase));
                if (!supportsGenerate)
                {
                    continue;
                }
            }

            if (!item.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var rawName = nameProp.GetString() ?? string.Empty;
            var id = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                ? rawName["models/".Length..]
                : rawName;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            int? inputLimit = item.TryGetProperty("inputTokenLimit", out var limitProp) && limitProp.TryGetInt32(out var l) && l > 0
                ? l
                : null;
            var info = AiModelInfo.InferMetadata(id, inputLimit, apiVision: id.Contains("gemini", StringComparison.OrdinalIgnoreCase));
            if (item.TryGetProperty("displayName", out var disp) && disp.ValueKind == JsonValueKind.String)
            {
                info.DisplayName = disp.GetString();
            }

            list.Add(info);
        }

        return list.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string BuildGeminiPayload(AiChatRequest request)
    {
        var hasImages = request.Messages.Any(m => m.Attachments is { Count: > 0 } atts && atts.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)));
        if (!hasImages)
        {
            var contents = new List<GeminiContentDto>();
            foreach (var msg in request.Messages)
            {
                var role = string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase)
                    ? "model"
                    : "user";
                contents.Add(new GeminiContentDto
                {
                    Role = role,
                    Parts = [new GeminiPartDto { Text = msg.Content }],
                });
            }

            var dto = new GeminiRequestDto
            {
                SystemInstruction = string.IsNullOrWhiteSpace(request.SystemPrompt)
                    ? null
                    : new GeminiContentDto
                    {
                        Parts = [new GeminiPartDto { Text = request.SystemPrompt.Trim() }],
                    },
                Contents = contents,
                GenerationConfig = new GeminiGenerationConfigDto
                {
                    Temperature = Math.Clamp(request.Temperature, 0.0, 2.0),
                },
            };

            return JsonSerializer.Serialize(dto, ProviderJsonContext.Default.GeminiRequestDto);
        }

        var root = new JsonObject
        {
            ["generationConfig"] = new JsonObject
            {
                ["temperature"] = Math.Clamp(request.Temperature, 0.0, 2.0),
            },
        };
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            var sysParts = new JsonArray();
            sysParts.Add((JsonNode)new JsonObject { ["text"] = request.SystemPrompt.Trim() });
            root["systemInstruction"] = new JsonObject
            {
                ["parts"] = sysParts,
            };
        }

        var contentsArr = new JsonArray();
        foreach (var msg in request.Messages)
        {
            var role = string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) ? "model" : "user";
            var parts = new JsonArray();
            if (msg.Attachments is { Count: > 0 })
            {
                foreach (var img in msg.Attachments.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)))
                {
                    parts.Add((JsonNode)new JsonObject
                    {
                        ["inlineData"] = new JsonObject
                        {
                            ["mimeType"] = img.MimeType,
                            ["data"] = img.Base64Data,
                        },
                    });
                }
            }

            parts.Add((JsonNode)new JsonObject { ["text"] = msg.Content });
            contentsArr.Add((JsonNode)new JsonObject
            {
                ["role"] = role,
                ["parts"] = parts,
            });
        }

        root["contents"] = contentsArr;
        return root.ToJsonString();
    }

    private static string ResolveStreamEndpoint(string baseUrl, string model)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.Contains(":streamGenerateContent", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed.Contains("alt=sse", StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : $"{trimmed}{(trimmed.Contains('?') ? '&' : '?')}alt=sse";
        }

        var normalizedModel = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? model["models/".Length..]
            : model;

        if (trimmed.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            return $"{trimmed}/models/{Uri.EscapeDataString(normalizedModel)}:streamGenerateContent?alt=sse";
        }

        return $"{trimmed}/v1beta/models/{Uri.EscapeDataString(normalizedModel)}:streamGenerateContent?alt=sse";
    }

    private static IEnumerable<AiStreamChunk> ParseGeminiEvent(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            yield break;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var errObj) && errObj.ValueKind == JsonValueKind.Object)
            {
                var detail = ExtractServerErrorMessage(json);
                throw new AiProviderException($"[Gemini] 接口返回错误：{(string.IsNullOrWhiteSpace(detail) ? "未知错误" : detail)}");
            }

            if (root.TryGetProperty("usageMetadata", out var usageMeta) && usageMeta.ValueKind == JsonValueKind.Object)
            {
                var inTok = usageMeta.TryGetProperty("promptTokenCount", out var p) && p.TryGetInt32(out var pv) && pv > 0 ? pv : 0;
                var outTok = usageMeta.TryGetProperty("candidatesTokenCount", out var c) && c.TryGetInt32(out var cv) && cv > 0 ? cv : 0;
                var cacheTok = usageMeta.TryGetProperty("cachedContentTokenCount", out var cc) && cc.TryGetInt32(out var ccv) && ccv > 0 ? ccv : 0;
                if (inTok > 0 || outTok > 0)
                {
                    yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, inTok, outTok, cacheTok);
                }
            }

            if (!root.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array ||
                candidates.GetArrayLength() == 0)
            {
                yield break;
            }

            var first = candidates[0];
            if (!first.TryGetProperty("content", out var content) ||
                content.ValueKind != JsonValueKind.Object ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.ValueKind != JsonValueKind.Array)
            {
                yield break;
            }

            foreach (var part in parts.EnumerateArray())
            {
                if (!part.TryGetProperty("text", out var textProp) || textProp.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var text = textProp.GetString();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                var isThought = part.TryGetProperty("thought", out var thoughtProp) &&
                                thoughtProp.ValueKind == JsonValueKind.True;
                yield return new AiStreamChunk(isThought ? AiChunkKind.Reasoning : AiChunkKind.Content, text);
            }
        }
    }
}
