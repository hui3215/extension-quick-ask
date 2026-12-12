using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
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
        string? sessionId,
        string? filterProviderId = null,
        Action? onSwitched = null)
    {
        _services = services;
        _sessionId = sessionId;
        _filterProviderId = filterProviderId;
        _onSwitched = onSwitched;

        Id = sessionId is null
            ? $"quickask.switchmodel.global.{filterProviderId ?? "all"}"
            : $"quickask.switchmodel.session.{sessionId}";
        Name = sessionId is null ? "切换默认模型" : "切换当前会话模型";
        Title = sessionId is null ? "快捷切换默认 AI 模型" : "切换当前会话 AI 模型";
        Icon = IconCatalog.SwitchModel;
        PlaceholderText = "搜索模型名称或服务商…";
    }

    public override IListItem[] GetItems()
    {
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

            foreach (var modelInfo in cfg.GetEnabledModels())
            {
                var model = modelInfo.Id;
                var isCurrent = session is not null
                    ? string.Equals(session.ProviderId, cfg.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(session.Model, model, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(global.DefaultProviderId, cfg.ProviderId, StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(cfg.DefaultModel, model, StringComparison.OrdinalIgnoreCase);

                // Restrained row tags (<= 3) with Fluent 2 soft pill backgrounds
                var tags = new List<ITag>(3);
                if (isCurrent)
                {
                    tags.Add(new Tag("当前使用")
                    {
                        Foreground = IconCatalog.UnreadColor,
                        Background = IconCatalog.UnreadBackground,
                    });
                }
                else if (!cfg.HasApiKey)
                {
                    tags.Add(new Tag("未配密钥")
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    });
                }

                var ctxBadge = modelInfo.FormatContextBadge();
                if (!string.IsNullOrWhiteSpace(ctxBadge))
                {
                    tags.Add(new Tag(ctxBadge));
                }

                if (tags.Count < 3 && modelInfo.SupportsReasoning)
                {
                    tags.Add(new Tag("推理")
                    {
                        Icon = IconCatalog.ReasoningCapability,
                        Foreground = IconCatalog.PinnedColor,
                        Background = IconCatalog.PinnedBackground,
                    });
                }
                else if (tags.Count < 3 && modelInfo.SupportsVision)
                {
                    tags.Add(new Tag("视觉")
                    {
                        Icon = IconCatalog.VisionCapability,
                        Foreground = IconCatalog.StreamingColor,
                        Background = IconCatalog.StreamingBackground,
                    });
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
                        _services.SettingsManager.SetDefaultProvider(capturedProviderId);
                    }

                    _onSwitched?.Invoke();
                })
                {
                    Name = "选用此模型",
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = _sessionId is not null
                            ? $"当前会话已切换为 {capturedDisplay} / {capturedModel}"
                            : $"全局默认模型已切换为 {capturedDisplay} / {capturedModel}",
                        Result = CommandResult.GoBack(),
                    }),
                })
                {
                    Section = cfg.DisplayName,
                    Title = model,
                    Subtitle = $"{cfg.BaseUrl}{(modelInfo.SupportsVision ? " · 视觉" : string.Empty)}{(modelInfo.SupportsReasoning ? " · 推理" : string.Empty)}",
                    Icon = IconCatalog.GetProviderIcon(cfg.ProviderId),
                    Tags = [.. tags],
                });
            }
        }

        if (items.Count == 0)
        {
            items.Add(new ListItem(new ProviderConfigListPage(_services))
            {
                Title = "暂无已启用的 AI 服务商",
                Subtitle = "回车前往「模型与 API 配置」启用并配置至少一个平台",
                Icon = IconCatalog.ProviderConfig,
            });
        }

        return [.. items];
    }
}
