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

public class OpenAiCompatibleProvider : AiProviderBase
{
    public OpenAiCompatibleProvider(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
        : base(httpClientFactory)
    {
    }

    public override AiProviderType ProviderType => AiProviderType.OpenAI;

    protected virtual bool SupportsTemperature(AiChatRequest request)
    {
        if (!request.SupportsTemperature || !request.Temperature.HasValue)
        {
            return false;
        }

        return SupportsTemperature(request.Model);
    }

    protected virtual bool SupportsTemperature(string model)
    {
        var resolved = ModelCatalogService.Default.ResolveModel(null, model);
        return resolved.SupportsTemperature.Value;
    }

    protected virtual string ResolveEndpoint(ProviderConfig config, out bool isResponsesApi)
    {
        if (ProviderProtocols.Normalize(config.Protocol, config.ProviderId) == ProviderProtocols.OpenAiResponses)
        {
            isResponsesApi = true;
            return ProviderProtocols.ResolveOpenAiResponsesEndpoint(config.BaseUrl);
        }

        return ResolveEndpoint(config.BaseUrl, out isResponsesApi);
    }

    protected virtual string ResolveEndpoint(string baseUrl, out bool isResponsesApi)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/responses", StringComparison.OrdinalIgnoreCase))
        {
            isResponsesApi = true;
            return trimmed;
        }

        isResponsesApi = false;
        return ProviderProtocols.ResolveOpenAiChatEndpoint(trimmed);
    }

    protected static bool IsAnthropicCompatibleEndpoint(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        return path.Contains("/anthropic", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/v1/messages", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/messages", StringComparison.OrdinalIgnoreCase);
    }

    public override async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
        AiChatRequest request,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ValidateConfigBeforeRequest(config, apiKey);

        var normalizedProtocol = ProviderProtocols.Normalize(config.Protocol, config.ProviderId);

        // Seamlessly support Anthropic-compatible gateways (e.g. Z.AI https://api.z.ai/api/anthropic, DeepSeek /anthropic)
        if (normalizedProtocol == ProviderProtocols.OpenAi && IsAnthropicCompatibleEndpoint(config.BaseUrl))
        {
            var anthropicDelegate = new AnthropicProvider(HttpClientFactory)
            {
                ConnectTimeoutOverride = ConnectTimeoutOverride,
                StreamIdleTimeoutOverride = StreamIdleTimeoutOverride,
            };
            await foreach (var chunk in anthropicDelegate.StreamChatAsync(request, config, apiKey, globalSettings, cancellationToken).ConfigureAwait(false))
            {
                yield return chunk;
            }

            yield break;
        }

        var endpoint = ResolveEndpoint(config, out var isResponsesApi);
        var allowUsageOpt = true;
        var allowTools = request.Tools is { Count: > 0 };
        var allowToolChoice = allowTools;
        var hasAssistantReasoningInToolMessages = !isResponsesApi && request.Messages.Any(m =>
            string.Equals(m.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) &&
            m.ToolCalls is { Count: > 0 } &&
            !string.IsNullOrEmpty(m.ReasoningContent));
        var allowAssistantReasoningContent = hasAssistantReasoningInToolMessages;
        var jsonPayload = isResponsesApi
            ? BuildResponsesPayload(request, includeTools: allowTools, includeToolChoice: allowToolChoice)
            : BuildChatCompletionsPayload(
                request,
                includeUsageOption: allowUsageOpt,
                includeTools: allowTools,
                includeToolChoice: allowToolChoice,
                includeAssistantReasoningContent: allowAssistantReasoningContent);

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
                    response = await SendOpenAiPostAsync(client, endpoint, jsonPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);

