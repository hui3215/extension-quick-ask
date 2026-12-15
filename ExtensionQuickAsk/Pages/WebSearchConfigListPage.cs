using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class WebSearchConfigListPage : ListPage
{
    private readonly AppServices _services;

    public WebSearchConfigListPage(AppServices services)
    {
        _services = services;
        Id = "quickask.page.websearch";
        Name = "联网搜索引擎配置";
        Title = "联网搜索引擎配置 · Web Search";
        Icon = IconCatalog.WebSearch;
        AccentColor = IconCatalog.WebSearchAccent;
        PlaceholderText = "选择搜索引擎配置 API Key / 实例地址、设为默认或测试连通性…";
        ShowDetails = true;
    }

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var global = _services.SettingsManager.GetSnapshot();
        var activeEngineId = WebSearchEngineMetadata.NormalizeEngineId(global.WebSearchEngine);
        var configs = _services.Repository.GetAllWebSearchEngineConfigs();
        var cfgMap = new Dictionary<string, WebSearchEngineConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in configs)
        {
            cfgMap[c.EngineId] = c;
        }

        var items = new List<IListItem>(WebSearchEngineMetadata.AllEngines.Count + 2);

        foreach (var desc in WebSearchEngineMetadata.AllEngines)
        {
            var cfg = cfgMap.TryGetValue(desc.EngineId, out var found)
                ? found
                : WebSearchEngineMetadata.CreateDefaultConfig(desc.EngineId);
            var isDefault = string.Equals(desc.EngineId, activeEngineId, StringComparison.OrdinalIgnoreCase);

            var tags = new List<ITag>(3);
            if (isDefault)
            {
                tags.Add(IconCatalog.CreateDefaultTag());
            }

            if (desc.IsFreeZeroKey)
            {
                tags.Add(IconCatalog.CreateSemanticTag("免 Key", IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground));
            }
            else if (desc.RequiresApiKey)
            {
                if (cfg.HasApiKey)
                {
                    tags.Add(IconCatalog.CreateSemanticTag("已配密钥", IconCatalog.UnreadColor, IconCatalog.UnreadBackground));
                }
                else
                {
                    tags.Add(new Tag("未配密钥")
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    });
                }
            }
            else if (desc.RequiresBaseUrl)
            {
                var hasUrl = !string.IsNullOrWhiteSpace(cfg.BaseUrl) && Uri.TryCreate(cfg.BaseUrl.Trim(), UriKind.Absolute, out _);
                tags.Add(hasUrl
                    ? IconCatalog.CreateSemanticTag("自建实例", IconCatalog.PinnedColor, IconCatalog.PinnedBackground)
                    : new Tag("需配地址")
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    });
            }

            var effectiveEndpoint = !string.IsNullOrWhiteSpace(cfg.BaseUrl) ? cfg.BaseUrl : desc.DefaultBaseUrl;
            var keyStatus = desc.IsFreeZeroKey
                ? "无需 API Key（开箱即用）"
                : cfg.HasApiKey
                    ? $"已通过 Windows DPAPI 安全加密保存（`{cfg.ApiKeyHint ?? "••••"}`）"
                    : desc.RequiresApiKey
                        ? "尚未配置 API Key"
                        : "可选（未设置）";

            var body = new StringBuilder();
            body.Append(desc.Description).Append("\n\n");
            if (!string.IsNullOrWhiteSpace(effectiveEndpoint))
            {
                body.Append("- **端点地址**：`").Append(effectiveEndpoint).Append("`\n");
            }

            body.Append("- **密钥状态**：").Append(keyStatus).Append('\n');
            body.Append("- **工具开关**：").Append(global.EnableWebSearchToolsInChat ? $"全局已启用 · 默认返回 {global.WebSearchMaxResults} 条" : "全局已关闭（`/web` 可单次触发）");

            var capturedId = desc.EngineId;
            var capturedShort = desc.ShortName;
            var formPage = new WebSearchConfigFormPage(_services, capturedId, () => RaiseItemsChanged());

            var moreCommands = new List<IContextItem>
            {
                new CommandContextItem(new AnonymousCommand(() =>
                {
                    _services.SettingsManager.SetWebSearchEngine(capturedId);
                    RaiseItemsChanged();
                })
                {
                    Name = "设为默认搜索引擎",
                    Icon = IconCatalog.CheckMark,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已将「{capturedShort}」设为默认联网搜索引擎",
                        Result = CommandResult.KeepOpen(),
                    }),
                })
                {
                    Title = "设为默认搜索引擎",
                    Subtitle = $"后续 AI 联网搜索将默认使用 {capturedShort}",
                },
                new CommandContextItem(new AnonymousCommand(() => RunQuickSearchTest(capturedId))
                {
                    Name = "测试搜索连通性",
                    Icon = IconCatalog.TestConnection,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "测试搜索连通性",
                    Subtitle = "发送真实轻量搜索查询并检查返回结果与耗时",
                    RequestedShortcut = KeyboardShortcuts.TestConnection,
                },
                new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
                {
                    Title = "打开全局扩展设置",
                    Subtitle = "调整联网工具总开关、返回条数与 HTTP 代理",
                    Icon = IconCatalog.Settings,
                },
            };

            var engineIcon = IconCatalog.GetWebSearchEngineIcon(desc.EngineId);
            items.Add(new ListItem(formPage)
            {
                Section = desc.IsFreeZeroKey ? "免 Key 免费引擎（开箱即用）" : "专业搜索 API / 自建引擎",
                Title = desc.DisplayName,
                Subtitle = desc.Subtitle,
                Icon = engineIcon,
                Tags = [.. tags],
                Details = new Details
                {
                    Title = desc.DisplayName,
                    HeroImage = engineIcon,
                    Body = body.ToString(),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "引擎状态",
                            Data = new DetailsTags { Tags = [.. tags] },
                        },
                    ],
                },
                MoreCommands = [.. moreCommands],
            });
        }

        items.Add(new ListItem(_services.SettingsManager.Settings.SettingsPage)
        {
            Section = "全局设置",
            Title = "打开全局扩展设置（开关 / 返回条数 / HTTP 代理）",
            Subtitle = global.EnableWebSearchToolsInChat
                ? $"联网工具全局已开启 · 默认返回 {global.WebSearchMaxResults} 条"
                : "联网工具全局已关闭（仍可通过 /web 单次触发）",
            Icon = IconCatalog.Settings,
        });

        return [.. items];
    }

    private void RunQuickSearchTest(string engineId)
    {
        var desc = WebSearchEngineMetadata.GetDescriptor(engineId);
        var statusMsg = new StatusMessage
        {
            Message = $"正在测试联网搜索引擎「{desc.ShortName}」连通性…",
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var cfg = _services.Repository.GetWebSearchEngineConfig(engineId);
                var apiKey = !string.IsNullOrWhiteSpace(cfg.EncryptedApiKey)
                    ? _services.SecretProtector.Unprotect(cfg.EncryptedApiKey)
                    : string.Empty;
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var result = await _services.WebSearchService.TestEngineAsync(
                    cfg,
                    apiKey,
                    _services.SettingsManager.GetSnapshot(),
                    _services.Repository,
                    cts.Token).ConfigureAwait(false);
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
                    Message = $"搜索测试异常：{ex.Message}",
                    State = MessageState.Error,
                }).Show();
            }
        });
    }
}
