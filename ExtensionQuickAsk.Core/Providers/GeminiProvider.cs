using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Providers;

public sealed class GeminiProvider : AiProviderBase
{
    public const string InteractionsApiRevision = "2026-05-20";

    public GeminiProvider(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
        : base(httpClientFactory)
    {
    }

    public override AiProviderType ProviderType => AiProviderType.Gemini;

    private static bool IsInteractionsApi(ProviderConfig config) =>
        ProviderProtocols.ResolveEffectiveProtocol(config.Protocol, config.BaseUrl, config.ProviderId) ==
        ProviderProtocols.GeminiInteractions;

    public override async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
        AiChatRequest request,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateConfigBeforeRequest(config, apiKey);

        var isInteractionsApi = IsInteractionsApi(config);
        var endpoint = isInteractionsApi
            ? ProviderProtocols.ResolveGeminiInteractionsEndpoint(config.BaseUrl, forStreaming: true)
            : ResolveStreamEndpoint(config.BaseUrl, request.Model);
        var allowTools = request.Tools is { Count: > 0 };
        var allowToolConfig = allowTools && request.ToolChoice == AiToolChoiceMode.None;
        var allowTemperature = request.SupportsTemperature && request.Temperature.HasValue;
        var allowThinkingSummaries = true;
        var allowThinkingLevel = true;
        var allowGenerationConfig = true;
        var jsonPayload = isInteractionsApi
            ? BuildGeminiInteractionsPayload(
                request,
                includeTools: allowTools,
                includeTemperature: allowTemperature,
                includeThinkingSummaries: allowThinkingSummaries,
                includeThinkingLevel: allowThinkingLevel,
                includeGenerationConfig: allowGenerationConfig)
            : BuildGeminiPayload(request, includeTools: allowTools, includeTemperature: allowTemperature, includeToolConfig: allowToolConfig);
        var connectTimeout = ResolveConnectTimeout(globalSettings);
        var streamIdleTimeout = ResolveStreamIdleTimeout(globalSettings);
        var connectDisplaySeconds = ResolveDisplayTimeoutSeconds(connectTimeout, globalSettings.TimeoutSeconds);
        var connectStopwatch = Stopwatch.StartNew();

        var client = CreateHttpClient(globalSettings, config, out var shouldDispose);
        try
        {
            HttpResponseMessage? response = null;
            Stream? responseStream = null;
            string? nonStreamingJsonBody = null;

            using (var connectCts = CreatePhaseTimeoutTokenSource(connectTimeout, cancellationToken))
            {
                try
                {
                    response = await SendGeminiPostAsync(client, endpoint, jsonPayload, apiKey, config, isInteractionsApi, connectCts.Token).ConfigureAwait(false);
                    var maxFallbackAttempts = isInteractionsApi ? 4 : 3;
                    for (var attempt = 0; attempt < maxFallbackAttempts && response.StatusCode == System.Net.HttpStatusCode.BadRequest; attempt++)
                    {
                        var errBody = await response.Content.ReadAsStringAsync(connectCts.Token).ConfigureAwait(false);
                        if (!isInteractionsApi && allowToolConfig &&
                            (errBody.Contains("toolConfig", StringComparison.OrdinalIgnoreCase) ||
                             errBody.Contains("functionCallingConfig", StringComparison.OrdinalIgnoreCase)))
                        {
                            response.Dispose();
                            response = null;
                            allowToolConfig = false;
                            var fallbackPayload = BuildGeminiPayload(request, includeTools: allowTools, includeTemperature: allowTemperature, includeToolConfig: false);
                            response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, isInteractionsApi: false, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (allowTools && OpenAiCompatibleProvider.IsUnsupportedToolsError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowTools = false;
                            allowToolConfig = false;
                            var fallbackPayload = isInteractionsApi
                                ? BuildGeminiInteractionsPayload(
                                    request,
                                    includeTools: false,
                                    includeTemperature: allowTemperature,
                                    includeThinkingSummaries: allowThinkingSummaries,
                                    includeThinkingLevel: allowThinkingLevel,
                                    includeGenerationConfig: allowGenerationConfig)
                                : BuildGeminiPayload(request, includeTools: false, includeTemperature: allowTemperature, includeToolConfig: false);
                            response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, isInteractionsApi, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (allowTemperature && IsUnsupportedTemperatureError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowTemperature = false;
                            var fallbackPayload = isInteractionsApi
                                ? BuildGeminiInteractionsPayload(
                                    request,
                                    includeTools: allowTools,
                                    includeTemperature: false,
                                    includeThinkingSummaries: allowThinkingSummaries,
                                    includeThinkingLevel: allowThinkingLevel,
                                    includeGenerationConfig: allowGenerationConfig)
                                : BuildGeminiPayload(request, includeTools: allowTools, includeTemperature: false, includeToolConfig: allowToolConfig);
                            response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, isInteractionsApi, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (isInteractionsApi &&
                            (allowThinkingSummaries || allowThinkingLevel) &&
                            IsUnsupportedInteractionsThinkingError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            if (allowThinkingSummaries && errBody.Contains("thinking_summaries", StringComparison.OrdinalIgnoreCase))
                            {
                                allowThinkingSummaries = false;
                            }
                            else
                            {
                                allowThinkingSummaries = false;
                                allowThinkingLevel = false;
                            }

                            var fallbackPayload = BuildGeminiInteractionsPayload(
                                request,
                                includeTools: allowTools,
                                includeTemperature: allowTemperature,
                                includeThinkingSummaries: allowThinkingSummaries,
                                includeThinkingLevel: allowThinkingLevel,
                                includeGenerationConfig: allowGenerationConfig);
                            response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, isInteractionsApi: true, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (isInteractionsApi &&
                            allowGenerationConfig &&
                            errBody.Contains("generation_config", StringComparison.OrdinalIgnoreCase))
                        {
                            response.Dispose();
                            response = null;
                            allowGenerationConfig = false;
                            var fallbackPayload = BuildGeminiInteractionsPayload(
                                request,
                                includeTools: allowTools,
                                includeTemperature: false,
                                includeThinkingSummaries: false,
                                includeThinkingLevel: false,
                                includeGenerationConfig: false);
                            response = await SendGeminiPostAsync(client, endpoint, fallbackPayload, apiKey, config, isInteractionsApi: true, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        var detail = ExtractServerErrorMessage(errBody);
                        response.Dispose();
                        response = null;
                        throw new AiProviderException(CoreStrings.ProviderHttpStatusError(400, config.DisplayName, request.Model, detail), 400);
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
                if (isInteractionsApi)
                {
                    var interactionsState = new GeminiInteractionsStreamState();
                    if (nonStreamingJsonBody is not null)
                    {
                        foreach (var chunk in ParseNonStreamingGeminiInteractionsJson(nonStreamingJsonBody))
                        {
                            yield return chunk;
                        }

                        yield break;
                    }

                    var interactionsFirstChunkTimeout = ComputeRemainingFirstChunkTimeout(connectTimeout, connectStopwatch.Elapsed);
                    await using var interactionsStream = responseStream!;
                    await foreach (var sse in ReadSseEventsWithIdleTimeoutAsync(
                        interactionsStream,
                        interactionsFirstChunkTimeout,
                        streamIdleTimeout,
                        connectTimeout,
                        cancellationToken).ConfigureAwait(false))
                    {
                        var data = sse.Data.Trim();
                        if (string.IsNullOrEmpty(data) || string.Equals(data, "[DONE]", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        foreach (var chunk in ParseGeminiInteractionsEvent(sse.EventType, data, interactionsState))
                        {
                            yield return chunk;
                        }
                    }

                    foreach (var chunk in FlushPendingInteractionsToolCalls(interactionsState))
                    {
                        yield return chunk;
                    }

                    yield break;
                }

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
            var endpoint = ResolveModelsEndpoint(config.BaseUrl);

            var client = CreateHttpClient(globalSettings, config, out var shouldDispose);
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
                    ? new ModelFetchResult(true, models, CoreStrings.ProviderFetchedGeminiModels(models.Count))
                    : new ModelFetchResult(false, [], CoreStrings.ProviderNoModelsReturned(config.DisplayName));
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
        bool isInteractionsApi,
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
                if (isInteractionsApi)
                {
                    req.Headers.TryAddWithoutValidation("Api-Revision", InteractionsApiRevision);
                }

                ApplyCustomHeaders(req, config);
                return req;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken,
            maxRetries: 1,
            defaultRetryDelayMs: HttpClientFactory is null ? 1000 : 10);

    private static string ResolveModelsEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim();
        var queryIdx = trimmed.IndexOf('?');
        if (queryIdx >= 0)
        {
            trimmed = trimmed[..queryIdx];
        }

        trimmed = trimmed.TrimEnd('/');
        if (trimmed.EndsWith("/interactions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/interactions".Length].TrimEnd('/');
        }
        else
        {
            var modelsIdx = trimmed.IndexOf("/models/", StringComparison.OrdinalIgnoreCase);
            if (modelsIdx > 0)
            {
                trimmed = trimmed[..modelsIdx].TrimEnd('/');
            }
        }

        if (trimmed.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return trimmed.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase) ||
               trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{trimmed}/models"
            : $"{trimmed}/v1beta/models";
    }

    private static bool IsUnsupportedInteractionsThinkingError(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
        {
            return false;
        }

        return errorBody.Contains("thinking_summaries", StringComparison.OrdinalIgnoreCase) ||
               errorBody.Contains("thinking_level", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnsupportedTemperatureError(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
        {
            return false;
        }

        return errorBody.Contains("temperature", StringComparison.OrdinalIgnoreCase) ||
               errorBody.Contains("sampling", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildGeminiInteractionsPayload(
        AiChatRequest request,
        bool includeTools = true,
        bool includeTemperature = true,
        bool includeThinkingSummaries = true,
        bool includeThinkingLevel = true,
        bool includeGenerationConfig = true)
    {
        var normalizedModel = request.Model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? request.Model["models/".Length..]
            : request.Model;

        var root = new JsonObject
        {
            ["model"] = normalizedModel,
            ["stream"] = true,
        };

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["system_instruction"] = request.SystemPrompt.Trim();
        }

        var isSimpleSingleUserText = request.Messages.Count == 1 &&
                                     string.Equals(request.Messages[0].Role, ChatMessageRole.User, StringComparison.OrdinalIgnoreCase) &&
                                     !(request.Messages[0].Attachments?.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)) ?? false) &&
                                     request.Messages[0].ToolCalls is not { Count: > 0 };

        if (isSimpleSingleUserText)
        {
            root["input"] = request.Messages[0].Content;
        }
        else
        {
            var stepsArr = new JsonArray();
            foreach (var msg in request.Messages)
            {
                if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase))
                {
                    var resultParts = new JsonArray();
                    resultParts.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = msg.Content ?? string.Empty,
                    });
                    stepsArr.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "function_result",
                        ["call_id"] = string.IsNullOrWhiteSpace(msg.ToolCallId) ? $"call_{Guid.NewGuid():N}" : msg.ToolCallId,
                        ["name"] = string.IsNullOrWhiteSpace(msg.ToolName) ? "tool" : msg.ToolName,
                        ["result"] = resultParts,
                    });
                    continue;
                }

                if (string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(msg.ThoughtSignature))
                    {
                        stepsArr.Add((JsonNode)new JsonObject
                        {
                            ["type"] = "thought",
                            ["signature"] = msg.ThoughtSignature,
                        });
                    }

                    if (!string.IsNullOrWhiteSpace(msg.Content) || msg.ToolCalls is not { Count: > 0 })
                    {
                        var outContent = new JsonArray();
                        outContent.Add((JsonNode)new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = msg.Content ?? string.Empty,
                        });
                        stepsArr.Add((JsonNode)new JsonObject
                        {
                            ["type"] = "model_output",
                            ["content"] = outContent,
                        });
                    }

                    if (msg.ToolCalls is { Count: > 0 })
                    {
                        string? lastEmittedSig = msg.ThoughtSignature;
                        foreach (var tc in msg.ToolCalls)
                        {
                            if (!string.IsNullOrWhiteSpace(tc.ThoughtSignature) &&
                                !string.Equals(tc.ThoughtSignature, lastEmittedSig, StringComparison.Ordinal))
                            {
                                stepsArr.Add((JsonNode)new JsonObject
                                {
                                    ["type"] = "thought",
                                    ["signature"] = tc.ThoughtSignature,
                                });
                                lastEmittedSig = tc.ThoughtSignature;
                            }

                            JsonNode argsNode;
                            try
                            {
                                argsNode = JsonNode.Parse(tc.ArgumentsJson) is JsonObject parsedArgs ? parsedArgs : new JsonObject();
                            }
                            catch (JsonException)
                            {
                                argsNode = new JsonObject();
                            }

                            stepsArr.Add((JsonNode)new JsonObject
                            {
                                ["type"] = "function_call",
                                ["id"] = string.IsNullOrWhiteSpace(tc.CallId) ? $"gemini_{Guid.NewGuid():N}" : tc.CallId,
                                ["name"] = tc.Name,
                                ["arguments"] = argsNode,
                            });
                        }
                    }

                    continue;
                }

                var userContent = new JsonArray();
                if (!string.IsNullOrEmpty(msg.Content))
                {
                    userContent.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = msg.Content,
                    });
                }

                if (msg.Attachments is { Count: > 0 })
                {
                    foreach (var img in msg.Attachments.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)))
                    {
                        var mime = string.IsNullOrWhiteSpace(img.MimeType) ? "image/png" : img.MimeType.Trim();
                        userContent.Add((JsonNode)new JsonObject
                        {
                            ["type"] = "image",
                            ["data"] = img.Base64Data,
                            ["mime_type"] = mime,
                        });
                    }
                }

                if (userContent.Count == 0)
                {
                    userContent.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "text",
                        ["text"] = string.Empty,
                    });
                }

                stepsArr.Add((JsonNode)new JsonObject
                {
                    ["type"] = "user_input",
                    ["content"] = userContent,
                });
            }

