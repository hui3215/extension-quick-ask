using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ProviderModelsPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly string _providerId;
    private readonly Action? _onChanged;

    public ProviderModelsPage(
        AppServices services,
        string providerId,
        Action? onChanged = null,
        ProviderConfig? initialConfig = null)
    {
        _services = services;
        _providerId = AiProviderMetadata.IsBuiltInProviderId(providerId)
            ? providerId.Trim().ToLowerInvariant()
            : providerId.Trim();
        _onChanged = onChanged;

        // Zero SQLite reads in constructor; fresh provider chrome is synced on GetItems().
        var displayName = initialConfig?.DisplayName ?? _providerId;
        Id = $"quickask.provider.models.{_providerId}";
        Name = UiStrings.ModelsPageName(displayName);
        Title = UiStrings.ModelsPageTitle(displayName);
        Icon = initialConfig is not null ? IconCatalog.GetProviderIcon(initialConfig) : IconCatalog.ModelList;
        if (initialConfig is not null)
        {
            AccentColor = IconCatalog.GetProviderAccentColor(initialConfig);
        }

        PlaceholderText = UiStrings.ModelsPagePlaceholder;
        ShowDetails = true;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        Name = UiStrings.ModelsPageName(cfg.DisplayName);
        Title = UiStrings.ModelsPageTitle(cfg.DisplayName);
        Icon = IconCatalog.GetProviderIcon(cfg);
        AccentColor = IconCatalog.GetProviderAccentColor(cfg);
        var global = _services.SettingsManager.GetSnapshot();
        var resolvedModels = _services.ModelCatalog.ResolveProviderModels(cfg, global, includeUnenabledCatalogModels: true);
        var query = SearchText?.Trim() ?? string.Empty;

        var filtered = string.IsNullOrWhiteSpace(query)
            ? resolvedModels
            : resolvedModels.Where(m => MatchesSearch(m, query)).ToList();

        var enabledCount = resolvedModels.Count(m => m.IsEnabled);
        var catalogVer = _services.ModelCatalog.CurrentCatalog.CatalogVersion;
        var catalogSrc = ModelCatalogDisplayHelpers.GetLoadSourceLabel(_services.ModelCatalog.CurrentSource);
        var items = new List<IListItem>(filtered.Count + 3);

        if (string.IsNullOrWhiteSpace(query))
        {
            var fetchCmd = new AnonymousCommand(RunFetchModelsAsync)
            {
                Name = UiStrings.ProvFetchModelsTitle,
                Icon = IconCatalog.SyncModels,
                Result = CommandResult.KeepOpen(),
            };

            var refreshCatalogCmd = new AnonymousCommand(RunRefreshCatalogAsync)
            {
                Name = UiStrings.ProvRefreshCatalogTitle,
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            };

            var protocolShort = ProviderProtocols.GetShortLabel(cfg.Protocol, cfg.ProviderId);
            items.Add(new ListItem(fetchCmd)
            {
                Section = UiStrings.ModelsSectionActions,
                Title = UiStrings.ProvFetchModelsTitle,
                Subtitle = UiStrings.ModelsFetchSubtitle(protocolShort, cfg.BaseUrl, enabledCount, resolvedModels.Count),
                Icon = IconCatalog.SyncModels,
                MoreCommands =
                [
                    new CommandContextItem(refreshCatalogCmd)
                    {
                        Title = UiStrings.ProvRefreshCatalogTitle,
                        Subtitle = UiStrings.ModelsCatalogVerSub(catalogVer, catalogSrc),
                        Icon = IconCatalog.Regenerate,
                        RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                    },
                ],
            });

            items.Add(new ListItem(new EditModelFormPage(_services, _providerId, originalModelId: null, onSaved: NotifyChanged))
            {
                Section = UiStrings.ModelsSectionActions,
                Title = UiStrings.ModelsAddManualTitle,
                Subtitle = UiStrings.ModelsAddManualSubtitle,
                Icon = IconCatalog.NewSession,
            });

            items.Add(new ListItem(refreshCatalogCmd)
            {
                Section = UiStrings.ModelsSectionActions,
                Title = UiStrings.ProvRefreshCatalogTitle,
                Subtitle = UiStrings.ModelsCatalogVerSource(catalogVer, catalogSrc),
                Icon = IconCatalog.Regenerate,
                Tags = [new Tag($"v{catalogVer}") { Background = IconCatalog.MutedBackground }],
                MoreCommands =
                [
                    new CommandContextItem(refreshCatalogCmd)
                    {
                        Title = UiStrings.ModelsForceRefreshTitle,
                        Icon = IconCatalog.Regenerate,
                        RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                    },
                ],
            });
        }

        var ordered = filtered
            .OrderByDescending(m => m.IsEnabled)
            .ThenByDescending(m => m.IsDefault)
            .ThenByDescending(m => m.IsRecommended)
            .ThenBy(m => m.IsDeprecated)
            .ThenBy(m => m.DisplayName.Value, StringComparer.OrdinalIgnoreCase);

        foreach (var resolved in ordered)
        {
            items.Add(BuildModelListItem(cfg, resolved));
        }

        return [.. items];
    }

    private static bool MatchesSearch(ResolvedModelConfig m, string query) =>
        m.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        m.DisplayName.Value.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        m.ContextBadge.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        m.MaxOutputBadge.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        (m.SupportsVision.Value && "视觉 vision".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (m.SupportsReasoning.Value && "推理 reasoning".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (m.SupportsToolCalling.Value && "工具 tool".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (m.IsEnabled && "已启用 enabled".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (!m.IsEnabled && "已停用 未启用 disabled".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (m.IsDeprecated && "已弃用 弃用 deprecated".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (m.IsRecommended && "推荐 recommended".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
        (m.HasAnyUserOverride && "自定义 custom".Contains(query, StringComparison.OrdinalIgnoreCase));

    private ListItem BuildModelListItem(ProviderConfig cfg, ResolvedModelConfig resolved)
    {
        var capturedModelId = resolved.Id;
        var rowTags = IconCatalog.CreateModelRowTags(resolved, showStatusTag: true);

        var editPage = new EditModelFormPage(_services, _providerId, capturedModelId, NotifyChanged);

        var toggleCmd = new AnonymousCommand(() => ToggleModelEnabled(capturedModelId))
        {
            Name = resolved.IsEnabled ? UiStrings.ModelsDisableAction : UiStrings.ModelsEnableAction,
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.KeepOpen(),
        };

        var setDefaultCmd = new AnonymousCommand(() => SetDefaultModel(capturedModelId))
        {
            Name = UiStrings.ModelsSetDefaultAction,
            Icon = IconCatalog.CheckMark,
            Result = CommandResult.KeepOpen(),
        };

        var testCmd = new AnonymousCommand(() => RunTestSingleModel(capturedModelId))
        {
            Name = UiStrings.ModelsTestConnAction,
            Icon = IconCatalog.TestConnection,
            Result = CommandResult.KeepOpen(),
        };

        var refreshCatalogCmd = new AnonymousCommand(RunRefreshCatalogAsync)
        {
            Name = UiStrings.ProvRefreshCatalogTitle,
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.KeepOpen(),
        };

        var fetchCmd = new AnonymousCommand(RunFetchModelsAsync)
        {
            Name = UiStrings.ProvFetchModelsTitle,
            Icon = IconCatalog.SyncModels,
            Result = CommandResult.KeepOpen(),
        };

        var moreCommands = new List<IContextItem>
        {
            new CommandContextItem(editPage)
            {
                Title = UiStrings.ModelsEditAction,
                Subtitle = UiStrings.ModelsEditSubtitle,
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
            new CommandContextItem(toggleCmd)
            {
                Title = resolved.IsEnabled ? UiStrings.ModelsDisableAction : UiStrings.ModelsEnableAction,
                Subtitle = resolved.IsEnabled ? UiStrings.ModelsDisableSubtitle : UiStrings.ModelsEnableSubtitle,
                Icon = IconCatalog.ToggleEnabled,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(setDefaultCmd)
            {
                Title = UiStrings.ModelsSetDefaultAction,
                Subtitle = UiStrings.ModelsSetDefaultSubtitle(capturedModelId, cfg.DisplayName),
                Icon = IconCatalog.CheckMark,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(testCmd)
            {
                Title = UiStrings.ModelsTestConnAction,
                Subtitle = UiStrings.ModelsTestConnSubtitle(capturedModelId),
                Icon = IconCatalog.TestConnection,
                RequestedShortcut = KeyboardShortcuts.TestConnection,
            },
            new CommandContextItem(refreshCatalogCmd)
            {
                Title = UiStrings.ProvRefreshCatalogTitle,
                Subtitle = UiStrings.ModelsRefreshCatalogSub(resolved.CatalogVersion),
                Icon = IconCatalog.Regenerate,
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            },
            new CommandContextItem(fetchCmd)
            {
                Title = UiStrings.ProvFetchModelsTitle,
                Icon = IconCatalog.SyncModels,
            },
        };

        // Delete is strictly restricted to user-added / non-built-in catalog models with secondary confirmation
        if (!resolved.IsBuiltInCatalogModel)
        {
            var deleteCmd = new AnonymousCommand(null)
            {
                Name = UiStrings.ModelsDeleteAction,
                Icon = IconCatalog.Delete,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = UiStrings.ModelsDeleteConfirmTitle(capturedModelId),
                    Description = UiStrings.ModelsDeleteConfirmDesc,
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() => DeleteModel(capturedModelId))
                    {
                        Name = UiStrings.ProvConfirmDelete,
                        Result = CommandResult.KeepOpen(),
                    },
                }),
            };

            moreCommands.Add(new Separator());
            moreCommands.Add(new CommandContextItem(deleteCmd)
            {
                Title = UiStrings.ModelsDeleteAction,
                Icon = IconCatalog.Delete,
                IsCritical = true,
                RequestedShortcut = KeyboardShortcuts.DeleteSession,
            });
        }

        var subtitleParts = new List<string>(3)
        {
            resolved.Id,
            UiStrings.ModelsMaxOutputBadge(resolved.MaxOutputBadge),
        };
        if (resolved.IsDefault && resolved.IsDeprecated)
        {
            subtitleParts.Add(UiStrings.ModelsDefaultDeprecatedSub);
        }
        else if (resolved.IsDeprecated && !string.IsNullOrWhiteSpace(resolved.DeprecatedNote))
        {
            subtitleParts.Add(resolved.DeprecatedNote);
        }
        else if (!resolved.IsEnabled && resolved.IsRecommended)
        {
            subtitleParts.Add(UiStrings.ModelsCatalogRecommendedSub);
        }
        else if (resolved.HasAnyUserOverride)
        {
            subtitleParts.Add(UiStrings.ModelsHasUserOverrideSub);
        }

        return new ListItem(editPage)
        {
            Section = resolved.IsEnabled ? UiStrings.ModelsSectionEnabled : UiStrings.ModelsSectionDisabled,
            Title = resolved.DisplayName.Value,
            Subtitle = string.Join(" · ", subtitleParts),
            Icon = IconCatalog.GetModelIcon(cfg, resolved.Id),
            Tags = rowTags,
            Details = BuildModelDetails(cfg, resolved, rowTags),
            MoreCommands = [.. moreCommands],
        };
    }

    private static Details BuildModelDetails(ProviderConfig cfg, ResolvedModelConfig m, ITag[] rowTags)
    {
        var sb = new StringBuilder();
        if (m.IsDeprecated)
        {
            sb.Append(UiStrings.ModelsDetailDeprecatedPrefix);
            sb.Append(m.IsDefault ? UiStrings.ModelsDetailDeprecatedDefault : UiStrings.ModelsDetailDeprecatedNormal);

            if (!string.IsNullOrWhiteSpace(m.DeprecatedNote))
            {
                sb.Append(' ').Append(m.DeprecatedNote);
            }

            sb.Append("\n\n");
        }

        var statusLabel = m.IsDefault
            ? (m.IsDeprecated ? UiStrings.ModelsStatusDefaultDeprecated : UiStrings.ModelsStatusDefaultEnabled)
            : (m.IsEnabled ? UiStrings.ModelsStatusEnabled : (m.IsRecommended ? UiStrings.ModelsStatusDisabledRecommended : UiStrings.ModelsStatusDisabled));

        sb.Append(UiStrings.ModelsDetailModelIdLabel).Append(m.Id).Append("`\n\n");
        sb.Append(UiStrings.ModelsDetailProviderStatus(cfg.DisplayName, statusLabel));
        sb.Append(UiStrings.ModelsTableHeader);
        sb.Append(UiStrings.ModelsRowDisplayName).Append(m.DisplayName.Value).Append(" | ").Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.DisplayName.Source)).Append(" |\n");
        sb.Append(UiStrings.ModelsRowContextWindow).Append(m.ContextBadge).Append(" (").Append(m.ContextWindowTokens.Value.ToString("N0", CultureInfo.InvariantCulture)).Append(") | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.ContextWindowTokens.Source)).Append(" |\n");
        sb.Append(UiStrings.ModelsRowMaxOutput).Append(m.MaxOutputBadge).Append(" (").Append(m.MaxOutputTokens.Value.ToString("N0", CultureInfo.InvariantCulture)).Append(") | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.MaxOutputTokens.Source)).Append(" |\n");
        sb.Append(UiStrings.ModelsRowVision).Append(m.SupportsVision.Value ? UiStrings.ModelsSupported : UiStrings.ModelsNotSupported).Append(" | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsVision.Source)).Append(" |\n");
        sb.Append(UiStrings.ModelsRowReasoning).Append(m.SupportsReasoning.Value ? UiStrings.ModelsSupported : UiStrings.ModelsNotSupported).Append(" | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsReasoning.Source)).Append(" |\n");

        if (m.SupportsReasoning.Value)
        {
            var effortLabel = m.ReasoningEffort.Source == ModelValueSource.UserOverride
                ? ModelCatalogDisplayHelpers.GetReasoningLevelLabel(m.ReasoningEffort.Value)
                : UiStrings.ModelsAutoLevel(ModelCatalogDisplayHelpers.GetReasoningLevelLabel(m.ReasoningEffort.Value));
            var levelsText = m.SupportedReasoningLevels.Count > 0
                ? string.Join("/", m.SupportedReasoningLevels.Select(ModelCatalogDisplayHelpers.GetReasoningLevelLabel))
                : UiStrings.ModelsDefaultLevelFallback;
            sb.Append(UiStrings.ModelsRowReasoningEffort).Append(effortLabel).Append(UiStrings.ModelsSupportsLevelsPrefix).Append(levelsText).Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.ReasoningEffort.Source)).Append(" |\n");
            sb.Append(UiStrings.ModelsRowReasoningStrategy).Append(ModelCatalogDisplayHelpers.GetStrategyLabel(m.ReasoningStrategy)).Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsReasoning.Source)).Append(" |\n");
        }

        sb.Append(UiStrings.ModelsRowToolCalling).Append(m.SupportsToolCalling.Value ? UiStrings.ModelsSupported : UiStrings.ModelsNotSupported).Append(" | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsToolCalling.Source)).Append(" |\n");

        if (m.SupportsTemperature.Value)
        {
            var tempText = m.Temperature.Value.HasValue
                ? m.Temperature.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)
                : UiStrings.ModelsFollowGlobal;
            sb.Append(UiStrings.ModelsRowTemperature).Append(tempText).Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.Temperature.Source)).Append(" |\n");
        }
        else
        {
            sb.Append(UiStrings.ModelsRowTemperatureUnsupported)
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsTemperature.Source)).Append(" |\n");
        }

        if (m.Pricing.Value is { } price)
        {
            var cachedText = price.CachedInputPricePerMillionUsd.HasValue
                ? price.CachedInputPricePerMillionUsd.Value.ToString("0.####", CultureInfo.InvariantCulture)
                : null;
            sb.Append(UiStrings.ModelsRowPricing)
                .Append(UiStrings.ModelsPricingValue(
                    price.InputPricePerMillionUsd.ToString("0.####", CultureInfo.InvariantCulture),
                    price.OutputPricePerMillionUsd.ToString("0.####", CultureInfo.InvariantCulture),
                    cachedText))
                .Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.Pricing.Source)).Append(" |\n");
        }
        else
        {
            sb.Append(UiStrings.ModelsRowPricingUnconfigured).Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.Pricing.Source)).Append(" |\n");
        }

        if (!string.IsNullOrWhiteSpace(m.ReleasedAt))
        {
            sb.Append(UiStrings.ModelsReleasedAtPrefix).Append(m.ReleasedAt);
        }

        var originLabel = m.IsBuiltInCatalogModel
            ? UiStrings.ModelsOriginBuiltIn
            : (m.IsFromRemoteApi ? UiStrings.ModelsOriginRemote : UiStrings.ModelsOriginManual);

        return new Details
        {
            Title = m.DisplayName.Value,
            HeroImage = IconCatalog.GetModelIcon(cfg, m.Id),
            Body = sb.ToString(),
            Size = ContentSize.Medium,
            Metadata =
            [
                new DetailsElement
                {
                    Key = UiStrings.ModelsMetaCapabilities,
                    Data = new DetailsTags { Tags = rowTags },
                },
                new DetailsElement
                {
                    Key = UiStrings.ModelsMetaOrigin,
                    Data = new DetailsLink { Text = originLabel },
                },
                new DetailsElement
                {
                    Key = UiStrings.ModelsMetaCatalogVer,
                    Data = new DetailsLink { Text = UiStrings.ModelsMetaCatalogVerVal(m.CatalogVersion, ModelCatalogDisplayHelpers.GetLoadSourceLabel(m.CatalogSource)) },
                },
            ],
        };
    }

    private void RunRefreshCatalogAsync()
    {
        IsLoading = true;
        var status = new StatusMessage
        {
            Message = UiStrings.ProvRefreshingCatalogStatus,
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(status, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var result = await _services.ModelCatalog.RefreshAsync(force: true, cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(status);
                IsLoading = false;

                if (result.Success)
                {
                    NotifyChanged();
                }

                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Message,
                    State = result.Success ? MessageState.Success : MessageState.Warning,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(status);
                IsLoading = false;
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvRefreshCatalogExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void RunFetchModelsAsync()
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        IsLoading = true;
        var status = new StatusMessage
        {
            Message = UiStrings.ModelsFetchingStatus(cfg.DisplayName),
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(status, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var apiKey = _services.SecretProtector.Unprotect(cfg.EncryptedApiKey ?? string.Empty);
                var provider = _services.ProviderFactory.GetProvider(cfg);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                var result = await provider.FetchModelsAsync(cfg, apiKey, _services.SettingsManager.GetSnapshot(), cts.Token).ConfigureAwait(false);

                ExtensionHost.HideStatus(status);
                IsLoading = false;

                if (result.Success && result.Models.Count > 0)
                {
                    var latest = _services.Repository.GetProviderConfig(_providerId);
                    latest.MergeFetchedModels(result.Models);
                    _services.Repository.SaveProviderConfig(latest);
                    NotifyChanged();

                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = UiStrings.ProvFetchModelsSuccessToast(cfg.DisplayName, result.Message),
                        State = MessageState.Success,
                    }).Show();
                }
                else
                {
                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = UiStrings.ModelsFetchFailedToast(result.Message),
                        State = MessageState.Error,
                    }).Show();
                }
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(status);
                IsLoading = false;
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvFetchModelsExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void RunTestSingleModel(string modelId)
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        IsLoading = true;
        var status = new StatusMessage
        {
            Message = UiStrings.ModelsTestingSingleStatus(modelId),
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(status, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var apiKey = _services.SecretProtector.Unprotect(cfg.EncryptedApiKey ?? string.Empty);
                var provider = _services.ProviderFactory.GetProvider(cfg);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
                var result = await provider.TestConnectionAsync(
                    cfg,
                    apiKey,
                    _services.SettingsManager.GetSnapshot(),
                    cts.Token,
                    overrideModel: modelId).ConfigureAwait(false);

                ExtensionHost.HideStatus(status);
                IsLoading = false;
                new ToastStatusMessage(new StatusMessage
                {
                    Message = result.Message,
                    State = result.Success ? MessageState.Success : MessageState.Error,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(status);
                IsLoading = false;
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ProvTestExceptionToast(ex.Message),
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void ToggleModelEnabled(string modelId)
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        var resolvedAll = _services.ModelCatalog.ResolveProviderModels(cfg, _services.SettingsManager.GetSnapshot());
        var targetResolved = resolvedAll.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (targetResolved is null)
        {
            return;
        }

        if (targetResolved.IsEnabled)
        {
            if (targetResolved.IsDefault)
            {
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ModelsCannotDisableDefaultToast(modelId),
                    State = MessageState.Warning,
                }).Show();
                return;
            }

            var enabledCount = resolvedAll.Count(m => m.IsEnabled);
            if (enabledCount <= 1)
            {
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.ModelsKeepOneEnabledToast,
                    State = MessageState.Warning,
                }).Show();
                return;
            }
        }

        var models = cfg.GetEffectiveModels().ToList();
        var existing = models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        var nextEnabled = !targetResolved.IsEnabled;
        if (existing is not null)
        {
            existing.Enabled = nextEnabled;
            existing.OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion;
        }
        else
        {
            models.Add(new AiModelInfo
            {
                Id = modelId,
                Enabled = nextEnabled,
                IsUserAdded = !targetResolved.IsBuiltInCatalogModel,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            });
        }

        cfg.Models = models;
        cfg.SyncPresetsFromModels();
        _services.Repository.SaveProviderConfig(cfg);
        NotifyChanged();

        new ToastStatusMessage(new StatusMessage
        {
            Message = nextEnabled ? UiStrings.ModelsEnabledToast(modelId) : UiStrings.ModelsDisabledToast(modelId),
            State = MessageState.Success,
        }).Show();
    }

    private void SetDefaultModel(string modelId)
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        var models = cfg.GetEffectiveModels().ToList();
        var existing = models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Enabled = true;
            existing.OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion;
        }
        else
        {
            var isCatalog = _services.ModelCatalog.CurrentCatalog.IsCatalogModelForProvider(_providerId, modelId);
            models.Insert(0, new AiModelInfo
            {
                Id = modelId,
                Enabled = true,
                IsUserAdded = !isCatalog,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            });
        }

        cfg.DefaultModel = modelId;
        cfg.Models = models;
        cfg.SyncPresetsFromModels();
        _services.Repository.SaveProviderConfig(cfg);
        NotifyChanged();

        new ToastStatusMessage(new StatusMessage
        {
            Message = UiStrings.ModelsSetDefaultToast(modelId, cfg.DisplayName),
            State = MessageState.Success,
        }).Show();
    }

    private void DeleteModel(string modelId)
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        if (_services.ModelCatalog.CurrentCatalog.IsCatalogModelForProvider(_providerId, modelId))
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = UiStrings.ModelsCannotDeleteBuiltInToast,
                State = MessageState.Warning,
            }).Show();
            return;
        }

        var resolvedAll = _services.ModelCatalog.ResolveProviderModels(cfg, _services.SettingsManager.GetSnapshot());
        var enabledRemaining = resolvedAll.Where(m => m.IsEnabled && !string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (enabledRemaining.Count == 0)
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = UiStrings.ModelsCannotDeleteLastToast,
                State = MessageState.Warning,
            }).Show();
            return;
        }

        var models = cfg.Models
            .Where(m => !string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (string.Equals(cfg.DefaultModel, modelId, StringComparison.OrdinalIgnoreCase))
        {
            cfg.DefaultModel = enabledRemaining[0].Id;
        }

        cfg.Models = models;
        cfg.SyncPresetsFromModels();
        _services.Repository.SaveProviderConfig(cfg);
        NotifyChanged();

        new ToastStatusMessage(new StatusMessage
        {
            Message = UiStrings.ModelsDeletedToast(modelId),
            State = MessageState.Success,
        }).Show();
    }

    private void NotifyChanged()
    {
        _services.InvalidateQuickAskMetadataCache();
        RaiseItemsChanged();
        _onChanged?.Invoke();
    }
}
