using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Settings;

internal sealed class GlobalSettingsManager : JsonSettingsManager
{
    private const string SettingsNamespace = "quickask";

    private readonly Lock _providerChoicesLock = new();
    private readonly ChoiceSetSetting _defaultProvider;
    private readonly TextSetting _defaultSystemPrompt;
    private readonly TextSetting _temperature;
    private readonly TextSetting _timeoutSeconds;
    private readonly TextSetting _httpProxy;
    private readonly TextSetting _maxContextTurns;
    private readonly TextSetting _maxRenderedTurns;
    private readonly TextSetting _streamThrottleMs;
    private readonly ChoiceSetSetting _notificationMode;
    private readonly ToggleSetting _silentDesktopNotifications;
    private readonly ToggleSetting _hideAfterCopy;
    private readonly ToggleSetting _collapseReasoningWhenDone;
    private readonly ToggleSetting _autoScrollDuringStreaming;
    private readonly ChoiceSetSetting _mermaidRenderMode;
    private readonly ToggleSetting _allowRemoteImageLoading;
    private readonly ToggleSetting _enableLongTermMemory;
    private readonly TextSetting _memoryMaxInjectItems;
    private readonly TextSetting _memoryMaxInjectChars;
    private readonly ToggleSetting _enableTodoReminders;
    private readonly ToggleSetting _enableTodoToolsInChat;
    private readonly ToggleSetting _enableWebSearchToolsInChat;
    private readonly ChoiceSetSetting _webSearchEngine;
    private readonly TextSetting _webSearchMaxResults;
    private readonly ToggleSetting _showEstimatedCostInTokenStats;

