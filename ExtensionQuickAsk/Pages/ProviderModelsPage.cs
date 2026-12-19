using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ProviderModelsPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly string _providerId;
    private readonly Action? _onChanged;

    public ProviderModelsPage(AppServices services, string providerId, Action? onChanged = null)
    {
        _services = services;
        _providerId = AiProviderMetadata.IsBuiltInProviderId(providerId)
            ? providerId.Trim().ToLowerInvariant()
            : providerId.Trim();
        _onChanged = onChanged;

        var cfg = _services.Repository.GetProviderConfig(_providerId);
        Id = $"quickask.provider.models.{_providerId}";
        Name = $"管理 {cfg.DisplayName} 模型列表";
        Title = $"模型列表 · {cfg.DisplayName}";
        Icon = IconCatalog.GetProviderIcon(cfg);
        AccentColor = IconCatalog.GetProviderAccentColor(cfg);
        PlaceholderText = "搜索模型名称、上下文大小或能力（视觉 / 推理 / 已停用 / 已弃用）…";
        ShowDetails = true;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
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
                Name = "从远程接口拉取模型",
                Icon = IconCatalog.SyncModels,
                Result = CommandResult.KeepOpen(),
            };

            var refreshCatalogCmd = new AnonymousCommand(RunRefreshCatalogAsync)
            {
                Name = "刷新模型目录",
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            };

            var protocolShort = ProviderProtocols.GetShortLabel(cfg.Protocol, cfg.ProviderId);
            items.Add(new ListItem(fetchCmd)
            {
                Section = "操作",
                Title = "从远程接口拉取模型",
                Subtitle = $"{protocolShort} · {cfg.BaseUrl} · 已启用 {enabledCount}/{resolvedModels.Count}",
                Icon = IconCatalog.SyncModels,
                MoreCommands =
                [
                    new CommandContextItem(refreshCatalogCmd)
                    {
                        Title = "刷新模型目录",
                        Subtitle = $"当前版本 v{catalogVer}（{catalogSrc}）",
                        Icon = IconCatalog.Regenerate,
                        RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                    },
                ],
            });

            items.Add(new ListItem(new EditModelFormPage(_services, _providerId, originalModelId: null, onSaved: NotifyChanged))
            {
                Section = "操作",
                Title = "手动添加模型",
                Subtitle = "添加自定义模型并配置上下文、最大输出、推理等级与价格",
                Icon = IconCatalog.NewSession,
            });

            items.Add(new ListItem(refreshCatalogCmd)
            {
                Section = "操作",
                Title = "刷新模型目录",
                Subtitle = $"当前版本 v{catalogVer} · 来源：{catalogSrc}",
                Icon = IconCatalog.Regenerate,
                Tags = [new Tag($"v{catalogVer}") { Background = IconCatalog.MutedBackground }],
                MoreCommands =
                [
                    new CommandContextItem(refreshCatalogCmd)
                    {
                        Title = "强制刷新模型目录",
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
            Name = resolved.IsEnabled ? "停用模型" : "启用模型",
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.KeepOpen(),
        };

        var setDefaultCmd = new AnonymousCommand(() => SetDefaultModel(capturedModelId))
        {
            Name = "设为默认模型",
            Icon = IconCatalog.CheckMark,
            Result = CommandResult.KeepOpen(),
        };

        var testCmd = new AnonymousCommand(() => RunTestSingleModel(capturedModelId))
        {
            Name = "测试连通性",
            Icon = IconCatalog.TestConnection,
            Result = CommandResult.KeepOpen(),
        };

        var refreshCatalogCmd = new AnonymousCommand(RunRefreshCatalogAsync)
        {
            Name = "刷新模型目录",
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.KeepOpen(),
        };

        var fetchCmd = new AnonymousCommand(RunFetchModelsAsync)
        {
            Name = "从远程接口拉取模型",
            Icon = IconCatalog.SyncModels,
            Result = CommandResult.KeepOpen(),
        };

        var moreCommands = new List<IContextItem>
        {
            new CommandContextItem(editPage)
            {
                Title = "编辑模型配置",
                Subtitle = "配置名称、上下文窗口、最大输出、推理等级与参考单价",
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
            new CommandContextItem(toggleCmd)
            {
                Title = resolved.IsEnabled ? "停用模型" : "启用模型",
                Subtitle = resolved.IsEnabled ? "停用后不出现在模型切换器与 @模型 快捷选择" : "启用后可在模型切换器与 @模型 中使用",
                Icon = IconCatalog.ToggleEnabled,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(setDefaultCmd)
            {
                Title = "设为默认模型",
                Subtitle = $"将 {capturedModelId} 设为 {cfg.DisplayName} 默认模型",
                Icon = IconCatalog.CheckMark,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            },
            new CommandContextItem(testCmd)
            {
                Title = "测试连通性",
                Subtitle = $"向 {capturedModelId} 发送轻量探测请求",
                Icon = IconCatalog.TestConnection,
                RequestedShortcut = KeyboardShortcuts.TestConnection,
            },
            new CommandContextItem(refreshCatalogCmd)
            {
                Title = "刷新模型目录",
                Subtitle = $"强制刷新远程目录（当前 v{resolved.CatalogVersion}）",
                Icon = IconCatalog.Regenerate,
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            },
            new CommandContextItem(fetchCmd)
            {
                Title = "从远程接口拉取模型",
                Icon = IconCatalog.SyncModels,
            },
        };

        // Delete is strictly restricted to user-added / non-built-in catalog models with secondary confirmation
        if (!resolved.IsBuiltInCatalogModel)
        {
            var deleteCmd = new AnonymousCommand(null)
            {
                Name = "删除模型",
                Icon = IconCatalog.Delete,
                Result = CommandResult.Confirm(new ConfirmationArgs
                {
                    Title = $"确认删除模型「{capturedModelId}」",
                    Description = "将从本地列表中移除该手动添加的模型配置，操作不可撤销。",
                    IsPrimaryCommandCritical = true,
                    PrimaryCommand = new AnonymousCommand(() => DeleteModel(capturedModelId))
                    {
                        Name = "确认删除",
                        Result = CommandResult.KeepOpen(),
                    },
                }),
            };

            moreCommands.Add(new Separator());
            moreCommands.Add(new CommandContextItem(deleteCmd)
            {
                Title = "删除模型",
                Icon = IconCatalog.Delete,
                IsCritical = true,
                RequestedShortcut = KeyboardShortcuts.DeleteSession,
            });
        }

        var subtitleParts = new List<string>(3)
        {
            resolved.Id,
            $"最大输出 {resolved.MaxOutputBadge}",
        };
        if (resolved.IsDefault && resolved.IsDeprecated)
        {
            subtitleParts.Add("默认模型已弃用，建议更换");
        }
        else if (resolved.IsDeprecated && !string.IsNullOrWhiteSpace(resolved.DeprecatedNote))
        {
            subtitleParts.Add(resolved.DeprecatedNote);
        }
        else if (!resolved.IsEnabled && resolved.IsRecommended)
        {
            subtitleParts.Add("目录推荐");
        }
        else if (resolved.HasAnyUserOverride)
        {
            subtitleParts.Add("含自定义覆盖");
        }

        return new ListItem(editPage)
        {
            Section = resolved.IsEnabled ? "已启用" : "未启用",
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
            sb.Append("> **已弃用提醒**：");
            if (m.IsDefault)
            {
                sb.Append("该模型是当前服务商的默认模型，建议切换至较新的推荐模型。");
            }
            else
            {
                sb.Append("该模型已被厂商标记为弃用。");
            }

            if (!string.IsNullOrWhiteSpace(m.DeprecatedNote))
            {
                sb.Append(' ').Append(m.DeprecatedNote);
            }

            sb.Append("\n\n");
        }

        var statusLabel = m.IsDefault
            ? (m.IsDeprecated ? "默认（已弃用）" : "默认 · 已启用")
            : (m.IsEnabled ? "已启用" : (m.IsRecommended ? "未启用 · 目录推荐" : "未启用"));

        sb.Append("**模型 ID**：`").Append(m.Id).Append("`\n\n");
        sb.Append("**服务商**：").Append(cfg.DisplayName).Append(" · **状态**：").Append(statusLabel).Append("\n\n");
        sb.Append("| 参数 | 生效值 | 来源 |\n| :--- | :--- | :--- |\n");
        sb.Append("| 显示名称 | ").Append(m.DisplayName.Value).Append(" | ").Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.DisplayName.Source)).Append(" |\n");
        sb.Append("| 上下文窗口 | ").Append(m.ContextBadge).Append(" (").Append(m.ContextWindowTokens.Value.ToString("N0", CultureInfo.InvariantCulture)).Append(") | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.ContextWindowTokens.Source)).Append(" |\n");
        sb.Append("| 最大输出 | ").Append(m.MaxOutputBadge).Append(" (").Append(m.MaxOutputTokens.Value.ToString("N0", CultureInfo.InvariantCulture)).Append(") | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.MaxOutputTokens.Source)).Append(" |\n");
        sb.Append("| 视觉理解 | ").Append(m.SupportsVision.Value ? "支持" : "不支持").Append(" | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsVision.Source)).Append(" |\n");
        sb.Append("| 深度推理 | ").Append(m.SupportsReasoning.Value ? "支持" : "不支持").Append(" | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsReasoning.Source)).Append(" |\n");

        if (m.SupportsReasoning.Value)
        {
            var effortLabel = m.ReasoningEffort.Source == ModelValueSource.UserOverride
                ? ModelCatalogDisplayHelpers.GetReasoningLevelLabel(m.ReasoningEffort.Value)
                : $"自动（{ModelCatalogDisplayHelpers.GetReasoningLevelLabel(m.ReasoningEffort.Value)}）";
            var levelsText = m.SupportedReasoningLevels.Count > 0
                ? string.Join("/", m.SupportedReasoningLevels.Select(ModelCatalogDisplayHelpers.GetReasoningLevelLabel))
                : "默认";
            sb.Append("| 推理等级 | ").Append(effortLabel).Append(" · 支持：").Append(levelsText).Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.ReasoningEffort.Source)).Append(" |\n");
            sb.Append("| 推理映射 | ").Append(ModelCatalogDisplayHelpers.GetStrategyLabel(m.ReasoningStrategy)).Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsReasoning.Source)).Append(" |\n");
        }

        sb.Append("| 工具调用 | ").Append(m.SupportsToolCalling.Value ? "支持" : "不支持").Append(" | ")
            .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsToolCalling.Source)).Append(" |\n");

        if (m.SupportsTemperature.Value)
        {
            var tempText = m.Temperature.Value.HasValue
                ? m.Temperature.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)
                : "跟随全局";
            sb.Append("| 采样温度 | ").Append(tempText).Append(" | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.Temperature.Source)).Append(" |\n");
        }
        else
        {
            sb.Append("| 采样温度 | 不支持（模型限制） | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.SupportsTemperature.Source)).Append(" |\n");
        }

        if (m.Pricing.Value is { } price)
        {
            var cachedText = price.CachedInputPricePerMillionUsd.HasValue
                ? $" / 缓存 ${price.CachedInputPricePerMillionUsd.Value:0.####}"
                : string.Empty;
            sb.Append("| 参考单价 | 输入 $").Append(price.InputPricePerMillionUsd.ToString("0.####", CultureInfo.InvariantCulture))
                .Append(" / 输出 $").Append(price.OutputPricePerMillionUsd.ToString("0.####", CultureInfo.InvariantCulture))
                .Append(cachedText).Append(" (USD/1M) | ")
                .Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.Pricing.Source)).Append(" |\n");
        }
        else
        {
            sb.Append("| 参考单价 | 未配置 | ").Append(ModelCatalogDisplayHelpers.GetSourceLabel(m.Pricing.Source)).Append(" |\n");
        }

        if (!string.IsNullOrWhiteSpace(m.ReleasedAt))
        {
            sb.Append("\n发布日期：").Append(m.ReleasedAt);
        }

        var originLabel = m.IsBuiltInCatalogModel
            ? "内置目录模型"
            : (m.IsFromRemoteApi ? "远程接口拉取" : "用户手动添加");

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
                    Key = "能力与状态",
                    Data = new DetailsTags { Tags = rowTags },
                },
                new DetailsElement
                {
                    Key = "条目来源",
                    Data = new DetailsLink { Text = originLabel },
                },
                new DetailsElement
                {
                    Key = "目录版本",
                    Data = new DetailsLink { Text = $"v{m.CatalogVersion}（{ModelCatalogDisplayHelpers.GetLoadSourceLabel(m.CatalogSource)}）" },
                },
            ],
        };
    }

    private void RunRefreshCatalogAsync()
    {
        IsLoading = true;
        var status = new StatusMessage
        {
            Message = "正在刷新远程模型目录…",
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
                    Message = $"刷新模型目录异常：{ex.Message}",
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
            Message = $"正在从 {cfg.DisplayName} 拉取远程模型列表…",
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
                        Message = $"{cfg.DisplayName}：{result.Message}",
                        State = MessageState.Success,
                    }).Show();
                }
                else
                {
                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = $"获取模型列表失败：{result.Message}",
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
                    Message = $"获取模型列表异常：{ex.Message}",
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
            Message = $"正在测试 {modelId} 连通性…",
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
                    Message = $"测试异常：{ex.Message}",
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
                    Message = $"无法停用当前默认模型 {modelId}，请先将其他模型设为默认",
                    State = MessageState.Warning,
                }).Show();
                return;
            }

            var enabledCount = resolvedAll.Count(m => m.IsEnabled);
            if (enabledCount <= 1)
            {
                new ToastStatusMessage(new StatusMessage
                {
                    Message = "至少需要保留一个已启用的模型",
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
            Message = nextEnabled ? $"已启用模型 {modelId}" : $"已停用模型 {modelId}",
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
            Message = $"已将 {modelId} 设为 {cfg.DisplayName} 默认模型",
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
                Message = "内置目录模型不支持删除，可按 Ctrl+D 停用",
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
                Message = "至少需要保留一个已启用的模型，无法删除最后一个模型",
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
            Message = $"已删除模型 {modelId}",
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