                    // Auto-fallback for proxies / models that reject stream_options, reasoning_content, tool_choice, or tools
                    for (var attempt = 0; attempt < 3 && response.StatusCode == System.Net.HttpStatusCode.BadRequest; attempt++)
                    {
                        var errBody = await response.Content.ReadAsStringAsync(connectCts.Token).ConfigureAwait(false);
                        if (!isResponsesApi && allowUsageOpt &&
                            (errBody.Contains("stream_options", StringComparison.OrdinalIgnoreCase) ||
                             errBody.Contains("include_usage", StringComparison.OrdinalIgnoreCase)))
                        {
                            response.Dispose();
                            response = null;
                            allowUsageOpt = false;
                            var fallbackPayload = BuildChatCompletionsPayload(
                                request,
                                includeUsageOption: false,
                                includeTools: allowTools,
                                includeToolChoice: allowToolChoice,
                                includeAssistantReasoningContent: allowAssistantReasoningContent);
                            response = await SendOpenAiPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (!isResponsesApi && allowAssistantReasoningContent && IsUnsupportedReasoningContentError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowAssistantReasoningContent = false;
                            var fallbackPayload = BuildChatCompletionsPayload(
                                request,
                                includeUsageOption: allowUsageOpt,
                                includeTools: allowTools,
                                includeToolChoice: allowToolChoice,
                                includeAssistantReasoningContent: false);
                            response = await SendOpenAiPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (allowToolChoice && IsUnsupportedToolChoiceError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowToolChoice = false;
                            var fallbackPayload = isResponsesApi
                                ? BuildResponsesPayload(request, includeTools: allowTools, includeToolChoice: false)
                                : BuildChatCompletionsPayload(
                                    request,
                                    includeUsageOption: allowUsageOpt,
                                    includeTools: allowTools,
                                    includeToolChoice: false,
                                    includeAssistantReasoningContent: allowAssistantReasoningContent);
                            response = await SendOpenAiPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
                            continue;
                        }

                        if (allowTools && IsUnsupportedToolsError(errBody))
                        {
                            response.Dispose();
                            response = null;
                            allowTools = false;
                            allowToolChoice = false;
                            var fallbackPayload = isResponsesApi
                                ? BuildResponsesPayload(request, includeTools: false, includeToolChoice: false)
                                : BuildChatCompletionsPayload(
                                    request,
                                    includeUsageOption: allowUsageOpt,
                                    includeTools: false,
                                    includeToolChoice: false,
                                    includeAssistantReasoningContent: allowAssistantReasoningContent);
                            response = await SendOpenAiPostAsync(client, endpoint, fallbackPayload, apiKey, config, connectCts.Token).ConfigureAwait(false);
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
                if (nonStreamingJsonBody is not null)
                {
                    foreach (var chunk in ParseNonStreamingJsonBody(nonStreamingJsonBody))
                    {
                        yield return chunk;
                    }

                    yield break;
                }

                var pendingChatToolCalls = new SortedDictionary<int, ToolCallAccumulator>();
                var pendingRespToolCalls = new Dictionary<string, ToolCallAccumulator>(StringComparer.Ordinal);
                var respToolOrder = new List<string>();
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

                    if (string.Equals(data, "[DONE]", StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (isResponsesApi)
                    {
                        foreach (var chunk in ParseResponsesEvent(sse.EventType, data, pendingRespToolCalls, respToolOrder))
                        {
                            yield return chunk;
                        }
                    }
                    else
                    {
                        foreach (var chunk in ParseChatCompletionsEvent(data, pendingChatToolCalls))
                        {
                            yield return chunk;
                        }
                    }
                }

                foreach (var acc in pendingChatToolCalls.Values)
                {
                    if (!string.IsNullOrWhiteSpace(acc.Name))
                    {
                        yield return acc.ToChunk();
                    }
                }

                foreach (var key in respToolOrder)
                {
                    if (pendingRespToolCalls.TryGetValue(key, out var acc) && !string.IsNullOrWhiteSpace(acc.Name))
                    {
                        yield return acc.ToChunk();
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

            if (ProviderProtocols.Normalize(config.Protocol, config.ProviderId) == ProviderProtocols.OpenAi &&
                IsAnthropicCompatibleEndpoint(config.BaseUrl))
            {
                var anthropic = new AnthropicProvider(HttpClientFactory);
                var anthropicResult = await anthropic.FetchModelsAsync(config, apiKey, globalSettings, cancellationToken).ConfigureAwait(false);
                if (anthropicResult.Success && anthropicResult.Models.Count > 0)
                {
                    return anthropicResult;
                }

                // Fallback for Z.AI / BigModel when /api/anthropic/v1/models isn't exposed: try OpenAI-compatible /api/paas/v4/models
                if (Uri.TryCreate(config.BaseUrl.Trim(), UriKind.Absolute, out var uri) &&
                    (uri.Host.Contains("z.ai", StringComparison.OrdinalIgnoreCase) ||
                     uri.Host.Contains("bigmodel.cn", StringComparison.OrdinalIgnoreCase)))
                {
                    var paasUrl = $"{uri.Scheme}://{uri.Authority}/api/paas/v4/models";
                    var fallbackResult = await FetchOpenAiModelsFromUrlAsync(paasUrl, config, apiKey, globalSettings, cancellationToken).ConfigureAwait(false);
                    if (fallbackResult.Success && fallbackResult.Models.Count > 0)
                    {
                        return fallbackResult;
                    }
                }

                return anthropicResult;
            }

            var modelsUrl = ResolveModelsEndpoint(config.BaseUrl);
            return await FetchOpenAiModelsFromUrlAsync(modelsUrl, config, apiKey, globalSettings, cancellationToken).ConfigureAwait(false);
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

    private Task<HttpResponseMessage> SendOpenAiPostAsync(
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
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                }

                ApplyCustomHeaders(req, config);
                return req;
            },
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken,
            maxRetries: 1,
            defaultRetryDelayMs: HttpClientFactory is null ? 1000 : 10);

    private async Task<ModelFetchResult> FetchOpenAiModelsFromUrlAsync(
        string modelsUrl,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken)
    {
        var client = CreateHttpClient(globalSettings, config, out var shouldDispose);
        try
        {
            using var timeoutCts = CreateTimeoutTokenSource(globalSettings with { TimeoutSeconds = Math.Clamp(globalSettings.TimeoutSeconds, 10, 30) }, cancellationToken);
            using var req = new HttpRequestMessage(HttpMethod.Get, modelsUrl);
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            }

            ApplyCustomHeaders(req, config);

            using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            await EnsureSuccessStatusCodeAsync(resp, config.DisplayName, "models", timeoutCts.Token).ConfigureAwait(false);

            var body = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            var models = ParseOpenAiModelList(body);
            return models.Count > 0
                ? new ModelFetchResult(true, models, CoreStrings.ProviderFetchedModels(models.Count))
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

    private static string ResolveModelsEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/chat/completions".Length];
        }
        else if (trimmed.EndsWith("/responses", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/responses".Length];
        }

        if (trimmed.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return $"{trimmed}/models";
    }

    internal static IReadOnlyList<AiModelInfo> ParseOpenAiModelList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        JsonElement array = default;
        if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.Array)
            {
                array = dataProp;
            }
            else if (root.TryGetProperty("models", out var modelsProp) && modelsProp.ValueKind == JsonValueKind.Array)
            {
                array = modelsProp;
            }
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<AiModelInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? id = null;
            if (TryGetNonEmptyString(item, "id", out var idStr))
            {
                id = idStr;
            }
            else if (TryGetNonEmptyString(item, "name", out var nameStr))
            {
                id = nameStr;
            }

            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                continue;
            }

            int? ctx = TryGetPositiveInt(item, "context_length")
                ?? TryGetPositiveInt(item, "context_window")
                ?? TryGetPositiveInt(item, "max_model_len")
                ?? TryGetPositiveInt(item, "max_input_tokens")
                ?? TryGetPositiveInt(item, "input_token_limit");

            int? maxOut = TryGetPositiveInt(item, "max_completion_tokens")
                ?? TryGetPositiveInt(item, "max_output_tokens")
                ?? TryGetPositiveInt(item, "max_tokens")
                ?? TryGetPositiveInt(item, "output_token_limit");

            if (maxOut is null &&
                item.TryGetProperty("top_provider", out var topProvider) &&
                topProvider.ValueKind == JsonValueKind.Object)
            {
                maxOut = TryGetPositiveInt(topProvider, "max_completion_tokens");
            }

            string? displayName = TryGetNonEmptyString(item, "display_name", out var dispName) ? dispName : null;

            bool? vision = null;
            if (item.TryGetProperty("architecture", out var arch) &&
                arch.ValueKind == JsonValueKind.Object &&
                TryGetNonEmptyString(arch, "modality", out var modality) &&
                modality.Contains("image", StringComparison.OrdinalIgnoreCase))
            {
                vision = true;
            }

            bool? reasoning = null;
            if (item.TryGetProperty("supported_parameters", out var supportedParams) &&
                supportedParams.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in supportedParams.EnumerateArray())
                {
                    if (p.ValueKind == JsonValueKind.String &&
                        string.Equals(p.GetString(), "reasoning", StringComparison.OrdinalIgnoreCase))
                    {
                        reasoning = true;
                        break;
                    }
                }
            }

            list.Add(AiModelInfo.InferMetadata(
                id,
                apiContextTokens: ctx,
                apiVision: vision,
                apiReasoning: reasoning,
                apiMaxOutputTokens: maxOut,
                apiDisplayName: displayName,
                isFromRemoteApi: true));
        }

        return list.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static int? TryGetPositiveInt(JsonElement element, string propName)
    {
        if (element.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) && val > 0)
        {
            return val;
        }

        return null;
    }

    private string BuildChatCompletionsPayload(
        AiChatRequest request,
        bool includeUsageOption = true,
        bool includeTools = true,
        bool includeToolChoice = true,
        bool includeAssistantReasoningContent = true)
    {
        var hasImages = request.Messages.Any(m => m.Attachments is { Count: > 0 } atts && atts.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)));
        var hasTools = includeTools && request.Tools is { Count: > 0 };
        var hasToolMessages = request.Messages.Any(m =>
            m.ToolCalls is { Count: > 0 } ||
            string.Equals(m.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase));