    public GlobalSettingsManager()
    {
        FilePath = Path.Combine(Utilities.BaseSettingsPath("ExtensionQuickAsk"), "settings.json");

        var (persistedDefaultProvider, legacyNotificationsDisabled) = PeekPersistedSettings(FilePath);
        var initialProviderChoices = BuildBuiltInProviderChoices();
        if (!string.IsNullOrWhiteSpace(persistedDefaultProvider) &&
            !initialProviderChoices.Any(c => string.Equals(c.Value, persistedDefaultProvider, StringComparison.OrdinalIgnoreCase)))
        {
            initialProviderChoices.Add(new ChoiceSetSetting.Choice(
                FormatFallbackProviderLabel(persistedDefaultProvider),
                persistedDefaultProvider));
        }

        _defaultProvider = new ChoiceSetSetting(
            Namespaced("defaultProvider"),
            "默认 AI 服务商",
            "快速提问和新建会话默认使用的平台（支持内置与已启用的自定义服务商；API Key 请在「模型与 API 配置」中安全配置）",
            initialProviderChoices)
        {
            Value = !string.IsNullOrWhiteSpace(persistedDefaultProvider)
                ? persistedDefaultProvider
                : AiProviderMetadata.OpenAiId,
        };

        _defaultSystemPrompt = new TextSetting(
            Namespaced("defaultSystemPrompt"),
            "默认 System Prompt",
            "新会话未单独指定系统提示词时自动使用",
            GlobalChatSettings.Default.DefaultSystemPrompt)
        {
            Multiline = true,
            Placeholder = "输入全局系统提示词…",
        };

        _temperature = new TextSetting(
            Namespaced("temperature"),
            "默认 Temperature (0.0 ~ 2.0)",
            "控制回复随机性，值越低越确定、越高越发散（默认 0.7）",
            "0.7")
        {
            Placeholder = "0.7",
        };

        _timeoutSeconds = new TextSetting(
            Namespaced("timeoutSeconds"),
            "请求超时时间（秒）",
            "单次对话流式请求的超时上限（10 ~ 600 秒，默认 120）",
            "120")
        {
            Placeholder = "120",
        };

        _httpProxy = new TextSetting(
            Namespaced("httpProxy"),
            "HTTP 代理地址（可选）",
            "如需通过代理访问海外 AI 服务，填写例如 http://127.0.0.1:7890；留空则使用系统网络",
            string.Empty)
        {
            Placeholder = "http://127.0.0.1:7890",
        };

        _maxContextTurns = new TextSetting(
            Namespaced("maxContextTurns"),
            "上下文携带最大轮数",
            "发送给模型时仅携带最近 K 轮有效对话，控制 Token 消耗（默认 10 轮）",
            "10")
        {
            Placeholder = "10",
        };

        _maxRenderedTurns = new TextSetting(
            Namespaced("maxRenderedTurns"),
            "对话页默认渲染最近轮数",
            "打开长会话时仅渲染最近 N 轮 Markdown 保证毫秒级响应，更多历史通过分页查看（默认 8 轮）",
            "8")
        {
            Placeholder = "8",
        };

        _streamThrottleMs = new TextSetting(
            Namespaced("streamThrottleMs"),
            "流式刷新节流间隔（毫秒）",
            "合并高频 SSE Token 刷新以防止界面抖动（推荐 80 ~ 150，默认 100）",
            "100")
        {
            Placeholder = "100",
        };

        // Single source of truth for desktop notification policy (eliminates conflict with legacy boolean toggle)
        _notificationMode = new ChoiceSetSetting(
            Namespaced("notificationMode"),
            "后台桌面通知策略",
            "关闭命令面板后，控制后台任务完成或异常时是否弹出 Windows 桌面通知（选择静音即关闭所有后台通知）",
            [
                new ChoiceSetSetting.Choice("完成与异常均通知", "all"),
                new ChoiceSetSetting.Choice("仅请求异常时通知", "errorsOnly"),
                new ChoiceSetSetting.Choice("静音/关闭所有后台通知", "muted"),
            ])
        {
            Value = "all",
        };

        _silentDesktopNotifications = new ToggleSetting(
            Namespaced("silentDesktopNotifications"),
            "桌面通知静音弹出",
            "仅显示视觉通知卡片，不播放 Windows 提示音",
            false);

        _hideAfterCopy = new ToggleSetting(
            Namespaced("hideAfterCopy"),
            "复制回复/代码块后自动隐藏面板",
            "按 Ctrl+Shift+C / Ctrl+Shift+K 复制后自动隐藏面板回到原窗口，同时保留当前会话现场",
            true);

        _collapseReasoningWhenDone = new ToggleSetting(
            Namespaced("collapseReasoningWhenDone"),
            "推理模型回复完成后自动折叠思考链",
            "正文开始输出或完成后自动将思考过程折叠为单行摘要，按 Ctrl+Shift+T 可随时展开/收起",
            true);

        _autoScrollDuringStreaming = new ToggleSetting(
            Namespaced("autoScrollDuringStreaming"),
            "流式回复时自动滚动到底部",
            "AI 流式输出时自动跟随最新内容；若手动向上滚动阅读前文则自动暂停跟随，滚回底部或发起新追问后恢复",
            true);

        _mermaidRenderMode = new ChoiceSetSetting(
            Namespaced("mermaidRenderMode"),
            "Mermaid 图表渲染隐私策略",
            "默认仅使用本地离线 WebView2 渲染，绝不将图表源码发送到任何第三方公网服务器",
            [
                new ChoiceSetSetting.Choice("仅本地离线渲染（推荐 · 零外发）", "localOnly"),
                new ChoiceSetSetting.Choice("本地优先，失败时允许在线回退", "localWithOnlineFallback"),
                new ChoiceSetSetting.Choice("仅在线渲染（kroki.io / mermaid.ink）", "onlineOnly"),
                new ChoiceSetSetting.Choice("关闭图表渲染（仅保留源码块）", "off"),
            ])
        {
            Value = "localOnly",
        };

        _allowRemoteImageLoading = new ToggleSetting(
            Namespaced("allowRemoteImageLoading"),
            "允许自动加载 AI 输出中的远程图片",
            "开启后自动拉取并本地缓存 Markdown 中的 http(s):// 图片；关闭后不再向第三方图片服务器发起外网请求",
            true);

        _enableLongTermMemory = new ToggleSetting(
            Namespaced("enableLongTermMemory"),
            "启用 AI 长期记忆（Memory）",
            "在对话中自动召回常驻与相关的本地长期记忆并按预算注入上下文（零额外网络请求）",
            true);

        _memoryMaxInjectItems = new TextSetting(
            Namespaced("memoryMaxInjectItems"),
            "单次对话最大注入记忆条数",
            "控制每次请求最多注入的长期记忆条目数（1 ~ 30，默认 8）",
            "8")
        {
            Placeholder = "8",
        };

        _memoryMaxInjectChars = new TextSetting(
            Namespaced("memoryMaxInjectChars"),
            "单次对话最大注入记忆字符数",
            "控制每次注入记忆的字符预算上限，防止挤占上下文窗口（200 ~ 6000，默认 1200）",
            "1200")
        {
            Placeholder = "1200",
        };

        _enableTodoReminders = new ToggleSetting(
            Namespaced("enableTodoReminders"),
            "启用待办事项（Todo）到期桌面提醒",
            "后台每分钟扫描设定了提醒时间的未完成待办，到期时弹出 Windows 原生通知（遵守静音策略）",
            true);

        _enableTodoToolsInChat = new ToggleSetting(
            Namespaced("enableTodoToolsInChat"),
            "在 AI 对话中启用 Todo 工具调用（Function Calling）",
            "全局允许 AI 调用本地待办工具（单个工具的独立开关与默认参数可在「模型与 API 配置 → AI 工具管理」中细调）",
            true);

        _enableWebSearchToolsInChat = new ToggleSetting(
            Namespaced("enableWebSearchToolsInChat"),
            "在 AI 对话中启用联网搜索工具（web_search / fetch_webpage）",
            "全局允许 AI 联网检索并精读网页正文（单个工具开关、搜索引擎与抓取参数可在「模型与 API 配置 → AI 工具管理」中细调）",
            true);

        _webSearchEngine = new ChoiceSetSetting(
            Namespaced("webSearchEngine"),
            "默认联网搜索引擎",
            "默认免 Key 开箱即用；Tavily / Brave / Serper / 博查 / SearXNG 请在「模型与 API 配置 → 联网搜索引擎配置」中安全设置密钥或地址",
            [
                new ChoiceSetSetting.Choice("自动（免 Key · Bing RSS 优先，DuckDuckGo 回退）", WebSearchEngineIds.Auto),
                new ChoiceSetSetting.Choice("Bing RSS（免 Key）", WebSearchEngineIds.Bing),
                new ChoiceSetSetting.Choice("DuckDuckGo HTML（免 Key）", WebSearchEngineIds.DuckDuckGo),
                new ChoiceSetSetting.Choice("Tavily Search API（需配 Key）", WebSearchEngineIds.Tavily),
                new ChoiceSetSetting.Choice("Brave Search API（需配 Key）", WebSearchEngineIds.Brave),
                new ChoiceSetSetting.Choice("Serper / Google Search API（需配 Key）", WebSearchEngineIds.Serper),
                new ChoiceSetSetting.Choice("博查 Bocha AI Search（中文友好 · 需配 Key）", WebSearchEngineIds.Bocha),
                new ChoiceSetSetting.Choice("自建 SearXNG 实例（需配 URL）", WebSearchEngineIds.SearXng),
            ])
        {
            Value = WebSearchEngineIds.Auto,
        };

        _webSearchMaxResults = new TextSetting(
            Namespaced("webSearchMaxResults"),
            "单次联网搜索默认返回条数",
            "控制 web_search 工具默认返回给模型的搜索结果数量（1 ~ 10，默认 5）",
            "5")
        {
            Placeholder = "5",
        };

        _showEstimatedCostInTokenStats = new ToggleSetting(
            Namespaced("showEstimatedCostInTokenStats"),
            "在 Token 统计页显示参考费用估算",
            "基于本地模型单价表在统计看板与报告中展示参考 USD 费用（本地纯计算，不产生外部请求）",
            true);

        Settings.Add(_defaultProvider);
        Settings.Add(_defaultSystemPrompt);
        Settings.Add(_temperature);
        Settings.Add(_timeoutSeconds);
        Settings.Add(_httpProxy);
        Settings.Add(_maxContextTurns);
        Settings.Add(_maxRenderedTurns);
        Settings.Add(_streamThrottleMs);
        Settings.Add(_notificationMode);
        Settings.Add(_silentDesktopNotifications);
        Settings.Add(_hideAfterCopy);
        Settings.Add(_collapseReasoningWhenDone);
        Settings.Add(_autoScrollDuringStreaming);
        Settings.Add(_mermaidRenderMode);
        Settings.Add(_allowRemoteImageLoading);
        Settings.Add(_enableLongTermMemory);
        Settings.Add(_memoryMaxInjectItems);
        Settings.Add(_memoryMaxInjectChars);
        Settings.Add(_enableTodoReminders);
        Settings.Add(_enableTodoToolsInChat);
        Settings.Add(_enableWebSearchToolsInChat);
        Settings.Add(_webSearchEngine);
        Settings.Add(_webSearchMaxResults);
        Settings.Add(_showEstimatedCostInTokenStats);

        LoadSettings();

        // Migrate legacy boolean disable flag into single-source three-state notification mode
        var migratedLegacyNotification = false;
        if (legacyNotificationsDisabled && !string.Equals(_notificationMode.Value, "muted", StringComparison.OrdinalIgnoreCase))
        {
            _notificationMode.Value = "muted";
            migratedLegacyNotification = true;
        }

        // Preserve any persisted custom default provider if LoadSettings left it empty
        if (string.IsNullOrWhiteSpace(_defaultProvider.Value) && !string.IsNullOrWhiteSpace(persistedDefaultProvider))
        {
            _defaultProvider.Value = persistedDefaultProvider;
        }

        if (migratedLegacyNotification)
        {
            SaveSettings();
        }

        Settings.SettingsChanged += (_, _) =>
        {
            SaveSettings();
            Changed?.Invoke();
        };
    }

