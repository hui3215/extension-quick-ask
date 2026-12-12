using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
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
        PlaceholderText = "选择 AI 平台配置 API Key、Base URL 与模型预设…";
        ShowDetails = true;
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var global = _services.SettingsManager.GetSnapshot();
        var configs = _services.Repository.GetAllProviderConfigs();
        var items = new List<IListItem>(configs.Count + 2);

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
            else if (!cfg.HasApiKey)
            {
                tags.Add(new Tag("未配密钥")
                {
                    Foreground = IconCatalog.PausedColor,
                    Background = IconCatalog.PausedBackground,
                });
            }

            tags.Add(IconCatalog.CreateModelTag(cfg.ProviderId, cfg.DefaultModel));

            var formPage = new ProviderConfigFormPage(_services, cfg.ProviderId, () => RaiseItemsChanged());
            var modelsPage = new ProviderModelsPage(_services, cfg.ProviderId, () => RaiseItemsChanged());
            var keyStatusText = cfg.HasApiKey
                ? $"已安全加密保存 ({cfg.ApiKeyHint ?? "••••"})"
                : "尚未配置（本地 Ollama 等无需密钥的中转可直接留空）";

            var effectiveModels = cfg.GetEffectiveModels();
            var enabledModelsCount = effectiveModels.Count(m => m.Enabled);

            var detailsBody = new StringBuilder();
            detailsBody.Append("**Base URL**：`").Append(cfg.BaseUrl).Append("`\n\n");
            detailsBody.Append("**默认模型**：`").Append(cfg.DefaultModel).Append("`\n\n");
            detailsBody.Append("**API Key 状态**：").Append(keyStatusText).Append("\n\n");
            detailsBody.Append("**模型列表**（共 ").Append(effectiveModels.Count).Append(" 个，已启用 ").Append(enabledModelsCount).Append(" 个）：\n");
            foreach (var m in effectiveModels.Take(10))
            {
                var badges = m.FormatContextBadge();
                if (m.SupportsVision)
                {
                    badges += " · 视觉";
                }

                if (m.SupportsReasoning)
                {
                    badges += " · 推理";
                }

                detailsBody.Append("- `").Append(m.Id).Append("` (").Append(badges).Append(m.Enabled ? ")\n" : " · 已停用)\n");
            }

            var moreCommands = new List<IContextItem>
            {
                new CommandContextItem(modelsPage)
                {
                    Title = $"管理模型列表（{enabledModelsCount}/{effectiveModels.Count} 已启用）",
                    Subtitle = "拉取远程模型、编辑上下文长度与视觉/推理能力",
                    Icon = IconCatalog.ModelList,
                    RequestedShortcut = KeyboardShortcuts.SwitchModel,
                },
                new CommandContextItem(new AnonymousCommand(() => RunFetchProviderModels(cfg.ProviderId))
                {
                    Name = "自动获取模型列表",
                    Icon = IconCatalog.SyncModels,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "自动获取远程模型列表",
                    Subtitle = "从接口拉取该平台可用模型并识别上下文与能力",
                    RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
                },
                new CommandContextItem(new AnonymousCommand(() => RunQuickConnectivityTest(cfg.ProviderId))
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
                    _services.SettingsManager.SetDefaultProvider(cfg.ProviderId);
                    RaiseItemsChanged();
                })
                {
                    Name = "设为默认服务商",
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已将 {cfg.DisplayName} 设为默认服务商",
                        Result = CommandResult.KeepOpen(),
                    }),
                })
                {
                    Title = "设为默认服务商",
                    Subtitle = $"快速提问与新建会话将默认使用 {cfg.DefaultModel}",
                },
            };

            items.Add(new ListItem(formPage)
            {
                Section = "AI 服务商",
                Title = cfg.DisplayName,
                Subtitle = $"{cfg.DefaultModel} · {cfg.BaseUrl}",
                Icon = IconCatalog.GetProviderIcon(cfg.ProviderId),
                Tags = [.. tags],
                Details = new Details
                {
                    Title = cfg.DisplayName,
                    Body = detailsBody.ToString(),
                    HeroImage = IconCatalog.GetProviderIcon(cfg.ProviderId),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "平台状态",
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                    ],
                },
                MoreCommands = [.. moreCommands],
            });
        }

        items.Add(new ListItem(new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () => RaiseItemsChanged()))
        {
            Section = "全局偏好",
            Title = "快速切换默认模型",
            Subtitle = "在所有已启用平台的预设模型间一键切换全局主力模型",
            Icon = IconCatalog.SwitchModel,
        });

        items.Add(new ListItem(_services.SettingsManager.Settings.SettingsPage)
        {
            Section = "全局偏好",
            Title = "打开全局扩展设置",
            Subtitle = "System Prompt、Temperature、代理、复制自动隐藏与思考链折叠",
            Icon = IconCatalog.Settings,
        });

        return [.. items];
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
                var provider = _services.ProviderFactory.GetProvider(cfg.ProviderId);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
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
                var provider = _services.ProviderFactory.GetProvider(cfg.ProviderId);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                var result = await provider.FetchModelsAsync(cfg, apiKey, _services.SettingsManager.GetSnapshot(), cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(statusMsg);

                if (result.Success && result.Models.Count > 0)
                {
                    var latest = _services.Repository.GetProviderConfig(providerId);
                    latest.MergeFetchedModels(result.Models);
                    _services.Repository.SaveProviderConfig(latest);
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
