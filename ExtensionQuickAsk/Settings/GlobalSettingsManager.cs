using System;
using System.Globalization;
using System.IO;
using ExtensionQuickAsk.Core.Models;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Settings;

internal sealed class GlobalSettingsManager : JsonSettingsManager
{
    private const string SettingsNamespace = "quickask";

    private readonly ChoiceSetSetting _defaultProvider;
    private readonly TextSetting _defaultSystemPrompt;
    private readonly TextSetting _temperature;
    private readonly TextSetting _timeoutSeconds;
    private readonly TextSetting _httpProxy;
    private readonly TextSetting _maxContextTurns;
    private readonly TextSetting _maxRenderedTurns;
    private readonly TextSetting _streamThrottleMs;
    private readonly ToggleSetting _enableDesktopNotifications;
    private readonly ChoiceSetSetting _notificationMode;
    private readonly ToggleSetting _silentDesktopNotifications;
    private readonly ToggleSetting _hideAfterCopy;
    private readonly ToggleSetting _collapseReasoningWhenDone;
    private readonly ChoiceSetSetting _mermaidRenderMode;

    public GlobalSettingsManager()
    {
        FilePath = Path.Combine(Utilities.BaseSettingsPath("ExtensionQuickAsk"), "settings.json");

        _defaultProvider = new ChoiceSetSetting(
            Namespaced("defaultProvider"),
            "默认 AI 服务商",
            "快速提问和新建会话默认使用的平台（各平台的 API Key 请在「模型与 API 配置」中安全配置）",
            [
                new ChoiceSetSetting.Choice("OpenAI / 兼容接口", AiProviderMetadata.OpenAiId),
                new ChoiceSetSetting.Choice("Anthropic (Claude)", AiProviderMetadata.AnthropicId),
                new ChoiceSetSetting.Choice("DeepSeek", AiProviderMetadata.DeepSeekId),
                new ChoiceSetSetting.Choice("Google Gemini", AiProviderMetadata.GeminiId),
                new ChoiceSetSetting.Choice("智谱 GLM (ZhipuAI)", AiProviderMetadata.ZhipuId),
            ])
        {
            Value = AiProviderMetadata.OpenAiId,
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

        _enableDesktopNotifications = new ToggleSetting(
            Namespaced("enableDesktopNotifications"),
            "后台任务完成/异常桌面通知",
            "关闭命令面板后，后台生成完成或出错时弹出 Windows 桌面通知提醒",
            true);

        _notificationMode = new ChoiceSetSetting(
            Namespaced("notificationMode"),
            "桌面通知触发策略",
            "控制后台任务在何种状态下发送 Windows 桌面通知",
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

        Settings.Add(_defaultProvider);
        Settings.Add(_defaultSystemPrompt);
        Settings.Add(_temperature);
        Settings.Add(_timeoutSeconds);
        Settings.Add(_httpProxy);
        Settings.Add(_maxContextTurns);
        Settings.Add(_maxRenderedTurns);
        Settings.Add(_streamThrottleMs);
        Settings.Add(_enableDesktopNotifications);
        Settings.Add(_notificationMode);
        Settings.Add(_silentDesktopNotifications);
        Settings.Add(_hideAfterCopy);
        Settings.Add(_collapseReasoningWhenDone);
        Settings.Add(_mermaidRenderMode);

        LoadSettings();
        Settings.SettingsChanged += (_, _) =>
        {
            SaveSettings();
            Changed?.Invoke();
        };
    }

    public event Action? Changed;

    public void SetDefaultProvider(string providerId)
    {
        var normalized = AiProviderMetadata.IsBuiltInProviderId(providerId)
            ? providerId.Trim().ToLowerInvariant()
            : providerId.Trim();
        _defaultProvider.Value = normalized;
        SaveSettings();
        Changed?.Invoke();
    }

    public GlobalChatSettings GetSnapshot()
    {
        var providerId = string.IsNullOrWhiteSpace(_defaultProvider.Value)
            ? AiProviderMetadata.OpenAiId
            : (AiProviderMetadata.IsBuiltInProviderId(_defaultProvider.Value)
                ? _defaultProvider.Value.Trim().ToLowerInvariant()
                : _defaultProvider.Value.Trim());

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
            _ => _enableDesktopNotifications.Value ? DesktopNotificationMode.All : DesktopNotificationMode.Muted,
        };

        var mermaidMode = _mermaidRenderMode.Value switch
        {
            "off" => MermaidRenderMode.Off,
            "localWithOnlineFallback" => MermaidRenderMode.LocalWithOnlineFallback,
            "onlineOnly" => MermaidRenderMode.OnlineOnly,
            _ => MermaidRenderMode.LocalOnly,
        };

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
            EnableDesktopNotifications = _enableDesktopNotifications.Value && notifMode != DesktopNotificationMode.Muted,
            NotificationMode = notifMode,
            SilentDesktopNotifications = _silentDesktopNotifications.Value,
            HideAfterCopy = _hideAfterCopy.Value,
            CollapseReasoningWhenDone = _collapseReasoningWhenDone.Value,
            MermaidRenderMode = mermaidMode,
        };
    }

    private static string Namespaced(string key) => $"{SettingsNamespace}.{key}";
}