        var useMaxCompletionTokens = request.ReasoningStrategy == ReasoningMappingStrategy.OpenAiEffort;
        ResolveOpenAiChatReasoningFields(request, out var wireEffort, out var wireThinkingType);

        if (!hasImages && !hasTools && !hasToolMessages)
        {
            var messages = new List<OpenAiMessageDto>();
            if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            {
                messages.Add(new OpenAiMessageDto { Role = "system", Content = request.SystemPrompt.Trim() });
            }

            foreach (var msg in request.Messages)
            {
                messages.Add(new OpenAiMessageDto { Role = msg.Role, Content = msg.Content });
            }

            var dto = new OpenAiChatRequestDto
            {
                Model = request.Model,
                Messages = messages,
                Stream = true,
                Temperature = SupportsTemperature(request) ? Math.Clamp(request.Temperature!.Value, 0.0, 2.0) : null,
                MaxTokens = !useMaxCompletionTokens && request.MaxOutputTokens is > 0 ? request.MaxOutputTokens : null,
                MaxCompletionTokens = useMaxCompletionTokens && request.MaxOutputTokens is > 0 ? request.MaxOutputTokens : null,
                ReasoningEffort = wireEffort,
                Thinking = wireThinkingType is not null ? new OpenAiThinkingToggleDto { Type = wireThinkingType } : null,
                StreamOptions = includeUsageOption ? new OpenAiStreamOptionsDto { IncludeUsage = true } : null,
            };

            return JsonSerializer.Serialize(dto, ProviderJsonContext.Default.OpenAiChatRequestDto);
        }

