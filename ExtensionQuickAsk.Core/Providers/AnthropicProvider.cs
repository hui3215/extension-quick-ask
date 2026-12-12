using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Providers;

public sealed class AnthropicProvider : AiProviderBase
{
    public const string AnthropicApiVersion = "2023-06-01";

    public AnthropicProvider(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
        : base(httpClientFactory)
    {
    }

    public override AiProviderType ProviderType => AiProviderType.Anthropic;

    public override async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
        AiChatRequest request,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateConfigBeforeRequest(config, apiKey);

        var endpoint = ResolveMessagesEndpoint(config.BaseUrl);
        var jsonPayload = BuildAnthropicPayload(request);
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
                        req.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
                        req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicApiVersion);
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
                    foreach (var chunk in ParseNonStreamingAnthropicJson(jsonBody))
                    {
                        yield return chunk;
                    }

                    yield break;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                await foreach (var sse in SseStreamReader.ReadEventsAsync(stream, timeoutCts.Token).ConfigureAwait(false))
                {
                    var data = sse.Data.Trim();
                    if (string.IsNullOrEmpty(data))
                    {
                        continue;
                    }

                    foreach (var chunk in ParseAnthropicEvent(sse.EventType, data))
                    {
                        yield return chunk;
                    }

                    if (string.Equals(sse.EventType, "message_stop", StringComparison.Ordinal))
                    {
                        yield break;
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
            var endpoint = ResolveModelsEndpoint(config.BaseUrl);
            var client = CreateHttpClient(globalSettings, out var shouldDispose);
            try
            {
                using var timeoutCts = CreateTimeoutTokenSource(globalSettings with { TimeoutSeconds = Math.Clamp(globalSettings.TimeoutSeconds, 10, 30) }, cancellationToken);
                using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
                req.Headers.TryAddWithoutValidation("x-api-key", apiKey.Trim());
                req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicApiVersion);
                ApplyCustomHeaders(req, config);

                using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
                await EnsureSuccessStatusCodeAsync(resp, config.DisplayName, "models", timeoutCts.Token).ConfigureAwait(false);

                var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                var models = OpenAiCompatibleProvider.ParseOpenAiModelList(body);
                return models.Count > 0
                    ? new ModelFetchResult(true, models, $"已自动获取 {models.Count} 个模型")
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

    private static string ResolveModelsEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/v1/messages", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[..^"/messages".Length] + "/models";
        }

        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            return $"{trimmed}/models";
        }

