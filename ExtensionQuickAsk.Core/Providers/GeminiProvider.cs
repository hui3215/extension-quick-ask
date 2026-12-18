using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Catalog;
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
        var allowTools = request.Tools is { Count: > 0 };
        var jsonPayload = BuildGeminiPayload(request, includeTools: allowTools);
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
                    response = await SendGeminiPostAsync(client, endpoint, jsonPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                    if (allowTools && response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                    {
                        var errBody = await response.Content.ReadAsStringAsync(connectCts.Token).ConfigureAwait(false);
                        if (OpenAiCompatibleProvider.IsUnsupportedToolsError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowTools = false;
                            var fallbackPayload = BuildGeminiPayload(request, includeTools: false);
                            response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                        }
                        else
                        {
                            var detail = ExtractServerErrorMessage(errBody);
                            var detailSuffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" 详情：{detail}";
                            response.Dispose();
                            response = null;
                            throw new AiProviderException($"[{config.DisplayName}] 请求参数错误 (400)，请检查模型名称（{request.Model}）或请求参数。{detailSuffix}", 400);
                        }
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
                var parseState = new GeminiStreamParseState();
                if (nonStreamingJsonBody is not null)
                {
                    foreach (var chunk in ParseGeminiEvent(nonStreamingJsonBody, parseState))
                    {
                        yield return chunk;
                    }

                    yield break;
                }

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
                    if (string.IsNullOrEmpty(data) || string.Equals(data, "[DONE]", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (var chunk in ParseGeminiEvent(data, parseState))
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
            int? outputLimit = item.TryGetProperty("outputTokenLimit", out var outLimitProp) && outLimitProp.TryGetInt32(out var ol) && ol > 0
                ? ol
                : null;
            string? displayName = item.TryGetProperty("displayName", out var disp) && disp.ValueKind == JsonValueKind.String
                ? disp.GetString()
                : null;
            var info = AiModelInfo.InferMetadata(
                id,
                apiContextTokens: inputLimit,
                apiVision: id.Contains("gemini", StringComparison.OrdinalIgnoreCase),
                apiMaxOutputTokens: outputLimit,
                apiDisplayName: displayName,
                isFromRemoteApi: true);

            list.Add(info);
        }

        return list.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private Task<HttpResponseMessage> SendGeminiPostAsync(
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
                req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
                ApplyCustomHeaders(req, config);
                return req;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken,
            maxRetries: 1,
            defaultRetryDelayMs: HttpClientFactory is null ? 1000 : 10);

    private static string BuildGeminiPayload(AiChatRequest request, bool includeTools = true)
    {
        var hasImages = request.Messages.Any(m => m.Attachments is { Count: > 0 } atts && atts.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)));
        var hasTools = includeTools && request.Tools is { Count: > 0 };
        var hasToolMessages = request.Messages.Any(m =>
            m.ToolCalls is { Count: > 0 } ||
            string.Equals(m.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase));
        var hasThoughtSignatures = request.Messages.Any(m =>
            !string.IsNullOrWhiteSpace(m.ThoughtSignature) ||
            (m.ToolCalls is { Count: > 0 } && m.ToolCalls.Any(tc => !string.IsNullOrWhiteSpace(tc.ThoughtSignature))));

        var thinkingCfg = BuildGeminiThinkingConfig(request);
        double? effectiveTemp = request.SupportsTemperature && request.Temperature.HasValue
            ? Math.Clamp(request.Temperature.Value, 0.0, 2.0)
            : null;
        int? effectiveMaxOut = request.MaxOutputTokens is > 0 ? request.MaxOutputTokens : null;

        if (!hasImages && !hasTools && !hasToolMessages && !hasThoughtSignatures)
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
                    Temperature = effectiveTemp,
                    MaxOutputTokens = effectiveMaxOut,
                    ThinkingConfig = thinkingCfg,
                },
            };

            return JsonSerializer.Serialize(dto, ProviderJsonContext.Default.GeminiRequestDto);
        }

        var genConfigObj = new JsonObject();
        if (effectiveTemp.HasValue)
        {
            genConfigObj["temperature"] = effectiveTemp.Value;
        }

        if (effectiveMaxOut.HasValue)
        {
            genConfigObj["maxOutputTokens"] = effectiveMaxOut.Value;
        }

        if (thinkingCfg is not null)
        {
            var thinkObj = new JsonObject();
            if (!string.IsNullOrEmpty(thinkingCfg.ThinkingLevel))
            {
                thinkObj["thinkingLevel"] = thinkingCfg.ThinkingLevel;
            }

            if (thinkingCfg.ThinkingBudget.HasValue)
            {
                thinkObj["thinkingBudget"] = thinkingCfg.ThinkingBudget.Value;
            }

            if (thinkingCfg.IncludeThoughts.HasValue)
            {
                thinkObj["includeThoughts"] = thinkingCfg.IncludeThoughts.Value;
            }

            genConfigObj["thinkingConfig"] = thinkObj;
        }

        var root = new JsonObject
        {
            ["generationConfig"] = genConfigObj,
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
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase))
            {
                JsonNode responsePayload;
                try
                {
                    responsePayload = JsonNode.Parse(msg.Content) is JsonObject parsedObj
                        ? parsedObj
                        : new JsonObject { ["result"] = msg.Content };
                }
                catch (JsonException)
                {
                    responsePayload = new JsonObject { ["result"] = msg.Content };
                }

                var fnRespPart = new JsonObject
                {
                    ["functionResponse"] = new JsonObject
                    {
                        ["name"] = string.IsNullOrWhiteSpace(msg.ToolName) ? "tool" : msg.ToolName,
                        ["response"] = responsePayload,
                    },
                };

                if (contentsArr.Count > 0 &&
                    contentsArr[^1] is JsonObject prevUser &&
                    string.Equals(prevUser["role"]?.ToString(), "user", StringComparison.Ordinal) &&
                    prevUser["parts"] is JsonArray prevParts)
                {
                    prevParts.Add((JsonNode)fnRespPart);
                }
                else
                {
                    var parts = new JsonArray();
                    parts.Add((JsonNode)fnRespPart);
                    contentsArr.Add((JsonNode)new JsonObject
                    {
                        ["role"] = "user",
                        ["parts"] = parts,
                    });
                }

                continue;
            }

            var role = string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) ? "model" : "user";
            var msgParts = new JsonArray();
            if (msg.Attachments is { Count: > 0 })
            {
                foreach (var img in msg.Attachments.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)))
                {
                    msgParts.Add((JsonNode)new JsonObject
                    {
                        ["inlineData"] = new JsonObject
                        {
                            ["mimeType"] = img.MimeType,
                            ["data"] = img.Base64Data,
                        },
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(msg.Content) || msg.ToolCalls is not { Count: > 0 })
            {
                var textPart = new JsonObject { ["text"] = msg.Content };
                if (role == "model" &&
                    msg.ToolCalls is not { Count: > 0 } &&
                    !string.IsNullOrWhiteSpace(msg.ThoughtSignature))
                {
                    textPart["thoughtSignature"] = msg.ThoughtSignature;
                }

                msgParts.Add((JsonNode)textPart);
            }

            if (role == "model" && msg.ToolCalls is { Count: > 0 })
            {
                foreach (var tc in msg.ToolCalls)
                {
                    JsonNode argsNode;
                    try
                    {
                        argsNode = JsonNode.Parse(tc.ArgumentsJson) is JsonObject obj ? obj : new JsonObject();
                    }
                    catch (JsonException)
                    {
                        argsNode = new JsonObject();
                    }

                    var fcPart = new JsonObject
                    {
                        ["functionCall"] = new JsonObject
                        {
                            ["name"] = tc.Name,
                            ["args"] = argsNode,
                        },
                    };
                    if (!string.IsNullOrWhiteSpace(tc.ThoughtSignature))
                    {
                        fcPart["thoughtSignature"] = tc.ThoughtSignature;
                    }

                    msgParts.Add((JsonNode)fcPart);
                }
            }

            contentsArr.Add((JsonNode)new JsonObject
            {
                ["role"] = role,
                ["parts"] = msgParts,
            });
        }

        root["contents"] = contentsArr;

        if (hasTools)
        {
            var decls = new JsonArray();
            foreach (var tool in request.Tools!)
            {
                decls.Add((JsonNode)new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = OpenAiCompatibleProvider.ParseSchemaOrDefault(tool.ParametersJsonSchema),
                });
            }

            var toolContainer = new JsonArray();
            toolContainer.Add((JsonNode)new JsonObject { ["functionDeclarations"] = decls });
            root["tools"] = toolContainer;
        }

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

    private static GeminiThinkingConfigDto? BuildGeminiThinkingConfig(AiChatRequest request)
    {
        if (request.ReasoningStrategy is not (ReasoningMappingStrategy.GeminiThinkingLevel or ReasoningMappingStrategy.GeminiThinkingBudget))
        {
            return null;
        }

        var level = request.IsReasoningEffortExplicit
            ? ModelCatalogDisplayHelpers.NormalizeReasoningLevel(request.ReasoningEffort)
            : null;

        if (request.ReasoningStrategy == ReasoningMappingStrategy.GeminiThinkingLevel)
        {
            if (level is null)
            {
                // Auto: respect model default level while enabling visible thoughts
                return new GeminiThinkingConfigDto
                {
                    IncludeThoughts = true,
                };
            }

            var mapped = level switch
            {
                "off" or "minimal" => "MINIMAL",
                "low" => "LOW",
                "medium" => "MEDIUM",
                "high" => "HIGH",
                "xhigh" or "max" => "XHIGH",
                _ => "MEDIUM",
            };

            return new GeminiThinkingConfigDto
            {
                ThinkingLevel = mapped,
                IncludeThoughts = true,
            };
        }

        // Legacy Gemini 2.5 thinkingBudget
        if (level is null)
        {
            return new GeminiThinkingConfigDto
            {
                ThinkingBudget = -1,
                IncludeThoughts = true,
            };
        }

        if (level == "off")
        {
            return new GeminiThinkingConfigDto
            {
                ThinkingBudget = 0,
            };
        }

        var budget = request.ReasoningBudgetTokens is not null &&
                     request.ReasoningBudgetTokens.TryGetValue(level, out var configured) &&
                     configured > 0
            ? configured
            : level switch
            {
                "minimal" => 1024,
                "low" => 2048,
                "medium" => 8192,
                "high" => 24576,
                "xhigh" or "max" => 32768,
                _ => 8192,
            };

        return new GeminiThinkingConfigDto
        {
            ThinkingBudget = budget,
            IncludeThoughts = true,
        };
    }

    private static IEnumerable<AiStreamChunk> ParseGeminiEvent(string json, GeminiStreamParseState parseState)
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
                var inTok = ReadPositiveInt(usageMeta, "promptTokenCount");
                var candidatesTok = ReadPositiveInt(usageMeta, "candidatesTokenCount");
                var thoughtsTok = ReadPositiveInt(usageMeta, "thoughtsTokenCount");
                var totalTok = ReadPositiveInt(usageMeta, "totalTokenCount");
                var cacheTok = ReadPositiveInt(usageMeta, "cachedContentTokenCount");

                var outTok = candidatesTok;
                if (thoughtsTok > 0)
                {
                    // Official Gemini usageMetadata semantics: candidatesTokenCount excludes thoughtsTokenCount,
                    // and totalTokenCount = promptTokenCount + candidatesTokenCount + thoughtsTokenCount (+ toolUsePromptTokenCount).
                    // Guard against non-standard proxies that already folded thoughtsTokenCount into candidatesTokenCount.
                    var alreadyFolded =
                        totalTok > 0 &&
                        inTok > 0 &&
                        candidatesTok > 0 &&
                        inTok + candidatesTok == totalTok &&
                        inTok + candidatesTok + thoughtsTok > totalTok;
                    if (!alreadyFolded)
                    {
                        outTok = candidatesTok + thoughtsTok;
                    }
                }

                if (inTok > 0 || outTok > 0 || cacheTok > 0)
                {
                    yield return new AiStreamChunk(
                        AiChunkKind.Usage,
                        string.Empty,
                        inTok,
                        outTok,
                        cacheTok,
                        ThoughtsTokens: thoughtsTok);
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
                var partSignature = TryReadThoughtSignature(part);

                if (part.TryGetProperty("functionCall", out var fcObj) &&
                    fcObj.ValueKind == JsonValueKind.Object &&
                    fcObj.TryGetProperty("name", out var fcName) &&
                    fcName.ValueKind == JsonValueKind.String)
                {
                    var name = fcName.GetString() ?? string.Empty;
                    var argsJson = fcObj.TryGetProperty("args", out var fcArgs) ? fcArgs.GetRawText() : "{}";
                    var effectiveSignature = partSignature ?? parseState.PendingThoughtSignature;
                    parseState.PendingThoughtSignature = null;

                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        yield return new AiStreamChunk(
                            AiChunkKind.ToolCall,
                            string.Empty,
                            ToolCallId: $"gemini_{Guid.NewGuid():N}",
                            ToolName: name,
                            ToolArgumentsJson: argsJson,
                            ThoughtSignature: effectiveSignature);
                    }

                    continue;
                }

                if (partSignature is not null)
                {
                    parseState.PendingThoughtSignature = partSignature;
                }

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
                yield return new AiStreamChunk(
                    isThought ? AiChunkKind.Reasoning : AiChunkKind.Content,
                    text,
                    ThoughtSignature: partSignature);
            }
        }
    }

    private static int ReadPositiveInt(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) &&
        prop.ValueKind == JsonValueKind.Number &&
        prop.TryGetInt32(out var val) &&
        val > 0
            ? val
            : 0;

    private static string? TryReadThoughtSignature(JsonElement part)
    {
        if (part.TryGetProperty("thoughtSignature", out var sigProp) && sigProp.ValueKind == JsonValueKind.String)
        {
            var sig = sigProp.GetString();
            if (!string.IsNullOrWhiteSpace(sig))
            {
                return sig;
            }
        }

        if (part.TryGetProperty("thought_signature", out var snakeProp) && snakeProp.ValueKind == JsonValueKind.String)
        {
            var sig = snakeProp.GetString();
            if (!string.IsNullOrWhiteSpace(sig))
            {
                return sig;
            }
        }

        return null;
    }

    private sealed class GeminiStreamParseState
    {
        public string? PendingThoughtSignature { get; set; }
    }
}
