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
        var jsonPayload = BuildAnthropicPayload(request, includeTools: allowTools);
        var client = CreateHttpClient(globalSettings, out var shouldDispose);
        try
        {
            using var timeoutCts = CreateTimeoutTokenSource(globalSettings, cancellationToken);
            HttpResponseMessage response;
            try
            {
                response = await SendAnthropicPostAsync(client, endpoint, jsonPayload, apiKey, config, timeoutCts.Token).ConfigureAwait(false);
                if (allowTools && response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                {
                    var errBody = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                    if (OpenAiCompatibleProvider.IsUnsupportedToolsError(errBody))
                    {
                        response.Dispose();
                        allowTools = false;
                        var fallbackPayload = BuildAnthropicPayload(request, includeTools: false);
                        response = await SendAnthropicPostAsync(client, endpoint, fallbackPayload, apiKey, config, timeoutCts.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        var detail = ExtractServerErrorMessage(errBody);
                        var detailSuffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" 详情：{detail}";
                        response.Dispose();
                        throw new AiProviderException($"[{config.DisplayName}] 请求参数错误 (400)，请检查模型名称（{request.Model}）或请求参数。{detailSuffix}", 400);
                    }
                }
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

                var pendingToolUses = new Dictionary<int, (string Id, string Name, System.Text.StringBuilder InputJson)>();
                await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
                await foreach (var sse in SseStreamReader.ReadEventsAsync(stream, timeoutCts.Token).ConfigureAwait(false))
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

    private static string BuildAnthropicPayload(AiChatRequest request, bool includeTools = true)
    {
        var hasImages = request.Messages.Any(m => m.Attachments is { Count: > 0 } atts && atts.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)));
        var hasTools = includeTools && request.Tools is { Count: > 0 };
        var hasToolMessages = request.Messages.Any(m =>
            m.ToolCalls is { Count: > 0 } ||
            string.Equals(m.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase));

        var effectiveMaxTokens = request.MaxOutputTokens is > 0 ? request.MaxOutputTokens.Value : 8192;
        ResolveAnthropicThinkingAndTemp(
            request,
            effectiveMaxTokens,
            out var thinkingDto,
            out var outputConfigDto,
            out var effectiveTemperature);

        if (!hasImages && !hasTools && !hasToolMessages)
        {
            var normalizedMessages = NormalizeAnthropicMessages(request.Messages);
            var dto = new AnthropicRequestDto
            {
                Model = request.Model,
                MaxTokens = effectiveMaxTokens,
                System = string.IsNullOrWhiteSpace(request.SystemPrompt) ? null : request.SystemPrompt.Trim(),
                Messages = normalizedMessages,
                Temperature = effectiveTemperature,
                Thinking = thinkingDto,
                OutputConfig = outputConfigDto,
                Stream = true,
            };
            return JsonSerializer.Serialize(dto, ProviderJsonContext.Default.AnthropicRequestDto);
        }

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
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["system"] = request.SystemPrompt.Trim();
        }

        var msgArray = new JsonArray();
        foreach (var msg in request.Messages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase))
            {
                var toolResultBlock = new JsonObject
                {
                    ["type"] = "tool_result",
                    ["tool_use_id"] = msg.ToolCallId ?? string.Empty,
                    ["content"] = msg.Content,
                };
                if (msgArray.Count > 0 &&
                    msgArray[^1] is JsonObject prevUser &&
                    string.Equals(prevUser["role"]?.ToString(), "user", StringComparison.Ordinal) &&
                    prevUser["content"] is JsonArray prevArr)
                {
                    prevArr.Add((JsonNode)toolResultBlock);
                }
                else
                {
                    var blocks = new JsonArray();
                    blocks.Add((JsonNode)toolResultBlock);
                    msgArray.Add((JsonNode)new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = blocks,
                    });
                }

                continue;
            }

            var role = string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
            if (msgArray.Count == 0 && role != "user")
            {
                continue;
            }

            if (role == "assistant" && msg.ToolCalls is { Count: > 0 })
            {
                var blocks = new JsonArray();
                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    blocks.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = msg.Content,
                    });
                }

                foreach (var tc in msg.ToolCalls)
                {
                    blocks.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "tool_use",
                        ["id"] = tc.CallId,
                        ["name"] = tc.Name,
                        ["input"] = ParseJsonObjectOrEmpty(tc.ArgumentsJson),
                    });
                }

                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = blocks,
                });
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

            root["tools"] = toolsArr;
        }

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
