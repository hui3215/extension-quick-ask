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
        var client = CreateHttpClient(globalSettings, out var shouldDispose);
        try
        {
            using var timeoutCts = CreateTimeoutTokenSource(globalSettings, cancellationToken);
            HttpResponseMessage response;
            try
            {
                response = await SendGeminiPostAsync(client, endpoint, jsonPayload, apiKey, config, timeoutCts.Token).ConfigureAwait(false);
                if (allowTools && response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                {
                    var errBody = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                    if (OpenAiCompatibleProvider.IsUnsupportedToolsError(errBody))
                    {
                        response.Dispose();
                        allowTools = false;
                        var fallbackPayload = BuildGeminiPayload(request, includeTools: false);
                        response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, timeoutCts.Token).ConfigureAwait(false);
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

        var thinkingCfg = BuildGeminiThinkingConfig(request);
        double? effectiveTemp = request.SupportsTemperature && request.Temperature.HasValue
            ? Math.Clamp(request.Temperature.Value, 0.0, 2.0)
            : null;
        int? effectiveMaxOut = request.MaxOutputTokens is > 0 ? request.MaxOutputTokens : null;

        if (!hasImages && !hasTools && !hasToolMessages)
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
                msgParts.Add((JsonNode)new JsonObject { ["text"] = msg.Content });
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

                    msgParts.Add((JsonNode)new JsonObject
                    {
                        ["functionCall"] = new JsonObject
                        {
                            ["name"] = tc.Name,
                            ["args"] = argsNode,
                        },
                    });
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
                if (part.TryGetProperty("functionCall", out var fcObj) &&
                    fcObj.ValueKind == JsonValueKind.Object &&
                    fcObj.TryGetProperty("name", out var fcName) &&
                    fcName.ValueKind == JsonValueKind.String)
                {
                    var name = fcName.GetString() ?? string.Empty;
                    var argsJson = fcObj.TryGetProperty("args", out var fcArgs) ? fcArgs.GetRawText() : "{}";
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        yield return new AiStreamChunk(
                            AiChunkKind.ToolCall,
                            string.Empty,
                            ToolCallId: $"gemini_{Guid.NewGuid():N}",
                            ToolName: name,
                            ToolArgumentsJson: argsJson);
                    }

                    continue;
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
                yield return new AiStreamChunk(isThought ? AiChunkKind.Reasoning : AiChunkKind.Content, text);
            }
        }
    }
}
