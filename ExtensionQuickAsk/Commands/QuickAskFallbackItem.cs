using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Commands;

internal sealed partial class QuickAskFallbackItem : FallbackCommandItem
{
    private readonly AppServices _services;

    public QuickAskFallbackItem(AppServices services)
        : base("向 AI 快速提问", "com.quickask.aichat.fallback.ask")
    {
        _services = services;
        Title = string.Empty;
        Subtitle = "输入任意问题一键发起 AI 对话";
        Icon = IconCatalog.QuickAsk;
    }

    public override void UpdateQuery(string query)
    {
        var trimmed = query?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            Title = string.Empty;
            Subtitle = string.Empty;
            Command = new NoOpCommand();
            MoreCommands = [];
            return;
        }

        var templates = _services.Repository.GetAllPromptTemplates();
        var providers = _services.Repository.GetAllProviderConfigs();
        var parsed = QuickPromptParser.Parse(trimmed, templates, providers);
        var actualPrompt = string.IsNullOrWhiteSpace(parsed.CleanPrompt) && !parsed.ForceAttachClipboard
            ? trimmed
            : parsed.CleanPrompt;

        var global = _services.SettingsManager.GetSnapshot();
        var providerId = parsed.ProviderIdOverride ?? global.DefaultProviderId;
        var cfg = _services.Repository.GetProviderConfig(providerId);
        var model = !string.IsNullOrWhiteSpace(parsed.ModelIdOverride) ? parsed.ModelIdOverride : cfg.DefaultModel;
        var providerShort = cfg.GetShortDisplayTag();

        var titlePrefix = !string.IsNullOrWhiteSpace(parsed.PresetTitle)
            ? $"[{parsed.PresetTitle}] "
            : parsed.ForceAttachClipboard
                ? "[剪贴板] "
                : string.Empty;
        var displayPrompt = string.IsNullOrWhiteSpace(actualPrompt) ? "分析当前剪贴板内容" : actualPrompt;

        Title = $"向 AI 提问：{titlePrefix}{IconCatalog.FormatShortTitle(displayPrompt, 30)}";
        Subtitle = $"{providerShort} · {model} · Enter 立即回答 · Ctrl+Enter 附带剪贴板";
        Icon = IconCatalog.GetProviderIcon(cfg.ProviderId);

        // CreateForDeferredPrompt subscribes to ZERO events until actually opened (GetContent),
        // eliminating per-keystroke event leaks and registering into PageRegistry upon launch.
        Command = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: actualPrompt,
                ProviderId: cfg.ProviderId,
                Model: model,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: parsed.ForceAttachClipboard));

        var more = new List<IContextItem>();
        if (!parsed.ForceAttachClipboard)
        {
            var clipPage = ChatSessionPage.CreateForDeferredPrompt(
                _services,
                new DeferredPromptRequest(
                    Prompt: actualPrompt,
                    ProviderId: cfg.ProviderId,
                    Model: model,
                    SystemPrompt: parsed.SystemPromptOverride,
                    AttachClipboard: true));

            more.Add(new CommandContextItem(clipPage)
            {
                Title = "结合剪贴板内容提问",
                Subtitle = "自动附带当前剪贴板文本或截图一起发送",
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });
        }

        more.Add(new CommandContextItem(new SwitchModelPage(_services, sessionId: null))
        {
            Title = "快速切换默认 AI 模型",
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        MoreCommands = [.. more];
    }
}