        return $"{trimmed}/v1/models";
    }

    private static string BuildAnthropicPayload(AiChatRequest request)
    {
        var hasImages = request.Messages.Any(m => m.Attachments is { Count: > 0 } atts && atts.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)));
        if (!hasImages)
        {
            var normalizedMessages = NormalizeAnthropicMessages(request.Messages);
            var dto = new AnthropicRequestDto
            {
                Model = request.Model,
                MaxTokens = 8192,
                System = string.IsNullOrWhiteSpace(request.SystemPrompt) ? null : request.SystemPrompt.Trim(),
                Messages = normalizedMessages,
                Temperature = Math.Clamp(request.Temperature, 0.0, 1.0),
                Stream = true,
            };
            return JsonSerializer.Serialize(dto, ProviderJsonContext.Default.AnthropicRequestDto);
        }

        var root = new JsonObject
        {
            ["model"] = request.Model,
            ["max_tokens"] = 8192,
            ["temperature"] = Math.Clamp(request.Temperature, 0.0, 1.0),
            ["stream"] = true,
        };
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["system"] = request.SystemPrompt.Trim();
        }

        var msgArray = new JsonArray();
        foreach (var msg in request.Messages)
        {
            var role = string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            if (msgArray.Count == 0 && role != "user")
            {
                continue;
            }

            var imgs = msg.Attachments?.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)).ToList();
            if (imgs is { Count: > 0 })
            {
                var contentBlocks = new JsonArray();
                foreach (var img in imgs)
                {
                    contentBlocks.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "image",
                        ["source"] = new JsonObject
                        {
                            ["type"] = "base64",
                            ["media_type"] = img.MimeType,
                            ["data"] = img.Base64Data,
                        },
                    });
                }

                contentBlocks.Add((JsonNode)new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = msg.Content,
                });

                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = role,
                    ["content"] = contentBlocks,
                });
            }
            else
            {
                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = role,
                    ["content"] = msg.Content,
                });
            }
        }

        root["messages"] = msgArray;
        return root.ToJsonString();
    }

    private static string ResolveMessagesEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/v1/messages", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            return $"{trimmed}/messages";
        }

        return $"{trimmed}/v1/messages";
    }

    private static List<OpenAiMessageDto> NormalizeAnthropicMessages(IReadOnlyList<AiChatMessage> messages)
    {
        var list = new List<OpenAiMessageDto>();
        foreach (var msg in messages)
        {
            var role = string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase)
                ? "assistant"
                : "user";

            if (list.Count == 0 && role != "user")
            {
                continue;
            }

            if (list.Count > 0 && list[^1].Role == role)
            {
                list[^1].Content = $"{list[^1].Content}\n\n{msg.Content}";
            }
            else
            {
                list.Add(new OpenAiMessageDto { Role = role, Content = msg.Content });
            }
        }

        return list;
    }

    private static IEnumerable<AiStreamChunk> ParseAnthropicEvent(string? eventType, string json)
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
            var type = eventType;
            if (string.IsNullOrEmpty(type) && root.TryGetProperty("type", out var tProp) && tProp.ValueKind == JsonValueKind.String)
            {
                type = tProp.GetString();
            }

            if (string.Equals(type, "error", StringComparison.Ordinal))
            {
                var detail = ExtractServerErrorMessage(json);
                throw new AiProviderException($"[Anthropic] 流式返回错误：{(string.IsNullOrWhiteSpace(detail) ? "未知错误" : detail)}");
            }

            if (string.Equals(type, "message_start", StringComparison.Ordinal) &&
                root.TryGetProperty("message", out var msgObj) &&
                msgObj.ValueKind == JsonValueKind.Object &&
                msgObj.TryGetProperty("usage", out var startUsage) &&
                startUsage.ValueKind == JsonValueKind.Object)
            {
                var inTok = ReadIntProp(startUsage, "input_tokens");
                var outTok = ReadIntProp(startUsage, "output_tokens");
                var cacheTok = ReadIntProp(startUsage, "cache_read_input_tokens");
                if (inTok > 0 || outTok > 0 || cacheTok > 0)
                {
                    yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, inTok, outTok, cacheTok);
                }

                yield break;
            }

            if (string.Equals(type, "message_delta", StringComparison.Ordinal) &&
                root.TryGetProperty("usage", out var deltaUsage) &&
                deltaUsage.ValueKind == JsonValueKind.Object)
            {
                var inTok = ReadIntProp(deltaUsage, "input_tokens");
                var outTok = ReadIntProp(deltaUsage, "output_tokens");
                if (inTok > 0 || outTok > 0)
                {
                    yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, inTok, outTok, 0);
                }

                yield break;
            }

            if (string.Equals(type, "content_block_start", StringComparison.Ordinal) &&
                root.TryGetProperty("content_block", out var startBlock) &&
                startBlock.ValueKind == JsonValueKind.Object)
            {
                if (startBlock.TryGetProperty("thinking", out var startThink) &&
                    startThink.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrEmpty(startThink.GetString()))
                {
                    yield return new AiStreamChunk(AiChunkKind.Reasoning, startThink.GetString()!);
                }

                if (startBlock.TryGetProperty("text", out var startText) &&
                    startText.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrEmpty(startText.GetString()))
                {
                    yield return new AiStreamChunk(AiChunkKind.Content, startText.GetString()!);
                }

                yield break;
            }

            if (!string.Equals(type, "content_block_delta", StringComparison.Ordinal))
            {
                yield break;
            }

            if (!root.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
            {
                yield break;
            }

            var deltaType = delta.TryGetProperty("type", out var dt) && dt.ValueKind == JsonValueKind.String
                ? dt.GetString()
                : string.Empty;

            if (string.Equals(deltaType, "thinking_delta", StringComparison.Ordinal) &&
                delta.TryGetProperty("thinking", out var thinking) &&
                thinking.ValueKind == JsonValueKind.String)
            {
                var text = thinking.GetString();
                if (!string.IsNullOrEmpty(text))
                {
                    yield return new AiStreamChunk(AiChunkKind.Reasoning, text);
                }
            }
            else if (string.Equals(deltaType, "text_delta", StringComparison.Ordinal) &&
                     delta.TryGetProperty("text", out var textProp) &&
                     textProp.ValueKind == JsonValueKind.String)
            {
                var text = textProp.GetString();
                if (!string.IsNullOrEmpty(text))
                {
                    yield return new AiStreamChunk(AiChunkKind.Content, text);
                }
            }
        }
    }

    private static IEnumerable<AiStreamChunk> ParseNonStreamingAnthropicJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            yield break;
        }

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
            if (root.ValueKind != JsonValueKind.Object)
            {
                yield break;
            }

            if (root.TryGetProperty("error", out var errObj) && errObj.ValueKind != JsonValueKind.Null)
            {
                var detail = ExtractServerErrorMessage(json);
                throw new AiProviderException($"[Anthropic] 接口返回错误：{(string.IsNullOrWhiteSpace(detail) ? "未知错误" : detail)}");
            }

            if (root.TryGetProperty("usage", out var nonStreamUsage) && nonStreamUsage.ValueKind == JsonValueKind.Object)
            {
                var inTok = ReadIntProp(nonStreamUsage, "input_tokens");
                var outTok = ReadIntProp(nonStreamUsage, "output_tokens");
                var cacheTok = ReadIntProp(nonStreamUsage, "cache_read_input_tokens");
                if (inTok > 0 || outTok > 0)
                {
                    yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, inTok, outTok, cacheTok);
                }
            }

            if (!root.TryGetProperty("content", out var contentArr) || contentArr.ValueKind != JsonValueKind.Array)
            {
                yield break;
            }

            foreach (var block in contentArr.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (block.TryGetProperty("thinking", out var thinkProp) && thinkProp.ValueKind == JsonValueKind.String)
                {
                    var thinking = thinkProp.GetString();
                    if (!string.IsNullOrEmpty(thinking))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Reasoning, thinking);
                    }
                }

                if (block.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    var text = textProp.GetString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Content, text);
                    }
                }
            }
        }
    }

    private static int ReadIntProp(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) && val > 0
            ? val
            : 0;
}