        var root = new JsonObject
        {
            ["model"] = request.Model,
            ["stream"] = true,
        };
        if (includeUsageOption)
        {
            root["stream_options"] = new JsonObject { ["include_usage"] = true };
        }

        if (SupportsTemperature(request))
        {
            root["temperature"] = Math.Clamp(request.Temperature!.Value, 0.0, 2.0);
        }

        if (request.MaxOutputTokens is > 0)
        {
            root[useMaxCompletionTokens ? "max_completion_tokens" : "max_tokens"] = request.MaxOutputTokens.Value;
        }

        if (wireEffort is not null)
        {
            root["reasoning_effort"] = wireEffort;
        }

        if (wireThinkingType is not null)
        {
            root["thinking"] = new JsonObject { ["type"] = wireThinkingType };
        }

        var msgArray = new JsonArray();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            msgArray.Add((JsonNode)new JsonObject
            {
                ["role"] = "system",
                ["content"] = request.SystemPrompt.Trim(),
            });
        }

        foreach (var msg in request.Messages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase))
            {
                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = msg.ToolCallId ?? string.Empty,
                    ["content"] = msg.Content,
                });
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) &&
                msg.ToolCalls is { Count: > 0 })
            {
                var tcArr = new JsonArray();
                foreach (var tc in msg.ToolCalls)
                {
                    tcArr.Add((JsonNode)new JsonObject
                    {
                        ["id"] = tc.CallId,
                        ["type"] = "function",
                        ["function"] = new JsonObject
                        {
                            ["name"] = tc.Name,
                            ["arguments"] = string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson,
                        },
                    });
                }

                var assistObj = new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = string.IsNullOrEmpty(msg.Content) ? null : msg.Content,
                    ["tool_calls"] = tcArr,
                };
                if (includeAssistantReasoningContent && !string.IsNullOrEmpty(msg.ReasoningContent))
                {
                    assistObj["reasoning_content"] = msg.ReasoningContent;
                }

                msgArray.Add((JsonNode)assistObj);
                continue;
            }

            var imageAttachments = msg.Attachments?.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)).ToList();
            if (imageAttachments is { Count: > 0 })
            {
                var parts = new JsonArray();
                parts.Add((JsonNode)new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = msg.Content,
                });
                foreach (var img in imageAttachments)
                {
                    var mime = string.IsNullOrWhiteSpace(img.MimeType) ? "image/png" : img.MimeType.Trim();
                    parts.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject
                        {
                            ["url"] = $"data:{mime};base64,{img.Base64Data}",
                        },
                    });
                }

                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = msg.Role,
                    ["content"] = parts,
                });
            }
            else
            {
                msgArray.Add((JsonNode)new JsonObject
                {
                    ["role"] = msg.Role,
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
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["parameters"] = ParseSchemaOrDefault(tool.ParametersJsonSchema),
                    },
                });
            }

            root["tools"] = toolsArr;
            if (includeToolChoice)
            {
                root["tool_choice"] = request.ToolChoice == AiToolChoiceMode.None ? "none" : "auto";
            }
        }

        return root.ToJsonString();
    }

    private string BuildResponsesPayload(AiChatRequest request, bool includeTools = true, bool includeToolChoice = true)
    {
        var hasImages = request.Messages.Any(m => m.Attachments is { Count: > 0 } atts && atts.Any(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)));
        var hasTools = includeTools && request.Tools is { Count: > 0 };
        var hasToolMessages = request.Messages.Any(m =>
            m.ToolCalls is { Count: > 0 } ||
            string.Equals(m.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase));

        var responsesEffort = ResolveOpenAiResponsesEffort(request);

        if (!hasImages && !hasTools && !hasToolMessages)
        {
            var input = request.Messages
                .Select(m => new OpenAiMessageDto { Role = m.Role, Content = m.Content })
                .ToList();

            var dto = new OpenAiResponsesRequestDto
            {
                Model = request.Model,
                Instructions = string.IsNullOrWhiteSpace(request.SystemPrompt) ? null : request.SystemPrompt.Trim(),
                Input = input,
                Stream = true,
                Temperature = SupportsTemperature(request) ? Math.Clamp(request.Temperature!.Value, 0.0, 2.0) : null,
                MaxOutputTokens = request.MaxOutputTokens is > 0 ? request.MaxOutputTokens : null,
                Reasoning = responsesEffort is not null ? new OpenAiResponsesReasoningDto { Effort = responsesEffort } : null,
            };

            return JsonSerializer.Serialize(dto, ProviderJsonContext.Default.OpenAiResponsesRequestDto);
        }

        var root = new JsonObject
        {
            ["model"] = request.Model,
            ["stream"] = true,
        };
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["instructions"] = request.SystemPrompt.Trim();
        }

        if (SupportsTemperature(request))
        {
            root["temperature"] = Math.Clamp(request.Temperature!.Value, 0.0, 2.0);
        }

        if (request.MaxOutputTokens is > 0)
        {
            root["max_output_tokens"] = request.MaxOutputTokens.Value;
        }

        if (responsesEffort is not null)
        {
            root["reasoning"] = new JsonObject { ["effort"] = responsesEffort };
        }

        var inputArr = new JsonArray();
        foreach (var msg in request.Messages)
        {
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase))
            {
                inputArr.Add((JsonNode)new JsonObject
                {
                    ["type"] = "function_call_output",
                    ["call_id"] = msg.ToolCallId ?? string.Empty,
                    ["output"] = msg.Content,
                });
                continue;
            }

            if (string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.OrdinalIgnoreCase) &&
                msg.ToolCalls is { Count: > 0 })
            {
                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    inputArr.Add((JsonNode)new JsonObject
                    {
                        ["role"] = "assistant",
                        ["content"] = msg.Content,
                    });
                }

                foreach (var tc in msg.ToolCalls)
                {
                    inputArr.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "function_call",
                        ["call_id"] = tc.CallId,
                        ["name"] = tc.Name,
                        ["arguments"] = string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson,
                    });
                }

                continue;
            }

            var imageAttachments = msg.Attachments?.Where(a => a.IsImage && !string.IsNullOrEmpty(a.Base64Data)).ToList();
            if (imageAttachments is { Count: > 0 })
            {
                var contentParts = new JsonArray();
                if (!string.IsNullOrEmpty(msg.Content))
                {
                    contentParts.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "input_text",
                        ["text"] = msg.Content,
                    });
                }

                foreach (var img in imageAttachments)
                {
                    var mime = string.IsNullOrWhiteSpace(img.MimeType) ? "image/png" : img.MimeType.Trim();
                    contentParts.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "input_image",
                        ["image_url"] = $"data:{mime};base64,{img.Base64Data}",
                    });
                }

                inputArr.Add((JsonNode)new JsonObject
                {
                    ["role"] = msg.Role,
                    ["content"] = contentParts,
                });
            }
            else
            {
                inputArr.Add((JsonNode)new JsonObject
                {
                    ["role"] = msg.Role,
                    ["content"] = msg.Content,
                });
            }
        }

        root["input"] = inputArr;
        if (hasTools)
        {
            var toolsArr = new JsonArray();
            foreach (var tool in request.Tools!)
            {
                toolsArr.Add((JsonNode)new JsonObject
                {
                    ["type"] = "function",
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = ParseSchemaOrDefault(tool.ParametersJsonSchema),
                });
            }

            root["tools"] = toolsArr;
            if (includeToolChoice && request.ToolChoice == AiToolChoiceMode.None)
            {
                root["tool_choice"] = "none";
            }
        }

        return root.ToJsonString();
    }

    private static IEnumerable<AiStreamChunk> ParseChatCompletionsEvent(
        string json,
        SortedDictionary<int, ToolCallAccumulator> pendingToolCalls)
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
                var errMsg = errObj.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()
                    : CoreStrings.StreamResponseErrorFallback;
                throw new AiProviderException(CoreStrings.ProviderApiReturnedError(SanitizeErrorText(errMsg ?? string.Empty)));
            }

            if (TryExtractUsageChunk(root, out var usageChunk))
            {
                yield return usageChunk;
            }

            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            {
                yield break;
            }

            var first = choices[0];
            JsonElement container;
            if (first.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
            {
                container = delta;
            }
            else if (first.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
            {
                container = message;
            }
            else
            {
                yield break;
            }

            if (TryGetNonEmptyString(container, "reasoning_content", out var reasoningContent) ||
                TryGetNonEmptyString(container, "reasoning", out reasoningContent) ||
                TryGetNonEmptyString(container, "thinking", out reasoningContent))
            {
                yield return new AiStreamChunk(AiChunkKind.Reasoning, reasoningContent);
            }

            foreach (var contentText in ExtractContentTexts(container))
            {
                yield return new AiStreamChunk(AiChunkKind.Content, contentText);
            }

            if (container.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
            {
                foreach (var tc in toolCalls.EnumerateArray())
                {
                    if (tc.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var idx = tc.TryGetProperty("index", out var idxProp) && idxProp.TryGetInt32(out var parsedIdx)
                        ? parsedIdx
                        : pendingToolCalls.Count;
                    if (!pendingToolCalls.TryGetValue(idx, out var acc))
                    {
                        acc = new ToolCallAccumulator();
                        pendingToolCalls[idx] = acc;
                    }

                    if (TryGetNonEmptyString(tc, "id", out var idStr))
                    {
                        acc.CallId = idStr;
                    }

                    if (tc.TryGetProperty("function", out var fn) && fn.ValueKind == JsonValueKind.Object)
                    {
                        if (TryGetNonEmptyString(fn, "name", out var fnName))
                        {
                            acc.Name = fnName;
                        }

                        if (fn.TryGetProperty("arguments", out var fnArgs) && fnArgs.ValueKind == JsonValueKind.String)
                        {
                            var frag = fnArgs.GetString();
                            if (!string.IsNullOrEmpty(frag))
                            {
                                acc.Arguments.Append(frag);
                            }
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<AiStreamChunk> ParseNonStreamingJsonBody(string json)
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
                throw new AiProviderException(CoreStrings.ProviderApiReturnedError(detail));
            }

            if (TryExtractUsageChunk(root, out var nonStreamUsage))
            {
                yield return nonStreamUsage;
            }

            // OpenAI standard Chat Completions non-streaming JSON
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object)
                {
                    if (TryGetNonEmptyString(msg, "reasoning_content", out var reasoning) ||
                        TryGetNonEmptyString(msg, "reasoning", out reasoning))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Reasoning, reasoning);
                    }

                    foreach (var text in ExtractContentTexts(msg))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Content, text);
                    }

                    if (msg.TryGetProperty("tool_calls", out var nonStreamTools) && nonStreamTools.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var tc in nonStreamTools.EnumerateArray())
                        {
                            if (tc.ValueKind != JsonValueKind.Object ||
                                !tc.TryGetProperty("function", out var fn) ||
                                fn.ValueKind != JsonValueKind.Object ||
                                !TryGetNonEmptyString(fn, "name", out var fnName))
                            {
                                continue;
                            }

                            var callId = TryGetNonEmptyString(tc, "id", out var idVal) ? idVal : $"call_{Guid.NewGuid():N}";
                            var argsJson = fn.TryGetProperty("arguments", out var aProp) && aProp.ValueKind == JsonValueKind.String
                                ? (aProp.GetString() ?? "{}")
                                : "{}";
                            yield return new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: callId, ToolName: fnName, ToolArgumentsJson: argsJson);
                        }
                    }
                }
            }

            // OpenAI Responses API non-streaming JSON
            if (TryGetNonEmptyString(root, "output_text", out var outputText))
            {
                yield return new AiStreamChunk(AiChunkKind.Content, outputText);
            }

            // Anthropic-style non-streaming JSON fallback
            if (root.TryGetProperty("content", out var contentArr) && contentArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in contentArr.EnumerateArray())
                {
                    if (block.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (TryGetNonEmptyString(block, "thinking", out var thinkingText))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Reasoning, thinkingText);
                    }
                    else if (TryGetNonEmptyString(block, "text", out var blockText))
                    {
                        yield return new AiStreamChunk(AiChunkKind.Content, blockText);
                    }
                }
            }
        }
    }

    private static IEnumerable<string> ExtractContentTexts(JsonElement container)
    {
        if (!container.TryGetProperty("content", out var contentProp))
        {
            yield break;
        }

        if (contentProp.ValueKind == JsonValueKind.String)
        {
            var s = contentProp.GetString();
            if (!string.IsNullOrEmpty(s))
            {
                yield return s;
            }
        }
        else if (contentProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in contentProp.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object && TryGetNonEmptyString(part, "text", out var partText))
                {
                    yield return partText;
                }
            }
        }
    }

    private static IEnumerable<AiStreamChunk> ParseResponsesEvent(
        string? eventType,
        string json,
        Dictionary<string, ToolCallAccumulator> pendingToolCalls,
        List<string> order)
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

            if (string.Equals(type, "response.output_text.delta", StringComparison.Ordinal) &&
                TryGetNonEmptyString(root, "delta", out var textDelta))
            {
                yield return new AiStreamChunk(AiChunkKind.Content, textDelta);
            }
            else if ((string.Equals(type, "response.reasoning_summary_text.delta", StringComparison.Ordinal) ||
                      string.Equals(type, "response.reasoning.delta", StringComparison.Ordinal)) &&
                     TryGetNonEmptyString(root, "delta", out var reasoningDelta))
            {
                yield return new AiStreamChunk(AiChunkKind.Reasoning, reasoningDelta);
            }
            else if (string.Equals(type, "response.output_item.added", StringComparison.Ordinal) &&
                     root.TryGetProperty("item", out var itemObj) &&
                     itemObj.ValueKind == JsonValueKind.Object &&
                     TryGetNonEmptyString(itemObj, "type", out var itemType) &&
                     string.Equals(itemType, "function_call", StringComparison.Ordinal))
            {
                var key = TryGetNonEmptyString(itemObj, "id", out var itemId) ? itemId : $"resp_{order.Count}";
                var acc = new ToolCallAccumulator
                {
                    CallId = TryGetNonEmptyString(itemObj, "call_id", out var cid) ? cid : key,
                    Name = TryGetNonEmptyString(itemObj, "name", out var fnName) ? fnName : string.Empty,
                };
                if (TryGetNonEmptyString(itemObj, "arguments", out var initArgs))
                {
                    acc.Arguments.Append(initArgs);
                }

                if (!pendingToolCalls.ContainsKey(key))
                {
                    order.Add(key);
                }

                pendingToolCalls[key] = acc;
            }
            else if (string.Equals(type, "response.function_call_arguments.delta", StringComparison.Ordinal) &&
                     TryGetNonEmptyString(root, "delta", out var argDelta))
            {
                var key = TryGetNonEmptyString(root, "item_id", out var itemId) ? itemId : (order.Count > 0 ? order[^1] : "default");
                if (!pendingToolCalls.TryGetValue(key, out var acc))
                {
                    acc = new ToolCallAccumulator { CallId = key };
                    pendingToolCalls[key] = acc;
                    order.Add(key);
                }

                acc.Arguments.Append(argDelta);
            }
            else if (string.Equals(type, "response.function_call_arguments.done", StringComparison.Ordinal) &&
                     TryGetNonEmptyString(root, "arguments", out var fullArgs))
            {
                var key = TryGetNonEmptyString(root, "item_id", out var itemId) ? itemId : (order.Count > 0 ? order[^1] : "default");
                if (pendingToolCalls.TryGetValue(key, out var acc) && acc.Arguments.Length == 0)
                {
                    acc.Arguments.Append(fullArgs);
                }
            }
            else if (string.Equals(type, "response.completed", StringComparison.Ordinal) &&
                     root.TryGetProperty("response", out var respObj) &&
                     respObj.ValueKind == JsonValueKind.Object &&
                     TryExtractUsageChunk(respObj, out var respUsage))
            {
                yield return respUsage;
            }
            else if (string.Equals(type, "error", StringComparison.Ordinal) ||
                     string.Equals(type, "response.failed", StringComparison.Ordinal))
            {
                var msg = ExtractServerErrorMessage(json);
                throw new AiProviderException(CoreStrings.ProviderResponsesApiError(msg));
            }
        }
    }

    private static bool TryExtractUsageChunk(JsonElement root, out AiStreamChunk chunk)
    {
        chunk = default;
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var input = TryGetPositiveInt(usage, "prompt_tokens") ?? TryGetPositiveInt(usage, "input_tokens") ?? 0;
        var output = TryGetPositiveInt(usage, "completion_tokens") ?? TryGetPositiveInt(usage, "output_tokens") ?? 0;
        var cached = 0;

        if (usage.TryGetProperty("prompt_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            cached = TryGetPositiveInt(details, "cached_tokens") ?? 0;
        }
        else if (usage.TryGetProperty("input_tokens_details", out var inDetails) && inDetails.ValueKind == JsonValueKind.Object)
        {
            cached = TryGetPositiveInt(inDetails, "cached_tokens") ?? 0;
        }
        else
        {
            cached = TryGetPositiveInt(usage, "prompt_cache_hit_tokens") ?? 0;
        }

        if (input <= 0 && output <= 0)
        {
            return false;
        }

        chunk = new AiStreamChunk(AiChunkKind.Usage, string.Empty, input, output, cached);
        return true;
    }

    private static bool TryGetNonEmptyString(JsonElement element, string propertyName, out string value)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var s = prop.GetString();
            if (!string.IsNullOrEmpty(s))
            {
                value = s;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    internal static bool IsUnsupportedToolChoiceError(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
        {
            return false;
        }

        return errorBody.Contains("tool_choice", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsUnsupportedReasoningContentError(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
        {
            return false;
        }

        return errorBody.Contains("reasoning_content", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsUnsupportedToolsError(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
        {
            return false;
        }

        return errorBody.Contains("tool", StringComparison.OrdinalIgnoreCase) ||
               errorBody.Contains("function", StringComparison.OrdinalIgnoreCase);
    }

    internal static JsonNode ParseSchemaOrDefault(string? schemaJson)
    {
        if (!string.IsNullOrWhiteSpace(schemaJson))
        {
            try
            {
                var parsed = JsonNode.Parse(schemaJson);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
            }
        }

        return new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
    }

    private static void ResolveOpenAiChatReasoningFields(
        AiChatRequest request,
        out string? wireEffort,
        out string? wireThinkingType)
    {
        wireEffort = null;
        wireThinkingType = null;

        if (!request.IsReasoningEffortExplicit)
        {
            return;
        }

        var level = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(request.ReasoningEffort);
        if (level is null)
        {
            return;
        }

        switch (request.ReasoningStrategy)
        {
            case ReasoningMappingStrategy.OpenAiEffort:
                wireEffort = level == "off" ? "none" : level;
                break;

            case ReasoningMappingStrategy.DeepSeekThinking:
                if (level == "off")
                {
                    wireThinkingType = "disabled";
                }
                else
                {
                    wireThinkingType = "enabled";
                    wireEffort = level switch
                    {
                        "minimal" or "low" => "low",
                        "max" => "max",
                        _ => "high",
                    };
                }

                break;

            case ReasoningMappingStrategy.ZhipuThinking:
                if (level == "off")
                {
                    wireThinkingType = "disabled";
                }
                else
                {
                    wireThinkingType = "enabled";
                    var lowerModel = request.Model.Trim().ToLowerInvariant();
                    var supportsEffortParam = lowerModel.StartsWith("glm-5.2", StringComparison.Ordinal) ||
                                              lowerModel.StartsWith("glm-5.3", StringComparison.Ordinal) ||
                                              lowerModel.StartsWith("glm-5.4", StringComparison.Ordinal) ||
                                              level is "low" or "max";
                    if (supportsEffortParam)
                    {
                        wireEffort = level switch
                        {
                            "minimal" or "low" => "low",
                            "xhigh" or "max" => "max",
                            _ => "high",
                        };
                    }
                }

                break;
        }
    }

    private static string? ResolveOpenAiResponsesEffort(AiChatRequest request)
    {
        if (!request.IsReasoningEffortExplicit)
        {
            return null;
        }

        var level = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(request.ReasoningEffort);
        if (level is null)
        {
            return null;
        }

        return request.ReasoningStrategy switch
        {
            ReasoningMappingStrategy.OpenAiEffort => level == "off" ? "none" : level,
            ReasoningMappingStrategy.DeepSeekThinking => level switch
            {
                "off" => "none",
                "minimal" or "low" => "low",
                "max" => "max",
                _ => "high",
            },
            _ => null,
        };
    }

    private sealed class ToolCallAccumulator
    {
        public string CallId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public System.Text.StringBuilder Arguments { get; } = new();

        public AiStreamChunk ToChunk() => new(
            AiChunkKind.ToolCall,
            string.Empty,
            ToolCallId: string.IsNullOrWhiteSpace(CallId) ? $"call_{Guid.NewGuid():N}" : CallId,
            ToolName: Name,
            ToolArgumentsJson: Arguments.Length > 0 ? Arguments.ToString() : "{}");
    }
}
