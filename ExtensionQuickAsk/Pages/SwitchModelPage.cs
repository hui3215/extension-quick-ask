using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Catalog;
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
        string? sessionId = null,
        string? filterProviderId = null,
        Action? onSwitched = null)
    {
        _services = services;
        _sessionId = sessionId;
        _filterProviderId = filterProviderId;
        _onSwitched = onSwitched;

        Id = $"quickask.switchmodel.{sessionId ?? "global"}";
        Name = sessionId is null ? "切换默认模型" : "切换当前会话模型";
        Title = sessionId is null ? "选择全局默认模型" : "切换当前会话 AI 模型";
        Icon = IconCatalog.SwitchModel;
        PlaceholderText = "搜索模型名称、ID 或 AI 平台，回车立即生效…";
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
                        tags.Add(new Tag("当前使用")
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
                        tags.Add(new Tag("未配密钥")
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
                    Title = resolved.DisplayName.Value,
                    Subtitle = $"{model} · 最大输出 {resolved.MaxOutputBadge}{(resolved.IsDeprecated ? " · 已弃用" : string.Empty)}",
                    Icon = IconCatalog.GetModelIcon(cfg, model),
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
