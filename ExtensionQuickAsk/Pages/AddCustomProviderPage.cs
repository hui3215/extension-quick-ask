using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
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
        Name = UiStrings.ProvAddCustomTitle;
        Title = UiStrings.AddCustomPageTitle;
        Icon = IconCatalog.NewSession;
        PlaceholderText = UiStrings.AddCustomPagePlaceholder;
        ShowDetails = true;
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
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
                Section = preset.RequiresApiKey ? UiStrings.AddCustomSectionCloud : UiStrings.AddCustomSectionLocal,
                Title = preset.DisplayName,
                Subtitle = preset.Subtitle,
                Icon = presetIcon,
                Tags = [protocolTag, aliasTag],
                Details = new Details
                {
                    Title = preset.DisplayName,
                    HeroImage = presetIcon,
                    Body = UiStrings.AddCustomDetailsBody(protocolDisplay, preset.BaseUrl, preset.DefaultModel, preset.Alias),
                    Size = ContentSize.Small,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = UiStrings.AddCustomMetaFormatAlias,
                            Data = new DetailsTags { Tags = [protocolTag, aliasTag] },
                        },
                        new DetailsElement
                        {
                            Key = UiStrings.AddCustomMetaKeyReq,
                            Data = new DetailsLink { Text = preset.RequiresApiKey ? UiStrings.AddCustomRequiresKey : UiStrings.AddCustomNoKeyLocal },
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