    public event Action? Changed;

    public void SyncAvailableProviders(IReadOnlyList<ProviderConfig>? providers)
    {
        if (providers is null || providers.Count == 0)
        {
            return;
        }

        lock (_providerChoicesLock)
        {
            var currentValue = _defaultProvider.Value?.Trim();
            var nextChoices = new List<ChoiceSetSetting.Choice>(providers.Count + 1);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Built-in providers first in stable canonical order
            foreach (var builtIn in AiProviderMetadata.AllProviders)
            {
                var id = builtIn.ToProviderId();
                var match = providers.FirstOrDefault(p => string.Equals(p.ProviderId, id, StringComparison.OrdinalIgnoreCase));
                var label = !string.IsNullOrWhiteSpace(match?.DisplayName)
                    ? match.DisplayName.Trim()
                    : AiProviderMetadata.GetDefaultDisplayName(builtIn);
                if (seen.Add(id))
                {
                    nextChoices.Add(new ChoiceSetSetting.Choice(label, id));
                }
            }

            // 2. Enabled custom providers
            foreach (var custom in providers
                .Where(static p => p.IsCustom && p.Enabled && !string.IsNullOrWhiteSpace(p.ProviderId))
                .OrderBy(static p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static p => p.ProviderId, StringComparer.OrdinalIgnoreCase))
            {
                var id = custom.ProviderId.Trim();
                if (!seen.Add(id))
                {
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(custom.DisplayName)
                    ? FormatFallbackProviderLabel(id)
                    : $"{custom.DisplayName.Trim()}（自定义）";
                nextChoices.Add(new ChoiceSetSetting.Choice(label, id));
            }

            // 3. Always retain the currently selected provider ID so user selection is never overwritten
            if (!string.IsNullOrWhiteSpace(currentValue) && seen.Add(currentValue))
            {
                var disabledMatch = providers.FirstOrDefault(p => string.Equals(p.ProviderId, currentValue, StringComparison.OrdinalIgnoreCase));
                var label = !string.IsNullOrWhiteSpace(disabledMatch?.DisplayName)
                    ? $"{disabledMatch.DisplayName.Trim()}（当前已选）"
                    : FormatFallbackProviderLabel(currentValue);
                nextChoices.Add(new ChoiceSetSetting.Choice(label, currentValue));
            }

            if (!AreChoicesEqual(_defaultProvider.Choices, nextChoices))
            {
                _defaultProvider.Choices = nextChoices;
            }

            if (!string.IsNullOrWhiteSpace(currentValue) &&
                !string.Equals(_defaultProvider.Value, currentValue, StringComparison.Ordinal))
            {
                _defaultProvider.Value = currentValue;
            }
        }
    }

    public void SetDefaultProvider(string providerId, string? displayName = null)
    {
        var normalized = NormalizeProviderId(providerId);
        lock (_providerChoicesLock)
        {
            if (!_defaultProvider.Choices.Any(c => string.Equals(c.Value, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                var updated = new List<ChoiceSetSetting.Choice>(_defaultProvider.Choices)
                {
                    new(
                        string.IsNullOrWhiteSpace(displayName)
                            ? FormatFallbackProviderLabel(normalized)
                            : $"{displayName.Trim()}（自定义）",
                        normalized),
                };
                _defaultProvider.Choices = updated;
            }

            _defaultProvider.Value = normalized;
        }

        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchEngine(string engineId)
    {
        _webSearchEngine.Value = WebSearchEngineMetadata.NormalizeEngineId(engineId);
        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchMaxResults(int maxResults)
    {
        _webSearchMaxResults.Value = Math.Clamp(maxResults, 1, 10).ToString(CultureInfo.InvariantCulture);
        SaveSettings();
        Changed?.Invoke();
    }

    public void SetTodoToolsEnabled(bool enabled)
    {
        if (_enableTodoToolsInChat.Value == enabled)
        {
            return;
        }

        _enableTodoToolsInChat.Value = enabled;
        SaveSettings();
        Changed?.Invoke();
    }

    public void SetWebSearchToolsEnabled(bool enabled)
    {
        if (_enableWebSearchToolsInChat.Value == enabled)
        {
            return;
        }

        _enableWebSearchToolsInChat.Value = enabled;
        SaveSettings();
        Changed?.Invoke();
    }

    public GlobalChatSettings GetSnapshot()
    {
        var rawProvider = _defaultProvider.Value;
        var providerId = string.IsNullOrWhiteSpace(rawProvider)
            ? AiProviderMetadata.OpenAiId
            : NormalizeProviderId(rawProvider);

        var temperature = double.TryParse(_temperature.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedTemp)
            ? Math.Clamp(parsedTemp, 0.0, 2.0)
            : GlobalChatSettings.Default.Temperature;

        var timeout = int.TryParse(_timeoutSeconds.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTimeout)
            ? Math.Clamp(parsedTimeout, 10, 600)
            : GlobalChatSettings.Default.TimeoutSeconds;

        var maxContextTurns = int.TryParse(_maxContextTurns.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedContext)
            ? Math.Clamp(parsedContext, 1, 100)
            : GlobalChatSettings.Default.MaxContextTurns;

        var maxRenderedTurns = int.TryParse(_maxRenderedTurns.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRendered)
            ? Math.Clamp(parsedRendered, 1, 50)
            : GlobalChatSettings.Default.MaxRenderedTurns;

        var throttleMs = int.TryParse(_streamThrottleMs.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedThrottle)
            ? Math.Clamp(parsedThrottle, 50, 300)
            : GlobalChatSettings.Default.StreamThrottleMs;

        var notifMode = _notificationMode.Value switch
        {
            "errorsOnly" => DesktopNotificationMode.ErrorsOnly,
            "muted" => DesktopNotificationMode.Muted,
            _ => DesktopNotificationMode.All,
        };

        var mermaidMode = _mermaidRenderMode.Value switch
        {
            "off" => MermaidRenderMode.Off,
            "localWithOnlineFallback" => MermaidRenderMode.LocalWithOnlineFallback,
            "onlineOnly" => MermaidRenderMode.OnlineOnly,
            _ => MermaidRenderMode.LocalOnly,
        };

        var memoryMaxItems = int.TryParse(_memoryMaxInjectItems.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMemItems)
            ? Math.Clamp(parsedMemItems, 1, 30)
            : GlobalChatSettings.Default.MemoryMaxInjectItems;

        var memoryMaxChars = int.TryParse(_memoryMaxInjectChars.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMemChars)
            ? Math.Clamp(parsedMemChars, 200, 6000)
            : GlobalChatSettings.Default.MemoryMaxInjectChars;

        var webSearchMaxResults = int.TryParse(_webSearchMaxResults.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWebMax)
            ? Math.Clamp(parsedWebMax, 1, 10)
            : GlobalChatSettings.Default.WebSearchMaxResults;

        var webSearchEngine = WebSearchEngineMetadata.NormalizeEngineId(_webSearchEngine.Value);

        return new GlobalChatSettings
        {
            DefaultProviderId = providerId,
            DefaultSystemPrompt = _defaultSystemPrompt.Value ?? string.Empty,
            Temperature = temperature,
            TimeoutSeconds = timeout,
            HttpProxy = _httpProxy.Value?.Trim() ?? string.Empty,
            MaxContextTurns = maxContextTurns,
            MaxRenderedTurns = maxRenderedTurns,
            StreamThrottleMs = throttleMs,
            EnableDesktopNotifications = notifMode != DesktopNotificationMode.Muted,
            NotificationMode = notifMode,
            SilentDesktopNotifications = _silentDesktopNotifications.Value,
            HideAfterCopy = _hideAfterCopy.Value,
            CollapseReasoningWhenDone = _collapseReasoningWhenDone.Value,
            AutoScrollDuringStreaming = _autoScrollDuringStreaming.Value,
            MermaidRenderMode = mermaidMode,
            AllowRemoteImageLoading = _allowRemoteImageLoading.Value,
            EnableLongTermMemory = _enableLongTermMemory.Value,
            MemoryMaxInjectItems = memoryMaxItems,
            MemoryMaxInjectChars = memoryMaxChars,
            EnableTodoReminders = _enableTodoReminders.Value,
            EnableTodoToolsInChat = _enableTodoToolsInChat.Value,
            EnableWebSearchToolsInChat = _enableWebSearchToolsInChat.Value,
            WebSearchEngine = webSearchEngine,
            WebSearchMaxResults = webSearchMaxResults,
            ShowEstimatedCostInTokenStats = _showEstimatedCostInTokenStats.Value,
        };
    }

    private static List<ChoiceSetSetting.Choice> BuildBuiltInProviderChoices() =>
    [
        new ChoiceSetSetting.Choice("OpenAI / 兼容接口", AiProviderMetadata.OpenAiId),
        new ChoiceSetSetting.Choice("Anthropic (Claude)", AiProviderMetadata.AnthropicId),
        new ChoiceSetSetting.Choice("DeepSeek", AiProviderMetadata.DeepSeekId),
        new ChoiceSetSetting.Choice("Google Gemini", AiProviderMetadata.GeminiId),
        new ChoiceSetSetting.Choice("智谱 GLM (ZhipuAI)", AiProviderMetadata.ZhipuId),
    ];

    private static string NormalizeProviderId(string providerId)
    {
        var trimmed = providerId.Trim();
        return AiProviderMetadata.IsBuiltInProviderId(trimmed)
            ? trimmed.ToLowerInvariant()
            : trimmed;
    }

    private static string FormatFallbackProviderLabel(string providerId)
    {
        const string customPrefix = "custom.";
        if (providerId.StartsWith(customPrefix, StringComparison.OrdinalIgnoreCase) && providerId.Length > customPrefix.Length)
        {
            return $"{providerId[customPrefix.Length..]}（自定义）";
        }

        return $"{providerId}（自定义）";
    }

    private static bool AreChoicesEqual(
        List<ChoiceSetSetting.Choice>? current,
        List<ChoiceSetSetting.Choice> next)
    {
        if (current is null || current.Count != next.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(current[i].Title, next[i].Title, StringComparison.Ordinal) ||
                !string.Equals(current[i].Value, next[i].Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static (string? DefaultProviderId, bool LegacyNotificationsDisabled) PeekPersistedSettings(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return (null, false);
        }

        try
        {
            using var fs = File.OpenRead(filePath);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, false);
            }

            var defaultProvider = TryExtractStringSetting(root, Namespaced("defaultProvider"));
            var legacyBool = TryExtractBoolSetting(root, Namespaced("enableDesktopNotifications"));
            var notifMode = TryExtractStringSetting(root, Namespaced("notificationMode"));
            var legacyDisabled = legacyBool == false &&
                                 !string.Equals(notifMode, "muted", StringComparison.OrdinalIgnoreCase);

            return (
                string.IsNullOrWhiteSpace(defaultProvider) ? null : NormalizeProviderId(defaultProvider),
                legacyDisabled);
        }
        catch
        {
            return (null, false);
        }
    }

    private static string? TryExtractStringSetting(JsonElement root, string key)
    {
        if (TryLocateSettingElement(root, key, out var el) && el.ValueKind == JsonValueKind.String)
        {
            return el.GetString();
        }

        return null;
    }

    private static bool? TryExtractBoolSetting(JsonElement root, string key)
    {
        if (TryLocateSettingElement(root, key, out var el))
        {
            if (el.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (el.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return null;
    }

    private static bool TryLocateSettingElement(JsonElement root, string key, out JsonElement value)
    {
        // Format 1: Toolkit JsonSettingsManager stores { "properties": { "<key>": { "value": ... } } }
        if (root.TryGetProperty("properties", out var props) &&
            props.ValueKind == JsonValueKind.Object &&
            props.TryGetProperty(key, out var propEntry))
        {
            if (propEntry.ValueKind == JsonValueKind.Object && propEntry.TryGetProperty("value", out value))
            {
                return true;
            }

            value = propEntry;
            return true;
        }

        // Format 2: Flat dictionary { "<key>": ... }
        if (root.TryGetProperty(key, out var flat))
        {
            if (flat.ValueKind == JsonValueKind.Object && flat.TryGetProperty("value", out value))
            {
                return true;
            }

            value = flat;
            return true;
        }

        value = default;
        return false;
    }

    private static string Namespaced(string key) => $"{SettingsNamespace}.{key}";
}
