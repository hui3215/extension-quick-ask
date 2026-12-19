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
        Name = "配置 AI 服务商与模型";
        Title = "模型与 API 配置";
        Icon = IconCatalog.ProviderConfig;
        PlaceholderText = "选择 AI 平台配置密钥与模型，或添加自定义服务商与快捷模板…";
        ShowDetails = true;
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
                tags.Add(new Tag("未配密钥")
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

            var formPage = new ProviderConfigFormPage(_services, cfg.ProviderId, () => RaiseItemsChanged());
            var modelsPage = new ProviderModelsPage(_services, cfg.ProviderId, () => RaiseItemsChanged());
            var keyStatusText = cfg.HasApiKey
                ? $"已安全加密保存 ({cfg.ApiKeyHint ?? "••••"})"
                : (IsLikelyLocalUrl(cfg.BaseUrl) ? "本地免密钥端点" : "尚未配置");

            var resolvedModels = _services.ModelCatalog.ResolveProviderModels(cfg, global);
            var enabledModelsCount = resolvedModels.Count(m => m.IsEnabled);
            var defaultModelInfo = resolvedModels.FirstOrDefault(m => m.IsDefault);

            var protocolDisplay = ProviderProtocols.GetDisplayName(cfg.Protocol, cfg.ProviderId);
            var protocolShort = ProviderProtocols.GetShortLabel(cfg.Protocol, cfg.ProviderId);
            var endpointPreview = ProviderProtocols.ResolveEndpointPreview(cfg.Protocol, cfg.BaseUrl, cfg.DefaultModel, cfg.ProviderId);
            Uri.TryCreate(cfg.BaseUrl?.Trim(), UriKind.Absolute, out var detailTargetUri);
            var proxyInfo = NetworkProxyResolver.ResolveEffectiveProxy(cfg.ProxyUrl, global.HttpProxy, detailTargetUri);

            var detailsBody = new StringBuilder();
            detailsBody.Append("**API 格式**：").Append(protocolDisplay).Append("\n\n");
            detailsBody.Append("**Base URL**：`").Append(cfg.BaseUrl).Append("`\n\n");
            detailsBody.Append("**请求端点**：`POST ").Append(endpointPreview).Append("`\n\n");
            detailsBody.Append("**网络代理**：").Append(proxyInfo.DisplayLabel).Append("\n\n");
            detailsBody.Append("**默认模型**：`").Append(cfg.DefaultModel).Append("`\n\n");
            if (defaultModelInfo?.IsDeprecated == true)
            {
                detailsBody.Append("> **弃用提醒**：当前默认模型已被标为弃用");
                if (!string.IsNullOrWhiteSpace(defaultModelInfo.DeprecatedNote))
                {
                    detailsBody.Append('（').Append(defaultModelInfo.DeprecatedNote).Append('）');
                }

                detailsBody.Append("\n\n");
            }

            if (!string.IsNullOrWhiteSpace(cfg.Alias))
            {
                detailsBody.Append("**快捷路由**：`").Append('@').Append(cfg.Alias).Append(" 你的问题`\n\n");
            }

            detailsBody.Append("**API Key 状态**：").Append(keyStatusText).Append("\n\n");
            detailsBody.Append("**模型列表**（已启用 ").Append(enabledModelsCount).Append(" / 共 ").Append(resolvedModels.Count).Append(" 个）：\n");
            foreach (var m in resolvedModels.OrderByDescending(x => x.IsDefault).ThenByDescending(x => x.IsEnabled).Take(10))
            {
                var badges = m.ContextBadge;
                if (m.SupportsVision.Value)
                {
                    badges += " · 视觉";
                }

                if (m.SupportsReasoning.Value)
                {
                    badges += " · 推理";
                }

                if (m.IsDeprecated)
                {
                    badges += " · 已弃用";
                }

                detailsBody.Append("- `").Append(m.Id).Append("` (").Append(badges).Append(m.IsEnabled ? ")\n" : " · 未启用)\n");
            }

            var capturedProviderId = cfg.ProviderId;
            var capturedDisplayName = cfg.DisplayName;
            var moreCommands = new List<IContextItem>
            {
                new CommandContextItem(modelsPage)
                {
                    Title = $"管理模型列表（{enabledModelsCount}/{resolvedModels.Count} 已启用）",
                    Subtitle = "查看与配置上下文、推理等级、视觉能力与启停开关",
                    Icon = IconCatalog.ModelList,
                    RequestedShortcut = KeyboardShortcuts.SwitchModel,
                },
                new CommandContextItem(new AnonymousCommand(RunRefreshCatalog)
                {
                    Name = "刷新模型目录",
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "刷新模型目录",
                    Subtitle = $"更新远程模型目录快照（当前 v{_services.ModelCatalog.CurrentCatalog.CatalogVersion}）",
                    Icon = IconCatalog.Regenerate,
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                },
                new CommandContextItem(new AnonymousCommand(() => RunFetchProviderModels(capturedProviderId))
                {
                    Name = "从远程接口拉取模型",
                    Icon = IconCatalog.SyncModels,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "从远程接口拉取模型",
                    Subtitle = "从服务商 /models 接口拉取可用模型列表",
                    Icon = IconCatalog.SyncModels,
                },
                new CommandContextItem(new AnonymousCommand(() => RunQuickConnectivityTest(capturedProviderId))
                {
                    Name = "测试 API 连通性",
                    Icon = IconCatalog.TestConnection,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "测试 API 连通性",
                    Subtitle = "发送轻量探测请求并诊断 401/404/429/超时",
                    RequestedShortcut = KeyboardShortcuts.TestConnection,
                },
                new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.SettingsManager.SetDefaultProvider(capturedProviderId, capturedDisplayName);
                    RaiseItemsChanged();
                })
                {
                    Name = "设为默认服务商",
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已将 {capturedDisplayName} 设为默认服务商",
                        Result = CommandResult.KeepOpen(),
                    }),
                })
                {
                    Title = "设为默认服务商",
                    Subtitle = $"快速提问与新建会话将默认使用 {cfg.DefaultModel}",
                },
                new CommandContextItem(addCustomPage)
                {
                    Title = "添加自定义服务商",
                    Icon = IconCatalog.NewSession,
                    RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
                },
            };

            if (cfg.IsCustom)
            {
                moreCommands.Add(new Separator());
                moreCommands.Add(new CommandContextItem(new AnonymousCommand(null)
                {
                    Name = "删除自定义服务商",
                    Icon = IconCatalog.Delete,
                    Result = CommandResult.Confirm(new ConfirmationArgs
                    {
                        Title = $"确认删除自定义服务商「{capturedDisplayName}」？",
                        Description = "将永久移除该自定义服务商配置与密钥（历史对话记录保留）。",
                        IsPrimaryCommandCritical = true,
                        PrimaryCommand = new AnonymousCommand(() =>
                        {
                            _services.Repository.DeleteCustomProvider(capturedProviderId);
                            _services.InvalidateQuickAskMetadataCache();
                            RaiseItemsChanged();
                        })
                        {
                            Name = "确认删除",
                            Result = CommandResult.ShowToast(new ToastArgs
                            {
                                Message = $"已删除自定义服务商「{capturedDisplayName}」",
                                Result = CommandResult.KeepOpen(),
                            }),
                        },
                    }),
                })
                {
                    Title = "删除此自定义服务商",
                    Icon = IconCatalog.Delete,
                    IsCritical = true,
                    RequestedShortcut = KeyboardShortcuts.DeleteSession,
                });
            }

            items.Add(new ListItem(formPage)
            {
                Section = cfg.IsCustom ? "自定义服务商" : "内置 AI 服务商",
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
                            Key = "平台状态",
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                        new DetailsElement
                        {
                            Key = "API 格式",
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
            Section = "扩展设置与工具管理",
            Title = "AI 工具管理（Tools）",
            Subtitle = $"已启用 {enabledToolsCount}/{totalToolsCount} 个工具 · 独立开关与配置 web_search / fetch_webpage / Todo 工具",
            Icon = IconCatalog.Tools,
            Tags =
            [
                IconCatalog.CreateSemanticTag(
                    $"{enabledToolsCount}/{totalToolsCount} 启用",
                    enabledToolsCount > 0 ? IconCatalog.UnreadColor : IconCatalog.MutedColor,
                    enabledToolsCount > 0 ? IconCatalog.UnreadBackground : IconCatalog.MutedBackground),
                IconCatalog.CreateSemanticTag(
                    global.EnableWebSearchToolsInChat ? WebSearchEngineMetadata.GetShortName(global.WebSearchEngine) : "联网关闭",
                    global.EnableWebSearchToolsInChat ? IconCatalog.WebSearchAccent : IconCatalog.MutedColor,
                    global.EnableWebSearchToolsInChat ? IconCatalog.StreamingBackground : IconCatalog.MutedBackground),
            ],
            Details = new Details
            {
                Title = "AI 工具管理（Function Calling）",
                Body = $"集中查看全部 **{totalToolsCount}** 个内置 AI Tool，支持单个工具启用/停用（`Ctrl+D`）、按分组批量开关，以及针对 `web_search`（8 种搜索引擎与 DPAPI 密钥）、`fetch_webpage`（字数/超时/SSRF 防护）和 Todo 工具的参数配置。\n\n- **当前已启用**：{enabledToolsCount} / {totalToolsCount}\n- **默认搜索引擎**：{WebSearchEngineMetadata.GetDisplayName(global.WebSearchEngine)}",
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(new WebSearchConfigListPage(_services))
                {
                    Title = $"直达联网搜索引擎与 API Key 配置（{WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)}）",
                    Icon = IconCatalog.WebSearch,
                },
            ],
        });

        items.Add(new ListItem(addCustomPage)
        {
            Section = "扩展设置与工具管理",
            Title = "添加自定义服务商（Ollama / OpenRouter / 兼容网关）",
            Subtitle = "无限添加本地模型、聚合路由或私有网关，支持 @别名与自定义 Headers",
            Icon = IconCatalog.NewSession,
        });

        items.Add(new ListItem(templatesPage)
        {
            Section = "扩展设置与工具管理",
            Title = "管理快捷提示词模板库（Slash Commands）",
            Subtitle = "自定义 /pr /sql /commit 等斜杠指令与专属模型绑定",
            Icon = IconCatalog.TemplateSlash,
        });

        var catalogVer = _services.ModelCatalog.CurrentCatalog.CatalogVersion;
        var catalogSrc = ModelCatalogDisplayHelpers.GetLoadSourceLabel(_services.ModelCatalog.CurrentSource);
        items.Add(new ListItem(new AnonymousCommand(RunRefreshCatalog)
        {
            Name = "刷新模型目录",
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.KeepOpen(),
        })
        {
            Section = "全局偏好",
            Title = "刷新模型目录",
            Subtitle = $"当前版本 v{catalogVer} · 来源：{catalogSrc} · 强制检查远程更新",
            Icon = IconCatalog.Regenerate,
            Tags = [new Tag($"v{catalogVer}") { Background = IconCatalog.MutedBackground }],
            MoreCommands =
            [
                new CommandContextItem(new AnonymousCommand(RunRefreshCatalog)
                {
                    Name = "立即刷新模型目录",
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "刷新模型目录",
                    Icon = IconCatalog.Regenerate,
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                },
            ],
        });

        items.Add(new ListItem(new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () => RaiseItemsChanged()))
        {
            Section = "全局偏好",
            Title = "快速切换默认模型",
            Subtitle = "在所有已启用平台的预设模型间一键切换全局主力模型",
            Icon = IconCatalog.SwitchModel,
        });

        items.Add(new ListItem(new TokenUsageStatsPage(_services))
        {
            Section = "全局偏好",
            Title = "AI Token 用量统计",
            Subtitle = "直达可视化统计看板：活跃度热力图、缓存命中率与多模型每日趋势",
            Icon = IconCatalog.TokenStats,
        });

        items.Add(new ListItem(_services.SettingsManager.Settings.SettingsPage)
        {
            Section = "全局偏好",
            Title = "打开全局扩展设置",
            Subtitle = "System Prompt、代理、Mermaid 隐私模式、通知策略与复制自动隐藏",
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
            Message = $"正在测试 {cfg.DisplayName} ({cfg.DefaultModel}) 连通性…",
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
                    Message = $"测试异常：{ex.Message}",
                    State = MessageState.Error,
                }).Show();
            }
        });
    }

    private void RunRefreshCatalog()
    {
        var statusMsg = new StatusMessage
        {
            Message = "正在刷新远程模型目录…",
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
                    Message = $"刷新模型目录异常：{ex.Message}",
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
            Message = $"正在自动获取 {cfg.DisplayName} 模型列表…",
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
                    Message = result.Success ? $"{cfg.DisplayName}：{result.Message}" : $"获取失败：{result.Message}",
                    State = result.Success ? MessageState.Success : MessageState.Error,
                }).Show();
            }
            catch (Exception ex)
            {
                ExtensionHost.HideStatus(statusMsg);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = $"获取模型列表异常：{ex.Message}",
                    State = MessageState.Error,
                }).Show();
            }
        });
    }
}
