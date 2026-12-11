using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ProviderModelsPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly string _providerId;
    private readonly Action? _onChanged;

    public ProviderModelsPage(AppServices services, string providerId, Action? onChanged = null)
    {
        _services = services;
        _providerId = AiProviderMetadata.ParseProviderId(providerId).ToProviderId();
        _onChanged = onChanged;

        var cfg = _services.Repository.GetProviderConfig(_providerId);
        Id = $"quickask.provider.models.{_providerId}";
        Name = $"管理 {cfg.DisplayName} 模型列表";
        Title = $"模型列表 · {cfg.DisplayName}";
        Icon = IconCatalog.GetProviderIcon(_providerId);
        PlaceholderText = "搜索模型名称或能力（如 视觉 / 推理 / 已启用），按 Ctrl+R 自动获取远程列表…";
        ShowDetails = true;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        var models = cfg.GetEffectiveModels();
        var query = SearchText?.Trim() ?? string.Empty;

        var filtered = string.IsNullOrWhiteSpace(query)
            ? models
            : models.Where(m =>
                m.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                m.FormatContextBadge().Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (m.SupportsVision && "视觉 vision".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                (m.SupportsReasoning && "推理 reasoning".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                (m.Enabled && "已启用".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                (!m.Enabled && "已停用".Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        var enabledCount = models.Count(m => m.Enabled);
        var items = new List<IListItem>(filtered.Count + 2);

        if (string.IsNullOrWhiteSpace(query))
        {
            items.Add(new ListItem(new AnonymousCommand(RunFetchModelsAsync)
            {
                Name = "自动获取模型列表",
                Icon = IconCatalog.SyncModels,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "自动获取远程模型列表",
                Subtitle = $"从 {cfg.BaseUrl} 自动拉取可用模型（当前共 {models.Count} 个，已启用 {enabledCount} 个）",
                Icon = IconCatalog.SyncModels,
                Tags = [new Tag("Ctrl+R")],
            });

            items.Add(new ListItem(new EditModelFormPage(_services, _providerId, originalModelId: null, onSaved: NotifyChanged))
            {
                Title = "手动添加模型",
                Subtitle = "自定义模型名称、上下文窗口（如 500K）与视觉/推理能力标记",
                Icon = IconCatalog.NewSession,
            });
        }

        foreach (var model in filtered)
        {
            items.Add(BuildModelListItem(cfg, model));
        }

        return [.. items];
    }

    private ListItem BuildModelListItem(ProviderConfig cfg, AiModelInfo model)
    {
        var isDefault = string.Equals(cfg.DefaultModel, model.Id, StringComparison.OrdinalIgnoreCase);
        var ctxBadge = model.FormatContextBadge();

        var tags = new List<ITag>();
        if (!string.IsNullOrWhiteSpace(ctxBadge))
        {
            tags.Add(new Tag(ctxBadge)
            {
                ToolTip = $"上下文窗口约 {model.ContextWindowTokens:N0} tokens",
            });
        }

        if (model.SupportsVision)
        {
            tags.Add(new Tag("视觉")
            {
                Icon = IconCatalog.VisionCapability,
                Foreground = IconCatalog.StreamingColor,
                ToolTip = "支持图片与多模态理解",
            });
        }

        if (model.SupportsReasoning)
        {
            tags.Add(new Tag("推理")
            {
                Icon = IconCatalog.ReasoningCapability,
                Foreground = IconCatalog.PinnedColor,
                ToolTip = "支持深度思考 / 推理链输出",
            });
        }

        if (isDefault)
        {
            tags.Add(new Tag("默认")
            {
                Foreground = IconCatalog.PinnedColor,
            });
        }

        tags.Add(new Tag(model.Enabled ? "已启用" : "已停用")
        {
            Icon = IconCatalog.ToggleEnabled,
            Foreground = model.Enabled ? IconCatalog.UnreadColor : IconCatalog.MutedColor,
        });

        var capturedModelId = model.Id;
        var toggleCmd = new AnonymousCommand(() => ToggleModelEnabled(capturedModelId))
        {
            Name = model.Enabled ? "停用此模型" : "启用此模型",
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = model.Enabled ? $"已停用模型 {capturedModelId}" : $"已启用模型 {capturedModelId}",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var testCmd = new AnonymousCommand(() => RunTestSingleModel(capturedModelId))
        {
            Name = "测试此模型连通性",
            Icon = IconCatalog.TestConnection,
            Result = CommandResult.KeepOpen(),
        };

        var editPage = new EditModelFormPage(_services, _providerId, capturedModelId, NotifyChanged);

        var setDefaultCmd = new AnonymousCommand(() => SetDefaultModel(capturedModelId))
        {
            Name = "设为平台默认模型",
            Icon = IconCatalog.CheckMark,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已将 {capturedModelId} 设为 {cfg.DisplayName} 默认模型",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var deleteCmd = new AnonymousCommand(null)
        {
            Name = "删除模型",
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = $"确认移除模型「{capturedModelId}」？",
                Description = "将从本地列表中删除该模型条目（可随时重新自动拉取或手动添加）。",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() => DeleteModel(capturedModelId))
                {
                    Name = "确认移除",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已移除模型 {capturedModelId}",
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        var capDesc = new List<string>();
        if (!string.IsNullOrWhiteSpace(ctxBadge))
        {
            capDesc.Add($"上下文 {ctxBadge}");
        }

        if (model.SupportsVision)
        {
            capDesc.Add("视觉");
        }

        if (model.SupportsReasoning)
        {
            capDesc.Add("推理");
        }

        var subtitle = $"回车：{(model.Enabled ? "停用" : "启用")} · Ctrl+T 测试连通 · Ctrl+E 编辑 · Ctrl+Enter 设为默认";

        return new ListItem(toggleCmd)
        {
            Title = model.Id,
            Subtitle = subtitle,
            Icon = IconCatalog.GetProviderIcon(_providerId),
            Tags = [.. tags],
            Details = new Details
            {
                Title = model.Id,
                HeroImage = IconCatalog.GetProviderIcon(_providerId),
                Body = $"**平台**：{cfg.DisplayName}\n\n**状态**：{(model.Enabled ? "已启用" : "已停用")}{(isDefault ? "（平台默认）" : string.Empty)}\n\n**能力概览**：{(capDesc.Count > 0 ? string.Join(" · ", capDesc) : "标准文本对话")}",
                Size = ContentSize.Small,
                Metadata =
                [
                    new DetailsElement
                    {
                        Key = "上下文窗口",
                        Data = new DetailsLink { Text = $"{ctxBadge} ({model.ContextWindowTokens:N0} tokens)" },
                    },
                    new DetailsElement
                    {
                        Key = "Base URL",
                        Data = new DetailsLink { Text = cfg.BaseUrl },
                    },
                ],
            },
            MoreCommands =
            [
                new CommandContextItem(testCmd)
                {
                    Title = "测试此模型连通性",
                    Subtitle = $"向 {capturedModelId} 发送轻量探测请求",
                    Icon = IconCatalog.TestConnection,
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.T),
                },
                new CommandContextItem(editPage)
                {
                    Title = "编辑模型参数（上下文 / 视觉 / 推理）",
                    Icon = IconCatalog.Edit,
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.E),
                },
                new CommandContextItem(toggleCmd)
                {
                    Title = model.Enabled ? "停用此模型" : "启用此模型",
                    Icon = IconCatalog.ToggleEnabled,
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.D),
                },
                new CommandContextItem(setDefaultCmd)
                {
                    Title = "设为该平台默认模型",
                    Icon = IconCatalog.CheckMark,
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.Enter),
                },
                new CommandContextItem(new AnonymousCommand(RunFetchModelsAsync)
                {
                    Name = "重新自动获取远程模型列表",
                    Icon = IconCatalog.SyncModels,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "自动获取远程模型列表",
                    Icon = IconCatalog.SyncModels,
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.R),
                },
                new Separator(),
                new CommandContextItem(deleteCmd)
                {
                    Title = "从列表移除此模型",
                    Icon = IconCatalog.Delete,
                    IsCritical = true,
                },
            ],
        };
    }

    private void RunFetchModelsAsync()
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        IsLoading = true;
        var status = new StatusMessage
        {
            Message = $"正在从 {cfg.DisplayName} 自动获取模型列表…",
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(status, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var apiKey = _services.SecretProtector.Unprotect(cfg.EncryptedApiKey ?? string.Empty);
                var provider = _services.ProviderFactory.GetProvider(_providerId);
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
                var provider = _services.ProviderFactory.GetProvider(_providerId);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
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
        var models = cfg.GetEffectiveModels().ToList();
        var target = models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        target.Enabled = !target.Enabled;
        cfg.Models = models;
        cfg.SyncPresetsFromModels();
        _services.Repository.SaveProviderConfig(cfg);
        NotifyChanged();
    }

    private void SetDefaultModel(string modelId)
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        var models = cfg.GetEffectiveModels().ToList();
        var target = models.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
        if (target is not null)
        {
            target.Enabled = true;
        }

        cfg.DefaultModel = modelId;
        cfg.Models = models;
        cfg.SyncPresetsFromModels();
        _services.Repository.SaveProviderConfig(cfg);
        NotifyChanged();
    }

    private void DeleteModel(string modelId)
    {
        var cfg = _services.Repository.GetProviderConfig(_providerId);
        var models = cfg.GetEffectiveModels()
            .Where(m => !string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        cfg.Models = models;
        cfg.SyncPresetsFromModels();
        if (string.Equals(cfg.DefaultModel, modelId, StringComparison.OrdinalIgnoreCase) && models.Count > 0)
        {
            cfg.DefaultModel = models[0].Id;
        }

        _services.Repository.SaveProviderConfig(cfg);
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        RaiseItemsChanged();
        _onChanged?.Invoke();
    }
}
