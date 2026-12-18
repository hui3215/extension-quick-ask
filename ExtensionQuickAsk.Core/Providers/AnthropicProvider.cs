using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Catalog;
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
        var allowTools = request.Tools is { Count: > 0 };
        var allowPromptCaching = true;
        var jsonPayload = BuildAnthropicPayload(request, includeTools: allowTools, enablePromptCaching: allowPromptCaching);
        var connectTimeout = ResolveConnectTimeout(globalSettings);
        var streamIdleTimeout = ResolveStreamIdleTimeout(globalSettings);
        var connectDisplaySeconds = ResolveDisplayTimeoutSeconds(connectTimeout, globalSettings.TimeoutSeconds);
        var connectStopwatch = Stopwatch.StartNew();

        var client = CreateHttpClient(globalSettings, out var shouldDispose);
        try
        {
            HttpResponseMessage? response = null;
            Stream? responseStream = null;
            string? nonStreamingJsonBody = null;

            using (var connectCts = CreatePhaseTimeoutTokenSource(connectTimeout, cancellationToken))
            {
                try
                {
                    response = await SendAnthropicPostAsync(client, endpoint, jsonPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                    for (var attempt = 0; attempt < 2 && response.StatusCode == System.Net.HttpStatusCode.BadRequest; attempt++)
                    {
                        var errBody = await response.Content.ReadAsStringAsync(connectCts.Token).ConfigureAwait(false);
                        if (allowPromptCaching && IsUnsupportedPromptCachingError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowPromptCaching = false;
                            var fallbackPayload = BuildAnthropicPayload(request, includeTools: allowTools, enablePromptCaching: false);
                            response = await SendAnthropicPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (allowTools && OpenAiCompatibleProvider.IsUnsupportedToolsError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowTools = false;
                            var fallbackPayload = BuildAnthropicPayload(request, includeTools: false, enablePromptCaching: allowPromptCaching);
                            response = await SendAnthropicPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        var detail = ExtractServerErrorMessage(errBody);
                        var detailSuffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" 详情：{detail}";
                        response.Dispose();
                        response = null;
                        throw new AiProviderException($"[{config.DisplayName}] 请求参数错误 (400)，请检查模型名称（{request.Model}）或请求参数。{detailSuffix}", 400);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    response?.Dispose();
                    throw;
                }
                catch (AiProviderException)
                {
                    response?.Dispose();
                    throw;
                }
                catch (Exception ex)
                {
                    response?.Dispose();
                    throw new AiProviderException(FormatNetworkError(ex, connectDisplaySeconds), innerException: ex);
                }

                try
                {
                    await EnsureSuccessStatusCodeAsync(response, config.DisplayName, request.Model, connectCts.Token).ConfigureAwait(false);

                    var mediaType = response.Content.Headers.ContentType?.MediaType;
                    if (!string.IsNullOrWhiteSpace(mediaType) &&
                        mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) &&
                        !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
                    {
                        nonStreamingJsonBody = await ReadResponseStringWithTimeoutAsync(response.Content, connectTimeout, connectCts.Token, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        responseStream = await ReadResponseStreamWithTimeoutAsync(response.Content, connectTimeout, connectCts.Token, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
            }

            using (response)
            {
                if (nonStreamingJsonBody is not null)
                {
                    foreach (var chunk in ParseNonStreamingAnthropicJson(nonStreamingJsonBody))
                    {
                        yield return chunk;
                    }

                    yield break;
                }

                var pendingToolUses = new Dictionary<int, (string Id, string Name, System.Text.StringBuilder InputJson)>();
                var remainingFirstChunkTimeout = ComputeRemainingFirstChunkTimeout(connectTimeout, connectStopwatch.Elapsed);

                await using var stream = responseStream!;
                await foreach (var sse in ReadSseEventsWithIdleTimeoutAsync(
                    stream,
                    remainingFirstChunkTimeout,
                    streamIdleTimeout,
                    connectTimeout,
                    cancellationToken).ConfigureAwait(false))
                {
                    var data = sse.Data.Trim();
                    if (string.IsNullOrEmpty(data))
                    {
                        continue;
                    }

                    foreach (var chunk in ParseAnthropicEvent(sse.EventType, data, pendingToolUses))
                    {
                        yield return chunk;
                    }

                    if (string.Equals(sse.EventType, "message_stop", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                foreach (var kv in pendingToolUses.OrderBy(k => k.Key))
                {
                    var entry = kv.Value;
                    if (!string.IsNullOrWhiteSpace(entry.Name))
                    {
                        yield return new AiStreamChunk(
                            AiChunkKind.ToolCall,
                            string.Empty,
                            ToolCallId: string.IsNullOrWhiteSpace(entry.Id) ? $"toolu_{Guid.NewGuid():N}" : entry.Id,
                            ToolName: entry.Name,
                            ToolArgumentsJson: entry.InputJson.Length > 0 ? entry.InputJson.ToString() : "{}");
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

    private Task<HttpResponseMessage> SendAnthropicPostAsync(
        HttpClient client,
        string endpoint,
        string jsonPayload,
        string apiKey,
        ProviderConfig config,
        CancellationToken cancellationToken) =>
        SendWithRetryAsync(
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
            cancellationToken,
            maxRetries: 1,
            defaultRetryDelayMs: HttpClientFactory is null ? 1000 : 10);

    private const int MaxAnthropicCacheBreakpoints = 4;

    private static string BuildAnthropicPayload(
        AiChatRequest request,
        bool includeTools = true,
        bool enablePromptCaching = true)
    {
        var hasTools = includeTools && request.Tools is { Count: > 0 };
        var effectiveMaxTokens = request.MaxOutputTokens is > 0 ? request.MaxOutputTokens.Value : 8192;
        ResolveAnthropicThinkingAndTemp(
            request,
            effectiveMaxTokens,
            out var thinkingDto,
            out var outputConfigDto,
            out var effectiveTemperature);

        var root = new JsonObject
        {
            ["model"] = request.Model,
            ["max_tokens"] = effectiveMaxTokens,
            ["stream"] = true,
        };
        if (effectiveTemperature.HasValue)
        {
            root["temperature"] = effectiveTemperature.Value;
        }

        if (thinkingDto is not null)
        {
            var thinkObj = new JsonObject { ["type"] = thinkingDto.Type };
            if (thinkingDto.BudgetTokens.HasValue)
            {
                thinkObj["budget_tokens"] = thinkingDto.BudgetTokens.Value;
            }

            root["thinking"] = thinkObj;
        }

        if (outputConfigDto is not null)
        {
            root["output_config"] = new JsonObject { ["effort"] = outputConfigDto.Effort };
        }

        var cacheBreakpointsUsed = 0;

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            var trimmedSystem = request.SystemPrompt.Trim();
            if (enablePromptCaching && cacheBreakpointsUsed < MaxAnthropicCacheBreakpoints)
            {
                var sysBlock = new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = trimmedSystem,
                    ["cache_control"] = CreateEphemeralCacheControl(),
                };
                cacheBreakpointsUsed++;

                var sysArray = new JsonArray();
                sysArray.Add((JsonNode)sysBlock);
                root["system"] = sysArray;
            }
            else
            {
                root["system"] = trimmedSystem;
            }
        }

        // Normalize and merge ALL consecutive same-role messages across text, image, tool_use, and tool_result blocks.
        var normalized = NormalizeAnthropicMessageBlocks(request.Messages);

        // Attach a prompt cache breakpoint on the last stable historical message block (before the trailing newest message).
        if (enablePromptCaching &&
            cacheBreakpointsUsed < MaxAnthropicCacheBreakpoints &&
            normalized.Count >= 2)
        {
            for (var i = normalized.Count - 2; i >= 0; i--)
            {
                var candidateBlocks = normalized[i].Blocks;
                if (candidateBlocks.Count > 0)
                {
                    candidateBlocks[^1]["cache_control"] = CreateEphemeralCacheControl();
                    cacheBreakpointsUsed++;
                    break;
                }
            }
        }

        var msgArray = new JsonArray();
        foreach (var (role, blocks) in normalized)
        {
            if (blocks.Count == 1 &&
                string.Equals(blocks[0]["type"]?.ToString(), "text", StringComparison.Ordinal) &&
                !blocks[0].ContainsKey("cache_control") &&
                blocks[0]["text"] is JsonValue textVal &&
                textVal.TryGetValue<string>(out var plainText))
            {
                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = role,
                    ["content"] = plainText,
                });
            }
            else
            {
                var contentBlocks = new JsonArray();
                foreach (var block in blocks)
                {
                    contentBlocks.Add((JsonNode)block);
                }

                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = role,
                    ["content"] = contentBlocks,
                });
            }
        }

        root["messages"] = msgArray;

        if (hasTools)
        {
            var toolsArr = new JsonArray();
            foreach (var tool in request.Tools!)
            {
                toolsArr.Add((JsonNode)new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["input_schema"] = OpenAiCompatibleProvider.ParseSchemaOrDefault(tool.ParametersJsonSchema),
                });
            }

            if (enablePromptCaching &&
                toolsArr.Count > 0 &&
                cacheBreakpointsUsed < MaxAnthropicCacheBreakpoints &&
                toolsArr[^1] is JsonObject lastToolObj)
            {
                lastToolObj["cache_control"] = CreateEphemeralCacheControl();
                cacheBreakpointsUsed++;
            }

            root["tools"] = toolsArr;
        }

        return root.ToJsonString();
    }

    private static JsonObject CreateEphemeralCacheControl() =>
        new() { ["type"] = "ephemeral" };

    private static bool IsUnsupportedPromptCachingError(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
        {
            return false;
        }

        if (errorBody.Contains("cache_control", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return errorBody.Contains("system", StringComparison.OrdinalIgnoreCase) &&
               (errorBody.Contains("string", StringComparison.OrdinalIgnoreCase) ||
                errorBody.Contains("array", StringComparison.OrdinalIgnoreCase));
    }

    private static List<(string Role, List<JsonObject> Blocks)> NormalizeAnthropicMessageBlocks(IReadOnlyList<AiChatMessage> messages)
    {
        var normalized = new List<(string Role, List<JsonObject> Blocks)>();
        foreach (var msg in messages)
        {
            string role;
            var blocks = new List<JsonObject>();

            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase))
            {
                role = "user";
                blocks.Add(new JsonObject
                {
                    ["type"] = "tool_result",
                    ["tool_use_id"] = msg.ToolCallId ?? string.Empty,
                    ["content"] = msg.Content ?? string.Empty,
                });
            }
            else if (string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase))
            {
                role = "assistant";
                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    blocks.Add(new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = msg.Content,
                    });
                }

                if (msg.ToolCalls is { Count: > 0 })
                {
                    foreach (var tc in msg.ToolCalls)
                    {
                        blocks.Add(new JsonObject
                        {
                            ["type"] = "tool_use",
                            ["id"] = tc.CallId,
                            ["name"] = tc.Name,
                            ["input"] = ParseJsonObjectOrEmpty(tc.ArgumentsJson),
                        });
                    }
                }
            }
            else
            {
                role = "user";
                var imgs = msg.Attachments?.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)).ToList();
                if (imgs is { Count: > 0 })
                {
                    foreach (var img in imgs)
                    {
                        var mime = string.IsNullOrWhiteSpace(img.MimeType) ? "image/png" : img.MimeType.Trim();
                        blocks.Add(new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject
                            {
                                ["type"] = "base64",
                                ["media_type"] = mime,
                                ["data"] = img.Base64Data,
                            },
                        });
                    }
                }

                if (!string.IsNullOrEmpty(msg.Content))
                {
                    blocks.Add(new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = msg.Content,
                    });
                }
            }

            if (blocks.Count == 0)
            {
                continue;
            }

            if (normalized.Count == 0 && role != "user")
            {
                continue;
            }

            if (normalized.Count > 0 && string.Equals(normalized[^1].Role, role, StringComparison.Ordinal))
            {
                normalized[^1].Blocks.AddRange(blocks);
            }
            else
            {
                normalized.Add((role, blocks));
            }
        }

        return normalized;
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

    private static IEnumerable<AiStreamChunk> ParseAnthropicEvent(
        string? eventType,
        string json,
        Dictionary<int, (string Id, string Name, System.Text.StringBuilder InputJson)> pendingToolUses)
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
                var blockType = startBlock.TryGetProperty("type", out var bt) && bt.ValueKind == JsonValueKind.String
                    ? bt.GetString()
                    : string.Empty;
                if (string.Equals(blockType, "tool_use", StringComparison.Ordinal))
                {
                    var idx = root.TryGetProperty("index", out var iProp) && iProp.TryGetInt32(out var parsedIdx) ? parsedIdx : pendingToolUses.Count;
                    var id = startBlock.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String ? (idProp.GetString() ?? string.Empty) : string.Empty;
                    var name = startBlock.TryGetProperty("name", out var nProp) && nProp.ValueKind == JsonValueKind.String ? (nProp.GetString() ?? string.Empty) : string.Empty;
                    pendingToolUses[idx] = (id, name, new System.Text.StringBuilder());
                    yield break;
                }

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

            if (string.Equals(type, "content_block_stop", StringComparison.Ordinal))
            {
                var stopIdx = root.TryGetProperty("index", out var siProp) && siProp.TryGetInt32(out var sIdx) ? sIdx : -1;
                if (stopIdx >= 0 && pendingToolUses.Remove(stopIdx, out var completedTool) && !string.IsNullOrWhiteSpace(completedTool.Name))
                {
                    yield return new AiStreamChunk(
                        AiChunkKind.ToolCall,
                        string.Empty,
                        ToolCallId: string.IsNullOrWhiteSpace(completedTool.Id) ? $"toolu_{Guid.NewGuid():N}" : completedTool.Id,
                        ToolName: completedTool.Name,
                        ToolArgumentsJson: completedTool.InputJson.Length > 0 ? completedTool.InputJson.ToString() : "{}");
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

            if (string.Equals(deltaType, "input_json_delta", StringComparison.Ordinal) &&
                delta.TryGetProperty("partial_json", out var partialProp) &&
                partialProp.ValueKind == JsonValueKind.String)
            {
                var deltaIdx = root.TryGetProperty("index", out var diProp) && diProp.TryGetInt32(out var dIdx) ? dIdx : -1;
                if (deltaIdx >= 0 && pendingToolUses.TryGetValue(deltaIdx, out var entry))
                {
                    var frag = partialProp.GetString();
                    if (!string.IsNullOrEmpty(frag))
                    {
                        entry.InputJson.Append(frag);
                    }
                }
            }
            else if (string.Equals(deltaType, "thinking_delta", StringComparison.Ordinal) &&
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

                if (block.TryGetProperty("type", out var bType) &&
                    bType.ValueKind == JsonValueKind.String &&
                    string.Equals(bType.GetString(), "tool_use", StringComparison.Ordinal) &&
                    block.TryGetProperty("name", out var toolNameProp) &&
                    toolNameProp.ValueKind == JsonValueKind.String)
                {
                    var id = block.TryGetProperty("id", out var idP) && idP.ValueKind == JsonValueKind.String ? (idP.GetString() ?? $"toolu_{Guid.NewGuid():N}") : $"toolu_{Guid.NewGuid():N}";
                    var argsJson = block.TryGetProperty("input", out var inputP) ? inputP.GetRawText() : "{}";
                    yield return new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: id, ToolName: toolNameProp.GetString(), ToolArgumentsJson: argsJson);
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

    private static JsonObject ParseJsonObjectOrEmpty(string? json)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                if (JsonNode.Parse(json) is JsonObject obj)
                {
                    return obj;
                }
            }
            catch (JsonException)
            {
            }
        }

        return [];
    }

    private static void ResolveAnthropicThinkingAndTemp(
        AiChatRequest request,
        int effectiveMaxTokens,
        out AnthropicThinkingDto? thinking,
        out AnthropicOutputConfigDto? outputConfig,
        out double? effectiveTemperature)
    {
        thinking = null;
        outputConfig = null;

        var thinkingActive = false;
        var level = request.IsReasoningEffortExplicit
            ? ModelCatalogDisplayHelpers.NormalizeReasoningLevel(request.ReasoningEffort)
            : null;

        switch (request.ReasoningStrategy)
        {
            case ReasoningMappingStrategy.AnthropicAdaptive:
                if (level == "off")
                {
                    thinking = new AnthropicThinkingDto { Type = "disabled" };
                }
                else if (level is not null)
                {
                    thinking = new AnthropicThinkingDto { Type = "adaptive" };
                    outputConfig = new AnthropicOutputConfigDto { Effort = level };
                    thinkingActive = true;
                }
                else
                {
                    // Auto: keep adaptive thinking enabled without overriding effort so prompt cache stays warm
                    thinking = new AnthropicThinkingDto { Type = "adaptive" };
                    thinkingActive = true;
                }

                break;

            case ReasoningMappingStrategy.AnthropicBudget:
                if (level == "off")
                {
                    thinking = new AnthropicThinkingDto { Type = "disabled" };
                }
                else if (level is not null)
                {
                    var desiredBudget = ResolveAnthropicBudgetTokens(level, request.ReasoningBudgetTokens);
                    // Anthropic requires budget_tokens >= 1024 and strictly < max_tokens
                    var maxAllowedBudget = effectiveMaxTokens - 256;
                    if (maxAllowedBudget >= 1024)
                    {
                        var clampedBudget = Math.Clamp(desiredBudget, 1024, maxAllowedBudget);
                        thinking = new AnthropicThinkingDto { Type = "enabled", BudgetTokens = clampedBudget };
                        thinkingActive = true;
                    }
                }

                break;
        }

        // Claude 4.7+/5.x reject temperature outright; legacy Claude rejects custom temperature when thinking is enabled
        if (!request.SupportsTemperature || thinkingActive || !request.Temperature.HasValue)
        {
            effectiveTemperature = null;
        }
        else
        {
            effectiveTemperature = Math.Clamp(request.Temperature.Value, 0.0, 1.0);
        }
    }

    private static int ResolveAnthropicBudgetTokens(string level, IReadOnlyDictionary<string, int>? customBudgets)
    {
        if (customBudgets is not null && customBudgets.TryGetValue(level, out var configured) && configured >= 1024)
        {
            return configured;
        }

        return level switch
        {
            "minimal" => 2048,
            "low" => 4096,
            "medium" => 10240,
            "high" => 24576,
            "xhigh" => 32768,
            "max" => 49152,
            _ => 10240,
        };
    }

    private static int ReadIntProp(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) && val > 0
            ? val
            : 0;
}