            root["input"] = stepsArr;
        }

        if (includeGenerationConfig)
        {
            var genConfig = new JsonObject();
            if (includeTemperature && request.SupportsTemperature && request.Temperature.HasValue)
            {
                genConfig["temperature"] = Math.Clamp(request.Temperature.Value, 0.0, 2.0);
            }

            if (request.MaxOutputTokens is > 0)
            {
                genConfig["max_output_tokens"] = request.MaxOutputTokens.Value;
            }

            if (request.ReasoningStrategy is ReasoningMappingStrategy.GeminiThinkingLevel or ReasoningMappingStrategy.GeminiThinkingBudget)
            {
                var level = request.IsReasoningEffortExplicit
                    ? ModelCatalogDisplayHelpers.NormalizeReasoningLevel(request.ReasoningEffort)
                    : null;

                if (includeThinkingLevel && level is not null)
                {
                    var mapped = level switch
                    {
                        "off" or "minimal" => "minimal",
                        "low" => "low",
                        "medium" => "medium",
                        "high" => "high",
                        "xhigh" or "max" => "xhigh",
                        _ => "medium",
                    };
                    genConfig["thinking_level"] = mapped;
                }

                if (includeThinkingSummaries && !string.Equals(level, "off", StringComparison.Ordinal))
                {
                    genConfig["thinking_summaries"] = "auto";
                }
            }

            if (genConfig.Count > 0)
            {
                root["generation_config"] = genConfig;
            }
        }

        if (includeTools && request.Tools is { Count: > 0 })
        {
            var toolsArr = new JsonArray();
            foreach (var tool in request.Tools)
            {
                toolsArr.Add((JsonNode)new JsonObject
                {
                    ["type"] = "function",
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = OpenAiCompatibleProvider.ParseSchemaOrDefault(tool.ParametersJsonSchema),
                });
            }

            root["tools"] = toolsArr;
        }

        return root.ToJsonString();
    }

    private static string BuildGeminiPayload(
        AiChatRequest request,
        bool includeTools = true,
        bool includeTemperature = true,
        bool includeToolConfig = true)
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
        double? effectiveTemp = includeTemperature && request.SupportsTemperature && request.Temperature.HasValue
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

            if (includeToolConfig && request.ToolChoice == AiToolChoiceMode.None)
            {
                root["toolConfig"] = new JsonObject
                {
                    ["functionCallingConfig"] = new JsonObject
                    {
                        ["mode"] = "NONE",
                    },
                };
            }
        }

        return root.ToJsonString();
    }

    private static string ResolveStreamEndpoint(string baseUrl, string model) =>
        ProviderProtocols.ResolveGeminiGenerateContentEndpoint(baseUrl, model);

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
                throw new AiProviderException(CoreStrings.GeminiApiError(detail));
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

    private static IEnumerable<AiStreamChunk> ParseGeminiInteractionsEvent(
        string? sseEventType,
        string json,
        GeminiInteractionsStreamState state)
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
            if (root.ValueKind != JsonValueKind.Object)
            {
                yield break;
            }

            var eventType = ReadOptionalString(root, "event_type")
                ?? ReadOptionalString(root, "type")
                ?? sseEventType;

            if (string.Equals(eventType, "error", StringComparison.OrdinalIgnoreCase) ||
                (root.TryGetProperty("error", out var errProp) && errProp.ValueKind != JsonValueKind.Null))
            {
                var detail = ExtractServerErrorMessage(json);
                throw new AiProviderException(CoreStrings.GeminiApiError(detail));
            }

            if (string.Equals(eventType, "step.start", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(eventType, "content.start", StringComparison.OrdinalIgnoreCase))
            {
                var idx = ReadOptionalInt(root, "index") ?? state.NextFallbackIndex++;
                if ((root.TryGetProperty("step", out var stepEl) || root.TryGetProperty("content", out stepEl)) &&
                    stepEl.ValueKind == JsonValueKind.Object)
                {
                    var stepSig = TryReadInteractionsSignature(stepEl);
                    if (stepSig is not null)
                    {
                        state.PendingThoughtSignature = stepSig;
                    }

                    var stepType = ReadOptionalString(stepEl, "type");
                    if (string.Equals(stepType, "function_call", StringComparison.OrdinalIgnoreCase))
                    {
                        var callId = ReadOptionalString(stepEl, "id")
                            ?? ReadOptionalString(stepEl, "call_id")
                            ?? $"gemini_{Guid.NewGuid():N}";
                        var name = ReadOptionalString(stepEl, "name") ?? string.Empty;
                        var initialArgs = ExtractFunctionArgumentsText(stepEl);
                        var effectiveSig = stepSig ?? state.PendingThoughtSignature;
                        state.PendingThoughtSignature = null;
                        state.PendingFunctionCalls[idx] = new InteractionsPendingToolCall(callId, name, initialArgs, effectiveSig);
                    }
                    else if (string.Equals(stepType, "text", StringComparison.OrdinalIgnoreCase))
                    {
                        var startText = ReadOptionalString(stepEl, "text");
                        if (!string.IsNullOrEmpty(startText))
                        {
                            yield return new AiStreamChunk(AiChunkKind.Content, startText, ThoughtSignature: stepSig);
                        }
                    }
                }

                yield break;
            }

            if (string.Equals(eventType, "step.delta", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(eventType, "content.delta", StringComparison.OrdinalIgnoreCase))
            {
                var idx = ReadOptionalInt(root, "index") ?? 0;
                if (!root.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
                {
                    yield break;
                }

                var deltaType = ReadOptionalString(delta, "type");
                var deltaSig = TryReadInteractionsSignature(delta);
                if (deltaSig is not null)
                {
                    state.PendingThoughtSignature = deltaSig;
                }

                if (string.Equals(deltaType, "text", StringComparison.OrdinalIgnoreCase))
                {
                    var text = ReadOptionalString(delta, "text");
                    if (!string.IsNullOrEmpty(text))
                    {
                        state.HasEmittedContent = true;
                        yield return new AiStreamChunk(AiChunkKind.Content, text, ThoughtSignature: deltaSig);
                    }

                    yield break;
                }

                if (string.Equals(deltaType, "thought_summary", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(deltaType, "thought", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var thoughtText in ExtractInteractionsThoughtTexts(delta))
                    {
                        if (!string.IsNullOrEmpty(thoughtText))
                        {
                            yield return new AiStreamChunk(AiChunkKind.Reasoning, thoughtText, ThoughtSignature: deltaSig);
                        }
                    }

                    yield break;
                }

                if (string.Equals(deltaType, "thought_signature", StringComparison.OrdinalIgnoreCase))
                {
                    yield break;
                }

                if (string.Equals(deltaType, "arguments", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(deltaType, "function_call_arguments", StringComparison.OrdinalIgnoreCase))
                {
                    var frag = ReadOptionalString(delta, "partial_arguments")
                        ?? ExtractFunctionArgumentsText(delta);
                    if (!string.IsNullOrEmpty(frag) && state.PendingFunctionCalls.TryGetValue(idx, out var pending))
                    {
                        pending.ArgumentsBuilder.Append(frag);
                    }

                    yield break;
                }

                if (string.Equals(deltaType, "function_call", StringComparison.OrdinalIgnoreCase))
                {
                    var name = ReadOptionalString(delta, "name") ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        var callId = ReadOptionalString(delta, "id")
                            ?? ReadOptionalString(delta, "call_id")
                            ?? $"gemini_{Guid.NewGuid():N}";
                        var args = ExtractFunctionArgumentsText(delta);
                        var effectiveSig = deltaSig ?? state.PendingThoughtSignature;
                        state.PendingThoughtSignature = null;
                        if (state.PendingFunctionCalls.TryGetValue(idx, out var existing))
                        {
                            if (!string.IsNullOrEmpty(args))
                            {
                                existing.ArgumentsBuilder.Append(args);
                            }
                        }
                        else
                        {
                            state.PendingFunctionCalls[idx] = new InteractionsPendingToolCall(callId, name, args, effectiveSig);
                        }
                    }

                    yield break;
                }

                yield break;
            }

            if (string.Equals(eventType, "step.stop", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(eventType, "step.complete", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(eventType, "content.stop", StringComparison.OrdinalIgnoreCase))
            {
                var idx = ReadOptionalInt(root, "index") ?? -1;
                if (idx >= 0 && state.PendingFunctionCalls.Remove(idx, out var completed) && !string.IsNullOrWhiteSpace(completed.Name))
                {
                    yield return completed.ToChunk();
                }

                yield break;
            }

            if (string.Equals(eventType, "interaction.completed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(eventType, "interaction.complete", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var flushed in FlushPendingInteractionsToolCalls(state))
                {
                    yield return flushed;
                }

                if (!state.HasEmittedContent &&
                    root.TryGetProperty("interaction", out var completedInteraction) &&
                    completedInteraction.ValueKind == JsonValueKind.Object)
                {
                    foreach (var chunk in ParseInteractionsObjectBody(completedInteraction, includeUsage: false))
                    {
                        if (chunk.Kind == AiChunkKind.Content)
                        {
                            state.HasEmittedContent = true;
                        }

                        yield return chunk;
                    }
                }

                if (TryGetInteractionsUsageElement(root, out var usageObj) &&
                    TryBuildInteractionsUsageChunk(usageObj) is { } usageChunk)
                {
                    yield return usageChunk;
                }
            }
        }
    }

    private static IEnumerable<AiStreamChunk> ParseNonStreamingGeminiInteractionsJson(string json)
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
            if (root.ValueKind == JsonValueKind.Array)
            {
                var arrayState = new GeminiInteractionsStreamState();
                foreach (var elem in root.EnumerateArray())
                {
                    if (elem.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (elem.TryGetProperty("event_type", out _) || elem.TryGetProperty("delta", out _))
                    {
                        foreach (var chunk in ParseGeminiInteractionsEvent(null, elem.GetRawText(), arrayState))
                        {
                            yield return chunk;
                        }
                    }
                    else
                    {
                        foreach (var chunk in ParseInteractionsObjectBody(elem, includeUsage: true))
                        {
                            yield return chunk;
                        }
                    }
                }

                foreach (var flushed in FlushPendingInteractionsToolCalls(arrayState))
                {
                    yield return flushed;
                }

                yield break;
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                yield break;
            }

            foreach (var chunk in ParseInteractionsObjectBody(root, includeUsage: true))
            {
                yield return chunk;
            }
        }
    }

    private static IEnumerable<AiStreamChunk> ParseInteractionsObjectBody(JsonElement root, bool includeUsage)
    {
        if (root.TryGetProperty("error", out var errObj) && errObj.ValueKind != JsonValueKind.Null)
        {
            var detail = ExtractServerErrorMessage(root.GetRawText());
            throw new AiProviderException(CoreStrings.GeminiApiError(detail));
        }

        if (includeUsage &&
            TryGetInteractionsUsageElement(root, out var usageObj) &&
            TryBuildInteractionsUsageChunk(usageObj) is { } usageChunk)
        {
            yield return usageChunk;
        }

        string? pendingSig = null;

        if (root.TryGetProperty("steps", out var stepsArr) && stepsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var step in stepsArr.EnumerateArray())
            {
                if (step.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var stepSig = TryReadInteractionsSignature(step);
                if (stepSig is not null)
                {
                    pendingSig = stepSig;
                }

                var stepType = ReadOptionalString(step, "type");
                if (string.Equals(stepType, "thought", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var thoughtText in ExtractInteractionsThoughtTexts(step))
                    {
                        if (!string.IsNullOrEmpty(thoughtText))
                        {
                            yield return new AiStreamChunk(AiChunkKind.Reasoning, thoughtText, ThoughtSignature: stepSig);
                        }
                    }

                    continue;
                }

                if (string.Equals(stepType, "function_call", StringComparison.OrdinalIgnoreCase))
                {
                    var name = ReadOptionalString(step, "name") ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        var callId = ReadOptionalString(step, "id")
                            ?? ReadOptionalString(step, "call_id")
                            ?? $"gemini_{Guid.NewGuid():N}";
                        var args = ExtractFunctionArgumentsText(step);
                        var effectiveSig = stepSig ?? pendingSig;
                        pendingSig = null;
                        yield return new AiStreamChunk(
                            AiChunkKind.ToolCall,
                            string.Empty,
                            ToolCallId: callId,
                            ToolName: name,
                            ToolArgumentsJson: string.IsNullOrWhiteSpace(args) ? "{}" : args,
                            ThoughtSignature: effectiveSig);
                    }

                    continue;
                }

                if (string.Equals(stepType, "model_output", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var text in ExtractInteractionsContentTexts(step))
                    {
                        if (!string.IsNullOrEmpty(text))
                        {
                            yield return new AiStreamChunk(AiChunkKind.Content, text, ThoughtSignature: stepSig);
                        }
                    }

                    if (step.TryGetProperty("function_call", out var embeddedFc) && embeddedFc.ValueKind == JsonValueKind.Object)
                    {
                        var name = ReadOptionalString(embeddedFc, "name") ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            var callId = ReadOptionalString(embeddedFc, "id")
                                ?? ReadOptionalString(embeddedFc, "call_id")
                                ?? $"gemini_{Guid.NewGuid():N}";
                            var args = ExtractFunctionArgumentsText(embeddedFc);
                            var effectiveSig = TryReadInteractionsSignature(embeddedFc) ?? stepSig ?? pendingSig;
                            pendingSig = null;
                            yield return new AiStreamChunk(
                                AiChunkKind.ToolCall,
                                string.Empty,
                                ToolCallId: callId,
                                ToolName: name,
                                ToolArgumentsJson: string.IsNullOrWhiteSpace(args) ? "{}" : args,
                                ThoughtSignature: effectiveSig);
                        }
                    }

                    continue;
                }

                if (string.Equals(stepType, "text", StringComparison.OrdinalIgnoreCase))
                {
                    var text = ReadOptionalString(step, "text");
                    if (!string.IsNullOrEmpty(text))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Content, text, ThoughtSignature: stepSig);
                    }
                }
            }

            yield break;
        }

        if (root.TryGetProperty("outputs", out var outputsArr) && outputsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var output in outputsArr.EnumerateArray())
            {
                if (output.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var outSig = TryReadInteractionsSignature(output);
                if (outSig is not null)
                {
                    pendingSig = outSig;
                }

                var outType = ReadOptionalString(output, "type");
                if (string.Equals(outType, "thought", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var thoughtText in ExtractInteractionsThoughtTexts(output))
                    {
                        if (!string.IsNullOrEmpty(thoughtText))
                        {
                            yield return new AiStreamChunk(AiChunkKind.Reasoning, thoughtText, ThoughtSignature: outSig);
                        }
                    }
                }
                else if (string.Equals(outType, "function_call", StringComparison.OrdinalIgnoreCase))
                {
                    var name = ReadOptionalString(output, "name") ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        var callId = ReadOptionalString(output, "id")
                            ?? ReadOptionalString(output, "call_id")
                            ?? $"gemini_{Guid.NewGuid():N}";
                        var args = ExtractFunctionArgumentsText(output);
                        var effectiveSig = outSig ?? pendingSig;
                        pendingSig = null;
                        yield return new AiStreamChunk(
                            AiChunkKind.ToolCall,
                            string.Empty,
                            ToolCallId: callId,
                            ToolName: name,
                            ToolArgumentsJson: string.IsNullOrWhiteSpace(args) ? "{}" : args,
                            ThoughtSignature: effectiveSig);
                    }
                }
                else if (string.Equals(outType, "text", StringComparison.OrdinalIgnoreCase))
                {
                    var text = ReadOptionalString(output, "text");
                    if (!string.IsNullOrEmpty(text))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Content, text, ThoughtSignature: outSig);
                    }
                }
            }
        }
    }

    private static IEnumerable<AiStreamChunk> FlushPendingInteractionsToolCalls(GeminiInteractionsStreamState state)
    {
        if (state.PendingFunctionCalls.Count == 0)
        {
            yield break;
        }

        foreach (var kv in state.PendingFunctionCalls.OrderBy(k => k.Key).ToList())
        {
            state.PendingFunctionCalls.Remove(kv.Key);
            if (!string.IsNullOrWhiteSpace(kv.Value.Name))
            {
                yield return kv.Value.ToChunk();
            }
        }
    }

    private static bool TryGetInteractionsUsageElement(JsonElement root, out JsonElement usageObj)
    {
        if (root.TryGetProperty("interaction", out var interactionObj) &&
            interactionObj.ValueKind == JsonValueKind.Object &&
            interactionObj.TryGetProperty("usage", out usageObj) &&
            usageObj.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        if (root.TryGetProperty("usage", out usageObj) && usageObj.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        usageObj = default;
        return false;
    }

    private static AiStreamChunk? TryBuildInteractionsUsageChunk(JsonElement usage)
    {
        var inTok = ReadFirstPositiveInt(usage, "total_input_tokens", "input_tokens", "prompt_tokens");
        var rawOutTok = ReadFirstPositiveInt(usage, "total_output_tokens", "output_tokens");
        var thoughtsTok = ReadFirstPositiveInt(usage, "total_thought_tokens", "thought_tokens", "thoughts_tokens");
        var cacheTok = ReadFirstPositiveInt(usage, "total_cached_tokens", "cached_tokens", "cached_input_tokens");
        var totalTok = ReadFirstPositiveInt(usage, "total_tokens");

        var outTok = rawOutTok;
        if (thoughtsTok > 0)
        {
            var alreadyFolded =
                totalTok > 0 &&
                inTok > 0 &&
                rawOutTok > 0 &&
                inTok + rawOutTok == totalTok &&
                inTok + rawOutTok + thoughtsTok > totalTok;
            if (!alreadyFolded)
            {
                outTok = rawOutTok + thoughtsTok;
            }
        }

        if (inTok <= 0 && outTok <= 0 && cacheTok <= 0)
        {
            return null;
        }

        return new AiStreamChunk(
            AiChunkKind.Usage,
            string.Empty,
            inTok,
            outTok,
            cacheTok,
            ThoughtsTokens: thoughtsTok);
    }

    private static IEnumerable<string> ExtractInteractionsThoughtTexts(JsonElement obj)
    {
        if (obj.TryGetProperty("summary", out var summaryEl))
        {
            foreach (var t in ExtractTextFromNode(summaryEl))
            {
                yield return t;
            }
        }

        if (obj.TryGetProperty("content", out var contentEl))
        {
            foreach (var t in ExtractTextFromNode(contentEl))
            {
                yield return t;
            }
        }

        var directThought = ReadOptionalString(obj, "thought");
        if (!string.IsNullOrEmpty(directThought))
        {
            yield return directThought;
        }

        var directText = ReadOptionalString(obj, "text");
        if (!string.IsNullOrEmpty(directText))
        {
            yield return directText;
        }
    }

    private static IEnumerable<string> ExtractInteractionsContentTexts(JsonElement obj)
    {
        if (obj.TryGetProperty("content", out var contentEl))
        {
            foreach (var t in ExtractTextFromNode(contentEl))
            {
                yield return t;
            }
        }

        var directText = ReadOptionalString(obj, "text");
        if (!string.IsNullOrEmpty(directText))
        {
            yield return directText;
        }
    }

    private static IEnumerable<string> ExtractTextFromNode(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.String)
        {
            var str = node.GetString();
            if (!string.IsNullOrEmpty(str))
            {
                yield return str;
            }

            yield break;
        }

        if (node.ValueKind == JsonValueKind.Object)
        {
            var txt = ReadOptionalString(node, "text");
            if (!string.IsNullOrEmpty(txt))
            {
                yield return txt;
            }

            yield break;
        }

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var str = item.GetString();
                    if (!string.IsNullOrEmpty(str))
                    {
                        yield return str;
                    }
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    var txt = ReadOptionalString(item, "text");
                    if (!string.IsNullOrEmpty(txt))
                    {
                        yield return txt;
                    }
                }
            }
        }
    }

    private static string ExtractFunctionArgumentsText(JsonElement obj)
    {
        if (obj.TryGetProperty("arguments", out var argsProp))
        {
            if (argsProp.ValueKind == JsonValueKind.String)
            {
                return argsProp.GetString() ?? string.Empty;
            }

            if (argsProp.ValueKind == JsonValueKind.Object)
            {
                return argsProp.GetRawText();
            }
        }

        if (obj.TryGetProperty("args", out var shortArgsProp))
        {
            if (shortArgsProp.ValueKind == JsonValueKind.String)
            {
                return shortArgsProp.GetString() ?? string.Empty;
            }

            if (shortArgsProp.ValueKind == JsonValueKind.Object)
            {
                return shortArgsProp.GetRawText();
            }
        }

        return string.Empty;
    }

    private static string? TryReadInteractionsSignature(JsonElement obj) =>
        ReadOptionalString(obj, "signature")
        ?? TryReadThoughtSignature(obj);

    private static string? ReadOptionalString(JsonElement obj, string propertyName)
    {
        if (obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var value = prop.GetString();
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return null;
    }

    private static int? ReadOptionalInt(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) &&
        prop.ValueKind == JsonValueKind.Number &&
        prop.TryGetInt32(out var val)
            ? val
            : null;

    private static int ReadFirstPositiveInt(JsonElement obj, params string[] propertyNames)
    {
        foreach (var name in propertyNames)
        {
            var value = ReadPositiveInt(obj, name);
            if (value > 0)
            {
                return value;
            }
        }

        return 0;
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

    private sealed class GeminiInteractionsStreamState
    {
        public string? PendingThoughtSignature { get; set; }

        public bool HasEmittedContent { get; set; }

        public int NextFallbackIndex { get; set; }

        public Dictionary<int, InteractionsPendingToolCall> PendingFunctionCalls { get; } = [];
    }

    private sealed class InteractionsPendingToolCall
    {
        public InteractionsPendingToolCall(string callId, string name, string initialArgs, string? thoughtSignature)
        {
            CallId = callId;
            Name = name;
            ThoughtSignature = thoughtSignature;
            ArgumentsBuilder = new System.Text.StringBuilder(initialArgs);
        }

        public string CallId { get; }

        public string Name { get; }

        public string? ThoughtSignature { get; }

        public System.Text.StringBuilder ArgumentsBuilder { get; }

        public AiStreamChunk ToChunk() => new(
            AiChunkKind.ToolCall,
            string.Empty,
            ToolCallId: string.IsNullOrWhiteSpace(CallId) ? $"gemini_{Guid.NewGuid():N}" : CallId,
            ToolName: Name,
            ToolArgumentsJson: ArgumentsBuilder.Length > 0 ? ArgumentsBuilder.ToString() : "{}",
            ThoughtSignature: ThoughtSignature);
    }
}
