using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Pages;
using ExtensionQuickAsk.Services;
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
            return;
        }

        // Strip common quick trigger prefixes like "ai " or "? " for cleaner prompts
        var actualPrompt = trimmed;
        if (actualPrompt.StartsWith("ai ", System.StringComparison.OrdinalIgnoreCase))
        {
            actualPrompt = actualPrompt[3..].Trim();
        }
        else if (actualPrompt.StartsWith("ask ", System.StringComparison.OrdinalIgnoreCase))
        {
            actualPrompt = actualPrompt[4..].Trim();
        }

        if (string.IsNullOrWhiteSpace(actualPrompt))
        {
            actualPrompt = trimmed;
        }

        var global = _services.SettingsManager.GetSnapshot();
        var cfg = _services.Repository.GetProviderConfig(global.DefaultProviderId);
        var providerShort = AiProviderMetadata.GetShortTagName(cfg.ProviderId);

        Title = $"向 AI 提问：{IconCatalog.FormatShortTitle(actualPrompt, 32)}";
        Subtitle = $"使用 {providerShort} · {cfg.DefaultModel} 立即流式回答（回车进入对话，支持后台生成）";
        Icon = IconCatalog.GetProviderIcon(cfg.ProviderId);
        Command = ChatSessionPage.CreateForFallbackPrompt(_services, actualPrompt);
    }
}
