using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class SwitchModelPage : ListPage
{
    private readonly AppServices _services;
    private readonly string? _sessionId;
    private readonly string? _filterProviderId;
    private readonly Action? _onSwitched;

    public SwitchModelPage(
        AppServices services,
        string? sessionId = null,
        string? filterProviderId = null,
        Action? onSwitched = null)
    {
        _services = services;
        _sessionId = sessionId;
        _filterProviderId = filterProviderId;
        _onSwitched = onSwitched;

        Id = $"quickask.switchmodel.{sessionId ?? "global"}";
        Name = sessionId is null ? UiStrings.SwitchModelGlobalName : UiStrings.SwitchModelSessionName;
        Title = sessionId is null ? UiStrings.SwitchModelGlobalTitle : UiStrings.SwitchModelSessionTitle;
        Icon = IconCatalog.SwitchModel;
        PlaceholderText = UiStrings.SwitchModelPlaceholder;
    }

    internal void RefreshLocalizedChrome()
    {
        Name = _sessionId is null ? UiStrings.SwitchModelGlobalName : UiStrings.SwitchModelSessionName;
        Title = _sessionId is null ? UiStrings.SwitchModelGlobalTitle : UiStrings.SwitchModelSessionTitle;
        PlaceholderText = UiStrings.SwitchModelPlaceholder;
        RaiseItemsChanged();
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var configs = _services.Repository.GetAllProviderConfigs();
        var global = _services.SettingsManager.GetSnapshot();
        var session = _sessionId is not null ? _services.Repository.GetSession(_sessionId) : null;

        var items = new List<IListItem>();
        foreach (var cfg in configs)
        {
            if (!cfg.Enabled)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(_filterProviderId) &&
                !string.Equals(cfg.ProviderId, _filterProviderId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var enabledModels = cfg.GetResolvedEnabledModels(_services.ModelCatalog, global);
            foreach (var resolved in enabledModels)
            {
                var model = resolved.Id;
                var isCurrent = session is not null
                    ? string.Equals(session.ProviderId, cfg.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(session.Model, model, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(global.DefaultProviderId, cfg.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(cfg.DefaultModel, model, StringComparison.OrdinalIgnoreCase);

                // Fixed semantic order (max 4 pills): Context, Vision (never dropped), Reasoning, Status
                var tags = new List<ITag>(4)
                {
                    IconCatalog.CreateContextTag(resolved.ContextWindowTokens.Value, resolved.ContextWindowTokens.Source),
                };

                if (resolved.SupportsVision.Value)
                {
                    tags.Add(IconCatalog.CreateVisionTag(resolved.SupportsVision.Source));
                }

                if (resolved.SupportsReasoning.Value)
                {
                    tags.Add(IconCatalog.CreateReasoningTag(resolved.SupportsReasoning.Source));
                }

                if (tags.Count < 4)
                {
                    if (isCurrent)
                    {
                        tags.Add(new Tag(UiStrings.SwitchModelCurrentTag)
                        {
                            Foreground = IconCatalog.UnreadColor,
                            Background = IconCatalog.UnreadBackground,
                        });
                    }
                    else if (resolved.IsDeprecated)
                    {
                        tags.Add(IconCatalog.CreateDeprecatedTag(resolved.DeprecatedNote));
                    }
                    else if (!cfg.HasApiKey && !IsLocalEndpoint(cfg.BaseUrl))
                    {
                        tags.Add(new Tag(UiStrings.ProvTagMissingKey)
                        {
                            Foreground = IconCatalog.PausedColor,
                            Background = IconCatalog.PausedBackground,
                        });
                    }
                }

                var capturedProviderId = cfg.ProviderId;
                var capturedModel = model;
                var capturedDisplay = cfg.DisplayName;

                items.Add(new ListItem(new AnonymousCommand(() =>
                {
                    if (_sessionId is not null)
                    {
                        _services.TaskManager.SwitchSessionModel(_sessionId, capturedProviderId, capturedModel);
                    }
                    else
                    {
                        var latestCfg = _services.Repository.GetProviderConfig(capturedProviderId);
                        latestCfg.DefaultModel = capturedModel;
                        _services.Repository.SaveProviderConfig(latestCfg);
                        _services.InvalidateQuickAskMetadataCache();
                        _services.SettingsManager.SetDefaultProvider(capturedProviderId, capturedDisplay);
                    }

                    _onSwitched?.Invoke();
                })
                {
                    Name = UiStrings.SwitchModelSelectCmd,
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = _sessionId is not null
                            ? UiStrings.SwitchModelSessionToast(capturedDisplay, capturedModel)
                            : UiStrings.SwitchModelGlobalToast(capturedDisplay, capturedModel),
                        Result = CommandResult.GoBack(),
                    }),
                })
                {
                    Section = cfg.DisplayName,
                    Title = resolved.DisplayName.Value,
                    Subtitle = UiStrings.SwitchModelRowSubtitle(model, resolved.MaxOutputBadge, resolved.IsDeprecated),
                    Icon = IconCatalog.GetModelIcon(cfg, model),
                    Tags = [.. tags],
                });
            }
        }

        if (items.Count == 0)
        {
            items.Add(new ListItem(new ProviderConfigListPage(_services))
            {
                Title = UiStrings.SwitchModelEmptyTitle,
                Subtitle = UiStrings.SwitchModelEmptySubtitle,
                Icon = IconCatalog.ProviderConfig,
            });
        }

        return [.. items];
    }

    private static bool IsLocalEndpoint(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }
}
