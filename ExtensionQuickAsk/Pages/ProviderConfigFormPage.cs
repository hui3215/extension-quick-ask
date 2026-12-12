using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ProviderConfigFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _providerId;
    private readonly ProviderConfig? _newDraft;
    private readonly Action? _onSaved;
    private readonly MarkdownContent _statusBanner;
    private ProviderConfigForm _form;
    private bool _isSavedOnce;

    public ProviderConfigFormPage(AppServices services, string providerId, Action? onSaved = null)
        : this(services, services.Repository.GetProviderConfig(providerId), isNewCustomProvider: false, onSaved)
    {
    }

    public ProviderConfigFormPage(AppServices services, ProviderConfig initialConfig, bool isNewCustomProvider, Action? onSaved = null)
    {
        _services = services;
        _providerId = initialConfig.ProviderId;
        _newDraft = isNewCustomProvider ? initialConfig : null;
        _isSavedOnce = !isNewCustomProvider;
        _onSaved = onSaved;

        Id = $"quickask.provider.config.{_providerId}";
        Name = isNewCustomProvider ? $"添加 {initialConfig.DisplayName}" : $"配置 {initialConfig.DisplayName}";
        Title = isNewCustomProvider ? $"新增服务商 · {initialConfig.DisplayName}" : $"配置 · {initialConfig.DisplayName}";
        Icon = IconCatalog.GetProviderIcon(_providerId);

        _statusBanner = new MarkdownContent(BuildStatusMarkdown(initialConfig, null, isNewCustomProvider));
        _form = new ProviderConfigForm(_services, initialConfig, isNewCustomProvider, OnStatusUpdated, RebuildForm);
        Commands = BuildCommands(initialConfig, isNewCustomProvider);
    }

    public override IContent[] GetContent() => [_statusBanner, _form];

    private IContextItem[] BuildCommands(ProviderConfig cfg, bool isUnsavedCustom)
    {
        var list = new List<IContextItem>();
        if (!isUnsavedCustom)
        {
            list.Add(new CommandContextItem(new ProviderModelsPage(_services, _providerId, () => RebuildForm(null)))
            {
                Title = "管理模型列表（自动获取 / 能力标签 / 开关）",
                Subtitle = "查看与管理上下文窗口、视觉能力、单模型测试与启用开关",
                Icon = IconCatalog.ModelList,
                RequestedShortcut = KeyboardShortcuts.SwitchModel,
            });
        }

        if (cfg.IsCustom && !isUnsavedCustom)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(null)
            {
                Name = "删除自定义服务商",
                Icon = IconCatalog.Delete,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = $"确认删除自定义服务商「{cfg.DisplayName}」？",
                    Description = "删除后将移除该服务商配置与密钥，已有历史会话记录不受影响。",
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() =>
                    {
                        _services.Repository.DeleteCustomProvider(_providerId);
                        _onSaved?.Invoke();
                    })
                    {
                        Name = "确认删除",
                        Result = CommandResult.ShowToast(new ToastArgs
                        {
                            Message = $"已删除自定义服务商「{cfg.DisplayName}」",
                            Result = CommandResult.GoBack(),
                        }),
                    },
                }),
            })
            {
                Title = "删除此自定义服务商",
                Icon = IconCatalog.Delete,
                IsCritical = true,
                RequestedShortcut = KeyboardShortcuts.DeleteSession,
            });
        }

        return [.. list];
    }

    private void OnStatusUpdated(string markdownMessage, bool isLoading)
    {
        IsLoading = isLoading;
        _statusBanner.Body = markdownMessage;
    }

    private void RebuildForm(string? feedbackMarkdown)
    {
        _isSavedOnce = true;
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        Title = $"配置 · {cfg.DisplayName}";
        _statusBanner.Body = BuildStatusMarkdown(cfg, feedbackMarkdown, isUnsavedCustom: false);
        _form = new ProviderConfigForm(_services, cfg, isNewCustomProvider: false, OnStatusUpdated, RebuildForm);
        Commands = BuildCommands(cfg, isUnsavedCustom: false);
        _onSaved?.Invoke();
        RaiseItemsChanged();
    }

    private static string BuildStatusMarkdown(ProviderConfig cfg, string? feedback, bool isUnsavedCustom)
    {
        var keyInfo = cfg.HasApiKey
            ? $"已通过 Windows DPAPI 安全加密保存（`{cfg.ApiKeyHint ?? "••••"}`）"
            : "尚未保存 API Key（本地 Ollama 等免密钥接口可留空）";
        var aliasInfo = string.IsNullOrWhiteSpace(cfg.Alias) ? string.Empty : $" · 快捷别名：`@{cfg.Alias}`";
        var hint = isUnsavedCustom
            ? "保存后即可在极速提问台、模型列表与 `@别名` 中直接使用"
            : "按 `Ctrl+M` 管理并自动拉取模型列表";

        var baseText = $"### {cfg.DisplayName}\n\n- **密钥状态**：{keyInfo}\n- **默认模型**：`{cfg.DefaultModel}` · 协议：`{cfg.Protocol}`{aliasInfo}\n- {hint}";
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            baseText += $"\n\n{feedback}";
        }

        return baseText;
    }

    private sealed partial class ProviderConfigForm : FormContent
    {
        private readonly AppServices _services;
        private readonly ProviderConfig _initialConfig;
        private readonly bool _isNewCustom;
        private readonly Action<string, bool> _onStatusUpdated;
        private readonly Action<string?> _onRebuildForm;

        public ProviderConfigForm(
            AppServices services,
            ProviderConfig initialConfig,
            bool isNewCustomProvider,
            Action<string, bool> onStatusUpdated,
            Action<string?> onRebuildForm)
        {
            _services = services;
            _initialConfig = initialConfig;
            _isNewCustom = isNewCustomProvider;
            _onStatusUpdated = onStatusUpdated;
            _onRebuildForm = onRebuildForm;

            var cfg = initialConfig;
            var keyPlaceholder = cfg.HasApiKey
                ? $"已加密保存 ({cfg.ApiKeyHint ?? "••••"})，留空保持不变；输入新密钥将覆盖"
                : "请输入 API Key（DPAPI 加密存储；本地 Ollama 可留空）";

            var presetsText = string.Join("\n", cfg.PresetModels);
            var headersText = FormatHeadersText(cfg.CustomHeaders);

            var customMetaFields = cfg.IsCustom
                ? $$"""
                        {
                            "type": "Input.Text",
                            "id": "displayName",
                            "label": "服务商显示名称",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.DisplayName)}}",
                            "isRequired": true,
                            "errorMessage": "显示名称不能为空"
                        },
                        {
                            "type": "Input.ChoiceSet",
                            "id": "protocol",
                            "label": "兼容协议类型",
                            "style": "compact",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(ProviderProtocols.Normalize(cfg.Protocol, cfg.ProviderId))}}",
                            "choices": [
                                { "title": "OpenAI 兼容 (/chat/completions · /responses)", "value": "openai" },
                                { "title": "Anthropic 兼容 (/v1/messages)", "value": "anthropic" },
                                { "title": "Gemini 兼容 (:streamGenerateContent)", "value": "gemini" }
                            ]
                        },
                  """
                : string.Empty;

            var clearKeyAction = !isNewCustomProvider && cfg.HasApiKey
                ? """
                        ,
                        {
                            "type": "Action.Submit",
                            "title": "清除已保存密钥",
                            "style": "destructive",
                            "data": { "action": "clearKey" }
                        }
                  """
                : string.Empty;

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Toggle",
                            "id": "enabled",
                            "title": "启用此 AI 服务商",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(cfg.Enabled ? "true" : "false")}}"
                        },
                        {{customMetaFields}}
                        {
                            "type": "Input.Text",
                            "id": "apiKey",
                            "label": "API Key（DPAPI 加密保存，绝不明文回显）",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(keyPlaceholder)}}",
                            "style": "password"
                        },
                        {
                            "type": "Input.Text",
                            "id": "baseUrl",
                            "label": "Base URL",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.BaseUrl)}}",
                            "isRequired": true,
                            "errorMessage": "Base URL 不能为空"
                        },
                        {
                            "type": "Input.Text",
                            "id": "defaultModel",
                            "label": "默认模型名",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.DefaultModel)}}",
                            "isRequired": true,
                            "errorMessage": "默认模型名不能为空"
                        },
                        {
                            "type": "Input.Text",
                            "id": "alias",
                            "label": "快捷 @别名（可选，例如 ollama / or / sf，输入 @别名 即可直达）",
                            "placeholder": "留空仅使用默认名称",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(cfg.Alias)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "presetModels",
                            "label": "常用模型预设列表（每行一个或用英文逗号分隔）",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(presetsText)}}"
                        },
                        {
                            "type": "Input.Text",
                            "id": "customHeaders",
                            "label": "自定义 HTTP Headers（可选，每行一条 Key: Value）",
                            "placeholder": "例如：\nHTTP-Referer: https://example.com\nX-Title: QuickAsk",
                            "isMultiline": true,
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(headersText)}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{(isNewCustomProvider ? "保存并添加服务商" : "保存配置")}}",
                            "style": "positive",
                            "data": { "action": "save" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "测试 API 连通性",
                            "data": { "action": "test" }
                        }{{clearKeyAction}}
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

            var formObj = JsonNode.Parse(inputs)?.AsObject();
            var existing = _isNewCustom
                ? _initialConfig
                : _services.Repository.GetProviderConfig(_initialConfig.ProviderId);

            if (string.Equals(action, "clearKey", StringComparison.OrdinalIgnoreCase))
            {
                existing.EncryptedApiKey = null;
                existing.ApiKeyHint = null;
                _services.Repository.SaveProviderConfig(existing);
                _onRebuildForm("> [已清除] 本地保存的加密 API Key 已移除。");
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已清除 {existing.DisplayName} 的 API Key",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var updated = BuildUpdatedConfig(existing, formObj, out var enteredPlaintextKey);

            if (string.Equals(action, "save", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(enteredPlaintextKey))
                {
                    updated.EncryptedApiKey = _services.SecretProtector.Protect(enteredPlaintextKey);
                    updated.ApiKeyHint = _services.SecretProtector.CreateDisplayHint(enteredPlaintextKey);
                }

                _services.Repository.SaveProviderConfig(updated);
                _onRebuildForm("> [已保存] 配置已安全保存（API Key 已通过 DPAPI 加密持久化）。");
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"{updated.DisplayName} 配置已保存",
                    Result = _isNewCustom ? CommandResult.GoBack() : CommandResult.KeepOpen(),
                });
            }

            if (string.Equals(action, "test", StringComparison.OrdinalIgnoreCase))
            {
                var keyToTest = !string.IsNullOrWhiteSpace(enteredPlaintextKey)
                    ? enteredPlaintextKey!
                    : _services.SecretProtector.Unprotect(existing.EncryptedApiKey ?? string.Empty);

                _onStatusUpdated($"> 正在测试 **{updated.DisplayName}** (`{updated.DefaultModel}`) 连通性，请稍候…", true);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var provider = _services.ProviderFactory.GetProvider(updated);
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                        var result = await provider.TestConnectionAsync(
                            updated,
                            keyToTest,
                            _services.SettingsManager.GetSnapshot(),
                            cts.Token).ConfigureAwait(false);

                        var feedback = result.Success
                            ? $"> **[连通性测试通过]** {result.Message}"
                            : $"> **[连通性测试失败]** {result.Message}";
                        _onStatusUpdated($"### {updated.DisplayName}\n\n{feedback}", false);
                    }
                    catch (Exception ex)
                    {
                        _onStatusUpdated($"### {updated.DisplayName}\n\n> **[连通性测试异常]** {ex.Message}", false);
                    }
                });

                return CommandResult.KeepOpen();
            }

            return CommandResult.KeepOpen();
        }

        private static ProviderConfig BuildUpdatedConfig(ProviderConfig existing, JsonObject? formObj, out string? enteredPlaintextKey)
        {
            enteredPlaintextKey = formObj?["apiKey"]?.ToString()?.Trim();
            var enabled = !string.Equals(formObj?["enabled"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
            var displayName = formObj?["displayName"]?.ToString()?.Trim();
            var protocol = formObj?["protocol"]?.ToString()?.Trim();
            var alias = formObj?["alias"]?.ToString()?.Trim().TrimStart('@');
            var baseUrl = formObj?["baseUrl"]?.ToString()?.Trim();
            var defaultModel = formObj?["defaultModel"]?.ToString()?.Trim();
            var rawPresets = formObj?["presetModels"]?.ToString() ?? string.Empty;
            var rawHeaders = formObj?["customHeaders"]?.ToString() ?? string.Empty;

            var presets = rawPresets
                .Split(['\r', '\n', ',', '，'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var finalDefaultModel = string.IsNullOrWhiteSpace(defaultModel) ? existing.DefaultModel : defaultModel;
            if (!presets.Contains(finalDefaultModel, StringComparer.OrdinalIgnoreCase))
            {
                presets.Insert(0, finalDefaultModel);
            }

            var existingById = existing.GetEffectiveModels()
                .ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
            var updatedModels = presets.Select(id =>
                existingById.TryGetValue(id, out var found) ? found : AiModelInfo.InferMetadata(id)).ToList();

            return new ProviderConfig
            {
                ProviderId = existing.ProviderId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? existing.DisplayName : displayName,
                Enabled = enabled,
                Protocol = ProviderProtocols.Normalize(protocol ?? existing.Protocol, existing.ProviderId),
                Alias = string.IsNullOrWhiteSpace(alias) ? null : alias.ToLowerInvariant(),
                CustomHeaders = ParseHeadersText(rawHeaders),
                IsCustom = existing.IsCustom,
                BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? existing.BaseUrl : baseUrl,
                DefaultModel = finalDefaultModel,
                PresetModels = presets,
                Models = updatedModels,
                EncryptedApiKey = existing.EncryptedApiKey,
                ApiKeyHint = existing.ApiKeyHint,
                UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
        }

        private static string FormatHeadersText(Dictionary<string, string>? headers)
        {
            if (headers is null || headers.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            foreach (var (k, v) in headers)
            {
                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                sb.Append(k).Append(": ").Append(v);
            }

            return sb.ToString();
        }

        private static Dictionary<string, string> ParseHeadersText(string raw)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return dict;
            }

            foreach (var line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var idx = line.IndexOf(':', StringComparison.Ordinal);
                if (idx <= 0 || idx + 1 >= line.Length)
                {
                    continue;
                }

                var key = line[..idx].Trim();
                var val = line[(idx + 1)..].Trim();
                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
                {
                    dict[key] = val;
                }
            }

            return dict;
        }
    }
}
