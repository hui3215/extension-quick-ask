using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class WebSearchConfigFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _engineId;
    private readonly Action? _onSaved;
    private readonly MarkdownContent _statusBanner;
    private WebSearchConfigForm _form;

    public WebSearchConfigFormPage(AppServices services, string engineId, Action? onSaved = null)
    {
        _services = services;
        _engineId = WebSearchEngineMetadata.NormalizeEngineId(engineId);
        _onSaved = onSaved;

        var desc = WebSearchEngineMetadata.GetDescriptor(_engineId);
        var cfg = _services.Repository.GetWebSearchEngineConfig(_engineId);
        var isDefault = IsCurrentlyDefault();

        Id = $"quickask.websearch.config.{_engineId}";
        Name = $"配置 {desc.ShortName}";
        Title = $"搜索引擎配置 · {desc.ShortName}";
        Icon = IconCatalog.GetWebSearchEngineIcon(_engineId);
        AccentColor = IconCatalog.WebSearchAccent;

        _statusBanner = new MarkdownContent(BuildStatusMarkdown(desc, cfg, isDefault, feedback: null));
        _form = new WebSearchConfigForm(_services, desc, cfg, OnStatusUpdated, RebuildForm);
    }

    public override IContent[] GetContent() => [_statusBanner, _form];

    private bool IsCurrentlyDefault() =>
        string.Equals(
            WebSearchEngineMetadata.NormalizeEngineId(_services.SettingsManager.GetSnapshot().WebSearchEngine),
            _engineId,
            StringComparison.OrdinalIgnoreCase);

    private void OnStatusUpdated(string markdownMessage, bool isLoading)
    {
        IsLoading = isLoading;
        _statusBanner.Body = markdownMessage;
    }

    private void RebuildForm(string? feedbackMarkdown)
    {
        var desc = WebSearchEngineMetadata.GetDescriptor(_engineId);
        var cfg = _services.Repository.GetWebSearchEngineConfig(_engineId);
        _statusBanner.Body = BuildStatusMarkdown(desc, cfg, IsCurrentlyDefault(), feedbackMarkdown);
        _form = new WebSearchConfigForm(_services, desc, cfg, OnStatusUpdated, RebuildForm);
        _onSaved?.Invoke();
        RaiseItemsChanged();
    }

    private static string BuildStatusMarkdown(
        WebSearchEngineDescriptor desc,
        WebSearchEngineConfig cfg,
        bool isDefault,
        string? feedback)
    {
        var defaultBadge = isDefault ? "（**当前默认引擎**）" : string.Empty;
        var keyInfo = desc.IsFreeZeroKey
            ? "免 Key（无需配置密钥，开箱即用）"
            : cfg.HasApiKey
                ? $"已通过 Windows DPAPI 安全加密保存（`{cfg.ApiKeyHint ?? "••••"}`）"
                : desc.RequiresApiKey
                    ? "尚未保存 API Key"
                    : "未配置（该引擎密钥为可选项）";

        var endpoint = !string.IsNullOrWhiteSpace(cfg.BaseUrl) ? cfg.BaseUrl : desc.DefaultBaseUrl;
        var endpointLine = string.IsNullOrWhiteSpace(endpoint)
            ? string.Empty
            : $"\n- **请求端点**：`{endpoint}`";

        var text = $"### {desc.DisplayName} {defaultBadge}\n\n{desc.Description}\n\n- **密钥状态**：{keyInfo}{endpointLine}";
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            text += $"\n\n{feedback}";
        }

        return text;
    }

    private sealed partial class WebSearchConfigForm : FormContent
    {
        private readonly AppServices _services;
        private readonly WebSearchEngineDescriptor _descriptor;
        private readonly WebSearchEngineConfig _initialConfig;
        private readonly Action<string, bool> _onStatusUpdated;
        private readonly Action<string?> _onRebuildForm;

        public WebSearchConfigForm(
            AppServices services,
            WebSearchEngineDescriptor descriptor,
            WebSearchEngineConfig initialConfig,
            Action<string, bool> onStatusUpdated,
            Action<string?> onRebuildForm)
        {
            _services = services;
            _descriptor = descriptor;
            _initialConfig = initialConfig;
            _onStatusUpdated = onStatusUpdated;
            _onRebuildForm = onRebuildForm;

            var showApiKeyField = !descriptor.IsFreeZeroKey;
            var showBaseUrlField = !string.Equals(descriptor.EngineId, WebSearchEngineIds.Auto, StringComparison.Ordinal);

            var bodyParts = new System.Collections.Generic.List<string>();

            if (showApiKeyField)
            {
                var keyLabel = descriptor.RequiresApiKey
                    ? "API Key（DPAPI 加密保存，绝不明文回显）"
                    : "可选 Bearer Token / API Key（如实例开启鉴权时填写，DPAPI 加密保存）";
                var keyPlaceholder = initialConfig.HasApiKey
                    ? $"已加密保存 ({initialConfig.ApiKeyHint ?? "••••"})，留空保持不变；输入新密钥将覆盖"
                    : (descriptor.RequiresApiKey ? $"请输入 {descriptor.ShortName} API Key" : "如实例无需鉴权请留空");

                bodyParts.Add($$"""
                        {
                            "type": "Input.Text",
                            "id": "apiKey",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(keyLabel)}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(keyPlaceholder)}}",
                            "style": "password"
                        }
                    """);
            }

            if (showBaseUrlField)
            {
                var effectiveUrl = !string.IsNullOrWhiteSpace(initialConfig.BaseUrl)
                    ? initialConfig.BaseUrl
                    : descriptor.DefaultBaseUrl;
                var urlLabel = descriptor.RequiresBaseUrl
                    ? "SearXNG 实例地址（必填，例如 http://127.0.0.1:8080）"
                    : "端点地址（可选自定义代理/镜像地址，留空恢复官方默认）";
                var requiredJson = descriptor.RequiresBaseUrl
                    ? """
                            "isRequired": true,
                            "errorMessage": "实例地址不能为空",
                      """
                    : string.Empty;

                bodyParts.Add($$"""
                        {
                            "type": "Input.Text",
                            "id": "baseUrl",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString(urlLabel)}}",
                            {{requiredJson}}
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(descriptor.DefaultBaseUrl)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(effectiveUrl)}}"
                        }
                    """);
            }

            if (bodyParts.Count == 0)
            {
                bodyParts.Add("""
                        {
                            "type": "TextBlock",
                            "text": "自动模式无需额外配置：默认优先查询 Bing RSS，若网络异常或无命中自动回退至 DuckDuckGo HTML，并自动遵守全局 HTTP 代理设置。",
                            "wrap": true
                        }
                    """);
            }

            var actions = new System.Collections.Generic.List<string>();
            if (showApiKeyField || showBaseUrlField)
            {
                actions.Add("""
                        {
                            "type": "Action.Submit",
                            "title": "保存配置",
                            "style": "positive",
                            "data": { "action": "save" }
                        }
                    """);
                actions.Add("""
                        {
                            "type": "Action.Submit",
                            "title": "保存并设为默认引擎",
                            "data": { "action": "saveAndDefault" }
                        }
                    """);
            }
            else
            {
                actions.Add("""
                        {
                            "type": "Action.Submit",
                            "title": "设为默认搜索引擎",
                            "style": "positive",
                            "data": { "action": "setDefault" }
                        }
                    """);
            }

            actions.Add("""
                    {
                        "type": "Action.Submit",
                        "title": "测试搜索连通性",
                        "data": { "action": "test" }
                    }
                """);

            if (showApiKeyField && initialConfig.HasApiKey)
            {
                actions.Add("""
                        {
                            "type": "Action.Submit",
                            "title": "清除已保存密钥",
                            "style": "destructive",
                            "data": { "action": "clearKey" }
                        }
                    """);
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {{string.Join(",\n", bodyParts)}}
                    ],
                    "actions": [
                        {{string.Join(",\n", actions)}}
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var action = "save";
            try
            {
                var dataObj = JsonNode.Parse(data)?.AsObject();
                action = dataObj?["action"]?.ToString() ?? "save";
            }
            catch
            {
            }

            JsonObject? formObj = null;
            try
            {
                formObj = string.IsNullOrWhiteSpace(inputs) ? null : JsonNode.Parse(inputs)?.AsObject();
            }
            catch
            {
            }

            var existing = _services.Repository.GetWebSearchEngineConfig(_descriptor.EngineId);

            if (string.Equals(action, "clearKey", StringComparison.OrdinalIgnoreCase))
            {
                existing.EncryptedApiKey = null;
                existing.ApiKeyHint = null;
                _services.Repository.SaveWebSearchEngineConfig(existing);
                _onRebuildForm("> [已清除] 本地加密保存的搜索 API Key 已移除。");
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已清除 {_descriptor.ShortName} 的 API Key",
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "setDefault", StringComparison.OrdinalIgnoreCase))
            {
                _services.SettingsManager.SetWebSearchEngine(_descriptor.EngineId);
                _onRebuildForm($"> [已设为默认] 联网搜索现在默认使用 **{_descriptor.ShortName}**。");
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已将「{_descriptor.ShortName}」设为默认搜索引擎",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var enteredKey = formObj?["apiKey"]?.ToString()?.Trim();
            var enteredUrl = formObj?["baseUrl"]?.ToString()?.Trim();
            var effectiveUrl = string.IsNullOrWhiteSpace(enteredUrl)
                ? _descriptor.DefaultBaseUrl
                : enteredUrl;

            var updated = new WebSearchEngineConfig
            {
                EngineId = _descriptor.EngineId,
                BaseUrl = effectiveUrl,
                EncryptedApiKey = existing.EncryptedApiKey,
                ApiKeyHint = existing.ApiKeyHint,
                UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };

            if (string.Equals(action, "save", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(action, "saveAndDefault", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(enteredKey))
                {
                    updated.EncryptedApiKey = _services.SecretProtector.Protect(enteredKey);
                    updated.ApiKeyHint = _services.SecretProtector.CreateDisplayHint(enteredKey);
                }

                _services.Repository.SaveWebSearchEngineConfig(updated);
                var alsoDefault = string.Equals(action, "saveAndDefault", StringComparison.OrdinalIgnoreCase);
                if (alsoDefault)
                {
                    _services.SettingsManager.SetWebSearchEngine(_descriptor.EngineId);
                }

                var msg = alsoDefault
                    ? $"> [已保存并设为默认] **{_descriptor.ShortName}** 配置已安全保存并设为当前默认搜索引擎。"
                    : $"> [已保存] **{_descriptor.ShortName}** 配置已安全保存（API Key 已通过 DPAPI 加密持久化）。";
                _onRebuildForm(msg);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = alsoDefault
                        ? $"{_descriptor.ShortName} 已保存并设为默认搜索引擎"
                        : $"{_descriptor.ShortName} 配置已保存",
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "test", StringComparison.OrdinalIgnoreCase))
            {
                var keyToTest = !string.IsNullOrWhiteSpace(enteredKey)
                    ? enteredKey!
                    : (!string.IsNullOrWhiteSpace(existing.EncryptedApiKey)
                        ? _services.SecretProtector.Unprotect(existing.EncryptedApiKey)
                        : string.Empty);

                _onStatusUpdated($"> 正在测试 **{_descriptor.ShortName}** 联网搜索连通性，请稍候…", true);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                        var result = await _services.WebSearchService.TestEngineAsync(
                            updated,
                            keyToTest,
                            _services.SettingsManager.GetSnapshot(),
                            _services.Repository,
                            cts.Token).ConfigureAwait(false);

                        var feedback = result.Success
                            ? $"> **[搜索测试通过]** {result.Message}"
                            : $"> **[搜索测试失败]** {result.Message}";
                        _onStatusUpdated($"### {_descriptor.DisplayName}\n\n{feedback}", false);
                    }
                    catch (Exception ex)
                    {
                        _onStatusUpdated($"### {_descriptor.DisplayName}\n\n> **[搜索测试异常]** {ex.Message}", false);
                    }
                });

                return CommandResult.KeepOpen();
            }

            return CommandResult.KeepOpen();
        }
    }
}
