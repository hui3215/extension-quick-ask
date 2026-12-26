using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Utilities;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ProviderConfigListPage : ListPage
{
    private readonly AppServices _services;

    public ProviderConfigListPage(AppServices services)
    {
        _services = services;
        Id = "quickask.page.providers";
        Name = UiStrings.ProvListName;
        Title = UiStrings.ProvListTitle;
        Icon = IconCatalog.ProviderConfig;
        PlaceholderText = UiStrings.ProvListPlaceholder;
        ShowDetails = true;
    }

    internal void RefreshLocalizedChrome()
    {
        Name = UiStrings.ProvListName;
        Title = UiStrings.ProvListTitle;
        PlaceholderText = UiStrings.ProvListPlaceholder;
        RaiseItemsChanged();
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var global = _services.SettingsManager.GetSnapshot();
        var configs = _services.Repository.GetAllProviderConfigs();
        var items = new List<IListItem>(configs.Count + 4);
        var addCustomPage = new AddCustomProviderPage(_services, () => RaiseItemsChanged());
        var templatesPage = new PromptTemplatesListPage(_services);
        var toolsListPage = new ToolsListPage(_services, () => RaiseItemsChanged());
        var (enabledToolsCount, totalToolsCount) = AiToolRegistry.CountEffectiveEnabled(
            _services.Repository.GetAllAiToolConfigs(),
            global);

        foreach (var cfg in configs)
        {
            var isDefault = string.Equals(cfg.ProviderId, global.DefaultProviderId, StringComparison.OrdinalIgnoreCase);
            var tags = new List<ITag>(3);

            if (isDefault)
            {
                tags.Add(IconCatalog.CreateDefaultTag());
            }

            if (!cfg.Enabled)
            {
                tags.Add(IconCatalog.CreateDisabledTag());
            }
            else if (!cfg.HasApiKey && !IsLikelyLocalUrl(cfg.BaseUrl))
            {
                tags.Add(new Tag(UiStrings.ProvTagMissingKey)
                {
                    Foreground = IconCatalog.PausedColor,
                    Background = IconCatalog.PausedBackground,
                });
            }
            else if (!string.IsNullOrWhiteSpace(cfg.Alias) && tags.Count < 2)
            {
                tags.Add(new Tag($"@{cfg.Alias}")
                {
                    Foreground = IconCatalog.PinnedColor,
                    Background = IconCatalog.PinnedBackground,
                });
            }

            tags.Add(IconCatalog.CreateModelTag(cfg.ProviderId, cfg.DefaultModel, cfg));

            var formPage = new ProviderConfigFormPage(_services, cfg, isNewCustomProvider: false, () => RaiseItemsChanged());
            var modelsPage = new ProviderModelsPage(_services, cfg.ProviderId, () => RaiseItemsChanged(), initialConfig: cfg);
            var keyStatusText = cfg.HasApiKey
                ? UiStrings.ProvKeySaved(cfg.ApiKeyHint ?? "••••")
                : (IsLikelyLocalUrl(cfg.BaseUrl) ? UiStrings.ProvKeyLocalEndpoint : UiStrings.ProvKeyNotConfigured);

            var resolvedModels = _services.ModelCatalog.ResolveProviderModels(cfg, global);
            var enabledModelsCount = resolvedModels.Count(m => m.IsEnabled);
            var defaultModelInfo = resolvedModels.FirstOrDefault(m => m.IsDefault);

            var protocolDisplay = ProviderProtocols.GetDisplayName(cfg.Protocol, cfg.ProviderId);
            var protocolShort = ProviderProtocols.GetShortLabel(cfg.Protocol, cfg.ProviderId);
            var endpointPreview = ProviderProtocols.ResolveEndpointPreview(cfg.Protocol, cfg.BaseUrl, cfg.DefaultModel, cfg.ProviderId);
            Uri.TryCreate(cfg.BaseUrl?.Trim(), UriKind.Absolute, out var detailTargetUri);
            var proxyInfo = NetworkProxyResolver.ResolveEffectiveProxy(cfg.ProxyUrl, global.HttpProxy, detailTargetUri);

            var detailsBody = new StringBuilder();
            detailsBody.Append(UiStrings.ProvDetailApiFormatLabel).Append(protocolDisplay).Append("\n\n");
            detailsBody.Append(UiStrings.ProvDetailBaseUrlLabel).Append(cfg.BaseUrl).Append("`\n\n");
            detailsBody.Append(UiStrings.ProvDetailEndpointLabel).Append(endpointPreview).Append("`\n\n");
            detailsBody.Append(UiStrings.ProvDetailProxyLabel).Append(proxyInfo.DisplayLabel).Append("\n\n");
            detailsBody.Append(UiStrings.ProvDetailDefaultModelLabel).Append(cfg.DefaultModel).Append("`\n\n");
            if (defaultModelInfo?.IsDeprecated == true)
            {
                detailsBody.Append(UiStrings.ProvDetailDeprecatedWarning(defaultModelInfo.DeprecatedNote)).Append("\n\n");
            }

            if (!string.IsNullOrWhiteSpace(cfg.Alias))
            {
                detailsBody.Append(UiStrings.ProvDetailQuickRoute(cfg.Alias));
            }

            detailsBody.Append(UiStrings.ProvDetailApiKeyStatusLabel).Append(keyStatusText).Append("\n\n");
            detailsBody.Append(UiStrings.ProvDetailModelsHeading(enabledModelsCount, resolvedModels.Count));
            foreach (var m in resolvedModels.OrderByDescending(x => x.IsDefault).ThenByDescending(x => x.IsEnabled).Take(10))
            {
                var badges = m.ContextBadge;
                if (m.SupportsVision.Value)
                {
                    badges += $" · {UiStrings.TagVision}";
                }

                if (m.SupportsReasoning.Value)
                {
                    badges += $" · {UiStrings.TagReasoning}";
                }

                if (m.IsDeprecated)
                {
                    badges += $" · {UiStrings.TagDeprecated}";
                }

                detailsBody.Append("- `").Append(m.Id).Append("` (").Append(badges).Append(m.IsEnabled ? ")\n" : UiStrings.ProvBadgeNotEnabledSuffix);
            }

            var capturedProviderId = cfg.ProviderId;
            var capturedDisplayName = cfg.DisplayName;
            var moreCommands = new List<IContextItem>
            {
                new CommandContextItem(modelsPage)
                {
                    Title = UiStrings.ProvManageModelsTitle(enabledModelsCount, resolvedModels.Count),
                    Subtitle = UiStrings.ProvManageModelsSubtitle,
                    Icon = IconCatalog.ModelList,
                    RequestedShortcut = KeyboardShortcuts.SwitchModel,
                },
                new CommandContextItem(new AnonymousCommand(RunRefreshCatalog)
                {
                    Name = UiStrings.ProvRefreshCatalogTitle,
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.ProvRefreshCatalogTitle,
                    Subtitle = UiStrings.ProvRefreshCatalogSubtitle(_services.ModelCatalog.CurrentCatalog.CatalogVersion),
                    Icon = IconCatalog.Regenerate,
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                },
                new CommandContextItem(new AnonymousCommand(() => RunFetchProviderModels(capturedProviderId))
                {
                    Name = UiStrings.ProvFetchModelsTitle,
                    Icon = IconCatalog.SyncModels,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.ProvFetchModelsTitle,
                    Subtitle = UiStrings.ProvFetchModelsSubtitle,
                    Icon = IconCatalog.SyncModels,
                },
                new CommandContextItem(new AnonymousCommand(() => RunQuickConnectivityTest(capturedProviderId))
                {
                    Name = UiStrings.ProvTestConnTitle,
                    Icon = IconCatalog.TestConnection,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.ProvTestConnTitle,
                    Subtitle = UiStrings.ProvTestConnSubtitle,
                    RequestedShortcut = KeyboardShortcuts.TestConnection,
                },
                new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.SettingsManager.SetDefaultProvider(capturedProviderId, capturedDisplayName);
                    RaiseItemsChanged();
                })
                {
                    Name = UiStrings.ProvSetDefaultTitle,
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.ProvSetDefaultToast(capturedDisplayName),
                        Result = CommandResult.KeepOpen(),
                    }),
                })
                {
                    Title = UiStrings.ProvSetDefaultTitle,
                    Subtitle = UiStrings.ProvSetDefaultSubtitle(cfg.DefaultModel),
                },
                new CommandContextItem(addCustomPage)
                {
                    Title = UiStrings.ProvAddCustomTitle,
                    Icon = IconCatalog.NewSession,
                    RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
                },
            };

            if (cfg.IsCustom)
            {
                moreCommands.Add(new Separator());
                moreCommands.Add(new CommandContextItem(new AnonymousCommand(null)
                {
                    Name = UiStrings.ProvDeleteCustomName,
                    Icon = IconCatalog.Delete,
                    Result = CommandResult.Confirm(new ConfirmationArgs
                    {
                        Title = UiStrings.ProvDeleteCustomConfirmTitle(capturedDisplayName),
                        Description = UiStrings.ProvDeleteCustomConfirmDesc,
                        IsPrimaryCommandCritical = true,
                        PrimaryCommand = new AnonymousCommand(() =>
                        {
                            _services.Repository.DeleteCustomProvider(capturedProviderId);
                            _services.InvalidateQuickAskMetadataCache();
                            RaiseItemsChanged();
                        })
                        {
                            Name = UiStrings.ProvConfirmDelete,
                            Result = CommandResult.ShowToast(new ToastArgs
                            {
                                Message = UiStrings.ProvDeletedCustomToast(capturedDisplayName),
                                Result = CommandResult.KeepOpen(),
                            }),
                        },
                    }),
                })
                {
                    Title = UiStrings.ProvDeleteCustomItemTitle,
                    Icon = IconCatalog.Delete,
                    IsCritical = true,
                    RequestedShortcut = KeyboardShortcuts.DeleteSession,
                });
            }

            items.Add(new ListItem(formPage)
            {
                Section = cfg.IsCustom ? UiStrings.ProvSectionCustom : UiStrings.ProvSectionBuiltIn,
                Title = cfg.DisplayName,
                Subtitle = $"{cfg.DefaultModel} · {protocolShort} · {cfg.BaseUrl}",
                Icon = IconCatalog.GetProviderIcon(cfg),
                Tags = [.. tags],
                Details = new Details
                {
                    Title = cfg.DisplayName,
                    Body = detailsBody.ToString(),
                    HeroImage = IconCatalog.GetProviderIcon(cfg),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = UiStrings.ProvMetaStatus,
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                        new DetailsElement
                        {
                            Key = UiStrings.ProvMetaApiFormat,
                            Data = new DetailsTags
                            {
                                Tags =
                                [
                                    new Tag(protocolShort)
                                    {
                                        Foreground = IconCatalog.StreamingColor,
                                        Background = IconCatalog.StreamingBackground,
                                    },
                                ],
                            },
                        },
                    ],
                },
                MoreCommands = [.. moreCommands],
            });
        }

        items.Add(new ListItem(toolsListPage)
        {
            Section = UiStrings.ProvSectionExtensionsTools,
            Title = UiStrings.TopToolsTitle,
            Subtitle = UiStrings.ProvToolsSubtitle(enabledToolsCount, totalToolsCount),
            Icon = IconCatalog.Tools,
            Tags =
            [
                IconCatalog.CreateSemanticTag(
                    UiStrings.ProvToolsCountTag(enabledToolsCount, totalToolsCount),
                    enabledToolsCount > 0 ? IconCatalog.UnreadColor : IconCatalog.MutedColor,
                    enabledToolsCount > 0 ? IconCatalog.UnreadBackground : IconCatalog.MutedBackground),
                IconCatalog.CreateSemanticTag(
                    global.EnableWebSearchToolsInChat ? WebSearchEngineMetadata.GetShortName(global.WebSearchEngine) : UiStrings.ProvWebSearchOffTag,
                    global.EnableWebSearchToolsInChat ? IconCatalog.WebSearchAccent : IconCatalog.MutedColor,
                    global.EnableWebSearchToolsInChat ? IconCatalog.StreamingBackground : IconCatalog.MutedBackground),
            ],
            Details = new Details
            {
                Title = UiStrings.ProvToolsDetailsTitle,
                Body = UiStrings.ProvToolsDetailsBody(enabledToolsCount, totalToolsCount, WebSearchEngineMetadata.GetDisplayName(global.WebSearchEngine)),
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(new WebSearchConfigListPage(_services))
                {
                    Title = UiStrings.ProvDirectWebSearchConfigTitle(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)),
                    Icon = IconCatalog.WebSearch,
                },
            ],
        });

        items.Add(new ListItem(addCustomPage)
        {
            Section = UiStrings.ProvSectionExtensionsTools,
            Title = UiStrings.ProvAddCustomRowTitle,
            Subtitle = UiStrings.ProvAddCustomRowSubtitle,
            Icon = IconCatalog.NewSession,
        });

        items.Add(new ListItem(templatesPage)
        {
            Section = UiStrings.ProvSectionExtensionsTools,
            Title = UiStrings.ProvTemplatesRowTitle,
            Subtitle = UiStrings.ProvTemplatesRowSubtitle,
            Icon = IconCatalog.TemplateSlash,
        });

        var catalogVer = _services.ModelCatalog.CurrentCatalog.CatalogVersion;
        var catalogSrc = ModelCatalogDisplayHelpers.GetLoadSourceLabel(_services.ModelCatalog.CurrentSource);
        items.Add(new ListItem(new AnonymousCommand(RunRefreshCatalog)
        {
            Name = UiStrings.ProvRefreshCatalogTitle,
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.KeepOpen(),
        })
        {
            Section = UiStrings.ProvSectionGlobalPrefs,
            Title = UiStrings.ProvRefreshCatalogTitle,
            Subtitle = UiStrings.ProvCatalogSubtitle(catalogVer, catalogSrc),
            Icon = IconCatalog.Regenerate,
            Tags = [new Tag($"v{catalogVer}") { Background = IconCatalog.MutedBackground }],
            MoreCommands =
            [
                new CommandContextItem(new AnonymousCommand(RunRefreshCatalog)
                {
                    Name = UiStrings.ProvRefreshCatalogNowName,
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = UiStrings.ProvRefreshCatalogTitle,
                    Icon = IconCatalog.Regenerate,
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                },
            ],
        });

        items.Add(new ListItem(new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () => RaiseItemsChanged()))
        {
            Section = UiStrings.ProvSectionGlobalPrefs,
            Title = UiStrings.ProvSwitchDefaultModelTitle,
            Subtitle = UiStrings.ProvSwitchDefaultModelSubtitle,
            Icon = IconCatalog.SwitchModel,
        });

        items.Add(new ListItem(new TokenUsageStatsPage(_services))
        {
            Section = UiStrings.ProvSectionGlobalPrefs,
            Title = UiStrings.TopTokenUsageTitle,
            Subtitle = UiStrings.ProvTokenStatsSubtitle,
            Icon = IconCatalog.TokenStats,
        });

        items.Add(new ListItem(_services.SettingsPage)
        {
            Section = UiStrings.ProvSectionGlobalPrefs,
            Title = UiStrings.ProvOpenGlobalSettingsTitle,
            Subtitle = UiStrings.ProvOpenGlobalSettingsSubtitle,
            Icon = IconCatalog.Settings,
        });

        return [.. items];
    }

    private static bool IsLikelyLocalUrl(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    private void RunQuickConnectivityTest(string providerId)
    {
        var cfg = _services.Repository.GetProviderConfig(providerId);
        var statusMsg = new StatusMessage
        {
            Message = UiStrings.ProvTestingConnStatus(cfg.DisplayName, cfg.DefaultModel),
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var apiKey = _services.SecretProtector.Unprotect(cfg.EncryptedApiKey ?? string.Empty);
                var provider = _services.ProviderFactory.GetProvider(cfg);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                var result = await provider.TestConnectionAsync(cfg, apiKey, _services.SettingsManager.GetSnapshot(), cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(statusMsg);

                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Message,
                    State = result.Success ? MessageState.Success : MessageState.Error,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(statusMsg);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvTestExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void RunRefreshCatalog()
    {
        var statusMsg = new StatusMessage
        {
            Message = UiStrings.ProvRefreshingCatalogStatus,
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var result = await _services.ModelCatalog.RefreshAsync(force: true, cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(statusMsg);
                if (result.Success)
                {
                    RaiseItemsChanged();
                }

                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Message,
                    State = result.Success ? MessageState.Success : MessageState.Warning,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(statusMsg);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvRefreshCatalogExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void RunFetchProviderModels(string providerId)
    {
        var cfg = _services.Repository.GetProviderConfig(providerId);
        var statusMsg = new StatusMessage
        {
            Message = UiStrings.ProvFetchingModelsStatus(cfg.DisplayName),
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var apiKey = _services.SecretProtector.Unprotect(cfg.EncryptedApiKey ?? string.Empty);
                var provider = _services.ProviderFactory.GetProvider(cfg);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                var result = await provider.FetchModelsAsync(cfg, apiKey, _services.SettingsManager.GetSnapshot(), cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(statusMsg);

                if (result.Success && result.Models.Count > 0)
                {
                    var latest = _services.Repository.GetProviderConfig(providerId);
                    latest.MergeFetchedModels(result.Models);
                    _services.Repository.SaveProviderConfig(latest);
                    _services.InvalidateQuickAskMetadataCache();
                    RaiseItemsChanged();
                }

                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Success ? UiStrings.ProvFetchModelsSuccessToast(cfg.DisplayName, result.Message) : UiStrings.ProvFetchModelsFailedToast(result.Message),
                    State = result.Success ? MessageState.Success : MessageState.Error,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(statusMsg);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvFetchModelsExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }
}
