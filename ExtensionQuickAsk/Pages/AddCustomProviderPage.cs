using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class AddCustomProviderPage : ListPage
{
    private readonly AppServices _services;
    private readonly Action? _onAdded;

    public AddCustomProviderPage(AppServices services, Action? onAdded = null)
    {
        _services = services;
        _onAdded = onAdded;

        Id = "quickask.provider.addcustom";
        Name = "添加自定义服务商";
        Title = "添加自定义 AI 服务商";
        Icon = IconCatalog.NewSession;
        PlaceholderText = "选择预设模板（Ollama / OpenRouter / 硅基流动 / 火山方舟 / 自建网关）…";
        ShowDetails = true;
    }

    public override IListItem[] GetItems()
    {
        var existingIds = _services.Repository.GetAllProviderConfigs()
            .Select(c => c.ProviderId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var presets = _services.ModelCatalog.GetCustomPresets();
        var items = new List<IListItem>(presets.Count);
        foreach (var preset in presets)
        {
            var slug = GenerateUniqueSlug(preset.PresetId, existingIds);
            var draft = ProviderConfig.CreateFromCustomPreset(preset, slug);

            var protocolShort = ProviderProtocols.GetShortLabel(preset.Protocol);
            var protocolDisplay = ProviderProtocols.GetDisplayName(preset.Protocol);
            var protocolTag = new Tag(protocolShort)
            {
                Foreground = IconCatalog.StreamingColor,
                Background = IconCatalog.StreamingBackground,
            };
            var aliasTag = new Tag($"@{preset.Alias}")
            {
                Foreground = IconCatalog.PinnedColor,
                Background = IconCatalog.PinnedBackground,
            };

            var presetIcon = IconCatalog.GetPresetIcon(preset);
            var formPage = new ProviderConfigFormPage(_services, draft, isNewCustomProvider: true, onSaved: _onAdded);
            items.Add(new ListItem(formPage)
            {
                Section = preset.RequiresApiKey ? "云端兼容平台与自建网关" : "本地私有部署",
                Title = preset.DisplayName,
                Subtitle = preset.Subtitle,
                Icon = presetIcon,
                Tags = [protocolTag, aliasTag],
                Details = new Details
                {
                    Title = preset.DisplayName,
                    HeroImage = presetIcon,
                    Body = $"**默认 API 格式**：{protocolDisplay}（进入配置页后可自由切换）\n\n**默认地址**：`{preset.BaseUrl}`\n\n**默认模型**：`{preset.DefaultModel}`\n\n**快捷路由**：输入 `@{preset.Alias} 你的问题` 即可在极速提问台与主页直接调用该平台。",
                    Size = ContentSize.Small,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "API 格式与别名",
                            Data = new DetailsTags { Tags = [protocolTag, aliasTag] },
                        },
                        new DetailsElement
                        {
                            Key = "密钥要求",
                            Data = new DetailsLink { Text = preset.RequiresApiKey ? "需要 API Key" : "本地免 API Key" },
                        },
                    ],
                },
            });
        }

        return [.. items];
    }

    private static string GenerateUniqueSlug(string baseSlug, HashSet<string> existingIds)
    {
        if (!existingIds.Contains($"custom.{baseSlug}"))
        {
            return baseSlug;
        }

        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{baseSlug}-{i}";
            if (!existingIds.Contains($"custom.{candidate}"))
            {
                return candidate;
            }
        }

        return $"{baseSlug}-{Guid.NewGuid():N}"[..16];
    }
}
