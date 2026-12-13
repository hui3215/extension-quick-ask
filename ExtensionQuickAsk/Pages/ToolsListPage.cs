using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ToolsListPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly Action? _onChanged;
    private readonly ToolsListFilters _filters;

    public ToolsListPage(AppServices services, Action? onChanged = null)
    {
        _services = services;
        _onChanged = onChanged;

        Id = "quickask.page.tools";
        Name = "AI 工具管理（Tools）";
        Title = "AI 工具管理 · Tools";
        Icon = IconCatalog.Tools;
        AccentColor = IconCatalog.WebSearchAccent;
        PlaceholderText = "搜索工具名称 / 分组 / 只读 / 已停用 · Enter 配置 · Ctrl+D 快速启停…";
        ShowDetails = true;

        _filters = new ToolsListFilters();
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
        var global = _services.SettingsManager.GetSnapshot();
        var storedConfigs = _services.Repository.GetAllAiToolConfigs();
        var configMap = new Dictionary<string, AiToolConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var cfg in storedConfigs)
        {
            configMap[cfg.ToolId] = cfg;
        }

        var (enabledCount, totalCount) = AiToolRegistry.CountEffectiveEnabled(storedConfigs, global);
        var query = SearchText?.Trim() ?? string.Empty;
        var filterId = _filters.CurrentFilterId ?? "all";

        var items = new List<IListItem>(AiToolRegistry.AllTools.Count + 3);

        // Show overview & quick global controls when not actively searching
        if (string.IsNullOrWhiteSpace(query) && string.Equals(filterId, "all", StringComparison.Ordinal))
        {
            items.Add(BuildOverviewItem(global, enabledCount, totalCount));
        }

        foreach (var desc in AiToolRegistry.AllTools)
        {
            var cfg = configMap.TryGetValue(desc.ToolId, out var found)
                ? found
                : AiToolRegistry.CreateDefaultConfig(desc.ToolId);
            var groupGlobalEnabled = AiToolRegistry.IsGroupGloballyEnabled(desc.GroupId, global);
            var effectiveEnabled = groupGlobalEnabled && cfg.Enabled;

            if (!MatchesFilter(desc, effectiveEnabled, filterId))
            {
                continue;
            }

            if (!MatchesQuery(desc, effectiveEnabled, query))
            {
                continue;
            }

            items.Add(BuildToolListItem(desc, cfg, global, groupGlobalEnabled, effectiveEnabled));
        }

        if (items.Count == 0)
        {
            items.Add(new ListItem(new AnonymousCommand(() =>
            {
                SetSearchNoUpdate(string.Empty);
                _filters.CurrentFilterId = "all";
                RaiseItemsChanged();
            })
            {
                Name = "重置筛选条件",
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "没有匹配的 AI 工具",
                Subtitle = "按 Enter 重置搜索与筛选条件以查看全部工具",
                Icon = IconCatalog.Tools,
            });
        }

        return [.. items];
    }

    private ListItem BuildOverviewItem(GlobalChatSettings global, int enabledCount, int totalCount)
    {
        var webEngineShort = WebSearchEngineMetadata.GetShortName(global.WebSearchEngine);
        var webGroupStatus = global.EnableWebSearchToolsInChat ? $"全局已开启（{webEngineShort}）" : "全局已关闭";
        var todoGroupStatus = global.EnableTodoToolsInChat ? "全局已开启" : "全局已关闭";

        var body = new StringBuilder();
        body.Append("统一管理提供给 AI 模型调用的 Function Calling 工具。对不支持工具调用的模型会自动降级，不影响普通对话。\n\n");
        body.Append("- **已启用工具**：").Append(enabledCount).Append(" / ").Append(totalCount).Append('\n');
        body.Append("- **联网与网页工具**：").Append(webGroupStatus).Append('\n');
        body.Append("- **Todo 待办工具**：").Append(todoGroupStatus).Append("\n\n");
        body.Append("选中下方任意工具按 `Enter` 进行详细配置，或按 `Ctrl+D` 快速启用/停用。");

        var webSearchConfigPage = new WebSearchConfigListPage(_services);
        var enableAllCmd = new AnonymousCommand(EnableAllTools)
        {
            Name = "全部启用",
            Icon = IconCatalog.CheckMark,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已启用全部 {totalCount} 个内置 AI 工具",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var resetAllCmd = new AnonymousCommand(null)
        {
            Name = "恢复全部工具默认配置",
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = "确认恢复全部 AI 工具为默认配置？",
                Description = "将重新启用全部内置工具并重置各工具的默认参数（已保存的搜索引擎 API Key 不会被清除）。",
                PrimaryCommand = new AnonymousCommand(ResetAllToolsToDefaults)
                {
                    Name = "确认恢复默认",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = "已恢复全部 AI 工具为默认配置",
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        return new ListItem(webSearchConfigPage)
        {
            Section = "工具总览",
            Title = $"AI 工具总览 · 已启用 {enabledCount} / {totalCount}",
            Subtitle = $"Enter 配置联网搜索引擎（{webEngineShort}）· 右键可批量启停分组或重置默认",
            Icon = IconCatalog.Tools,
            Tags =
            [
                IconCatalog.CreateSemanticTag(
                    $"{enabledCount}/{totalCount} 启用",
                    enabledCount > 0 ? IconCatalog.UnreadColor : IconCatalog.MutedColor,
                    enabledCount > 0 ? IconCatalog.UnreadBackground : IconCatalog.MutedBackground),
                IconCatalog.CreateSemanticTag(webEngineShort, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground),
            ],
            Details = new Details
            {
                Title = "内置 AI 工具中心（Function Calling）",
                Body = body.ToString(),
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(webSearchConfigPage)
                {
                    Title = $"管理联网搜索引擎与 API Key（当前：{webEngineShort}）",
                    Subtitle = "配置 Bing / DuckDuckGo / Tavily / Brave / Serper / 博查 / SearXNG",
                    Icon = IconCatalog.WebSearch,
                },
                new CommandContextItem(enableAllCmd)
                {
                    Title = "一键启用全部内置工具",
                    Icon = IconCatalog.CheckMark,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Web, enable: true))
                {
                    Title = "启用全部联网与网页工具",
                    Icon = IconCatalog.WebSearch,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Web, enable: false))
                {
                    Title = "停用全部联网与网页工具",
                    Icon = IconCatalog.ToggleEnabled,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Todo, enable: true))
                {
                    Title = "启用全部 Todo 待办工具",
                    Icon = IconCatalog.TodoList,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Todo, enable: false))
                {
                    Title = "停用全部 Todo 待办工具",
                    Icon = IconCatalog.ToggleEnabled,
                },
                new Separator(),
                new CommandContextItem(resetAllCmd)
                {
                    Title = "恢复全部工具为默认配置",
                    Icon = IconCatalog.Regenerate,
                },
                new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
                {
                    Title = "打开全局扩展设置",
                    Icon = IconCatalog.Settings,
                },
            ],
        };
    }

    private ListItem BuildToolListItem(
        AiToolDescriptor desc,
        AiToolConfig cfg,
        GlobalChatSettings global,
        bool groupGlobalEnabled,
        bool effectiveEnabled)
    {
        var capturedToolId = desc.ToolId;
        var capturedGroupId = desc.GroupId;
        var capturedShort = desc.ShortName;
        var nextEnabled = !effectiveEnabled;

        var configFormPage = new AiToolConfigFormPage(_services, capturedToolId, NotifyChanged);

        var toggleCmd = new AnonymousCommand(() => ToggleSingleTool(capturedToolId, capturedGroupId, nextEnabled))
        {
            Name = effectiveEnabled ? $"停用 {capturedShort}" : $"启用 {capturedShort}",
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = nextEnabled
                    ? $"已启用工具「{capturedShort}」（{capturedToolId}）"
                    : $"已停用工具「{capturedShort}」（{capturedToolId}）",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var rowTags = new List<ITag>(3);
        if (!groupGlobalEnabled)
        {
            rowTags.Add(new Tag("全局已关闭")
            {
                Foreground = IconCatalog.PausedColor,
                Background = IconCatalog.PausedBackground,
            });
        }
        else if (!cfg.Enabled)
        {
            rowTags.Add(IconCatalog.CreateDisabledTag());
        }

        rowTags.Add(desc.IsReadOnly
            ? IconCatalog.CreateSemanticTag("只读", IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground)
            : IconCatalog.CreateSemanticTag("可写", IconCatalog.PausedColor, IconCatalog.PausedBackground));

        if (string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal) && rowTags.Count < 3)
        {
            rowTags.Add(new Tag(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)));
        }

        var configSummary = AiToolRegistry.FormatConfigSummary(desc, cfg, global);
        var moreCommands = new List<IContextItem>
        {
            new CommandContextItem(toggleCmd)
            {
                Title = effectiveEnabled ? "停用此工具" : "启用此工具",
                Subtitle = effectiveEnabled
                    ? "停用后不再向 AI 模型暴露该工具，并拦截其调用"
                    : (!groupGlobalEnabled ? "将同步开启所属分组全局开关并启用此工具" : "允许 AI 在对话中按需调用此工具"),
                Icon = IconCatalog.ToggleEnabled,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(configFormPage)
            {
                Title = "编辑此工具配置",
                Subtitle = "调整启用状态与该工具的专属默认参数",
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
        };

        if (string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal))
        {
            moreCommands.Add(new CommandContextItem(new WebSearchConfigListPage(_services))
            {
                Title = $"管理搜索引擎与 API Key（当前：{WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)}）",
                Subtitle = "切换 Auto / Bing / DuckDuckGo / Tavily / Brave / Serper / 博查 / SearXNG 并测试连通性",
                Icon = IconCatalog.WebSearch,
                RequestedShortcut = KeyboardShortcuts.TestConnection,
            });
        }
        else if (string.Equals(desc.GroupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
        {
            moreCommands.Add(new CommandContextItem(new TodoListPage(_services))
            {
                Title = "打开 AI 待办清单 · Todo",
                Subtitle = "查看与管理本地待办事项",
                Icon = IconCatalog.TodoList,
            });
        }

        moreCommands.Add(new Separator());
        moreCommands.Add(new CommandContextItem(CreateGroupBatchCommand(capturedGroupId, enable: true))
        {
            Title = $"启用本组全部工具（{desc.GroupDisplayName}）",
            Icon = IconCatalog.CheckMark,
        });
        moreCommands.Add(new CommandContextItem(CreateGroupBatchCommand(capturedGroupId, enable: false))
        {
            Title = $"停用本组全部工具（{desc.GroupDisplayName}）",
            Icon = IconCatalog.ToggleEnabled,
        });

        var detailsBody = BuildToolDetailsBody(desc, cfg, global, groupGlobalEnabled, effectiveEnabled, configSummary);
        var statusTag = effectiveEnabled
            ? IconCatalog.CreateSemanticTag("已启用", IconCatalog.UnreadColor, IconCatalog.UnreadBackground)
            : (!groupGlobalEnabled
                ? IconCatalog.CreateSemanticTag("全局已关闭", IconCatalog.PausedColor, IconCatalog.PausedBackground)
                : IconCatalog.CreateDisabledTag());

        return new ListItem(configFormPage)
        {
            Section = desc.GroupDisplayName,
            Title = desc.DisplayName,
            Subtitle = configSummary,
            Icon = GetToolIcon(desc),
            Tags = [.. rowTags],
            Details = new Details
            {
                Title = desc.DisplayName,
                Body = detailsBody,
                Size = ContentSize.Medium,
                Metadata =
                [
                    new DetailsElement
                    {
                        Key = "状态与属性",
                        Data = new DetailsTags
                        {
                            Tags =
                            [
                                statusTag,
                                desc.IsReadOnly
                                    ? IconCatalog.CreateSemanticTag("只读工具", IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground)
                                    : IconCatalog.CreateSemanticTag("写入工具", IconCatalog.PausedColor, IconCatalog.PausedBackground),
                                new Tag(desc.GroupDisplayName),
                            ],
                        },
                    },
                    new DetailsElement
                    {
                        Key = "当前配置",
                        Data = new DetailsLink { Text = configSummary },
                    },
                ],
            },
            MoreCommands = [.. moreCommands],
        };
    }

    private AnonymousCommand CreateGroupBatchCommand(string groupId, bool enable)
    {
        var groupName = AiToolGroupIds.GetDisplayName(groupId);
        return new AnonymousCommand(() => SetGroupEnabled(groupId, enable))
        {
            Name = enable ? $"启用全部 {groupName}" : $"停用全部 {groupName}",
            Icon = enable ? IconCatalog.CheckMark : IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = enable ? $"已启用全部「{groupName}」" : $"已停用全部「{groupName}」",
                Result = CommandResult.KeepOpen(),
            }),
        };
    }

    private void ToggleSingleTool(string toolId, string groupId, bool enable)
    {
        _services.Repository.SetAiToolEnabled(toolId, enable);
        if (enable)
        {
            EnsureGroupGloballyEnabled(groupId);
        }

        NotifyChanged();
    }

    private void SetGroupEnabled(string groupId, bool enable)
    {
        _services.Repository.SetAiToolGroupEnabled(groupId, enable);
        if (string.Equals(groupId, AiToolGroupIds.Web, StringComparison.Ordinal))
        {
            _services.SettingsManager.SetWebSearchToolsEnabled(enable);
        }
        else if (string.Equals(groupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
        {
            _services.SettingsManager.SetTodoToolsEnabled(enable);
        }

        NotifyChanged();
    }

    private void EnableAllTools()
    {
        _services.Repository.SetAiToolGroupEnabled(AiToolGroupIds.Web, true);
        _services.Repository.SetAiToolGroupEnabled(AiToolGroupIds.Todo, true);
        _services.SettingsManager.SetWebSearchToolsEnabled(true);
        _services.SettingsManager.SetTodoToolsEnabled(true);
        NotifyChanged();
    }

    private void ResetAllToolsToDefaults()
    {
        _services.Repository.ResetAllAiToolConfigs();
        _services.SettingsManager.SetWebSearchToolsEnabled(true);
        _services.SettingsManager.SetTodoToolsEnabled(true);
        _services.SettingsManager.SetWebSearchMaxResults(GlobalChatSettings.Default.WebSearchMaxResults);
        NotifyChanged();
    }

    private void EnsureGroupGloballyEnabled(string groupId)
    {
        if (string.Equals(groupId, AiToolGroupIds.Web, StringComparison.Ordinal))
        {
            _services.SettingsManager.SetWebSearchToolsEnabled(true);
        }
        else if (string.Equals(groupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
        {
            _services.SettingsManager.SetTodoToolsEnabled(true);
        }
    }

    private void NotifyChanged()
    {
        RaiseItemsChanged();
        _onChanged?.Invoke();
    }

    private static string BuildToolDetailsBody(
        AiToolDescriptor desc,
        AiToolConfig cfg,
        GlobalChatSettings global,
        bool groupGlobalEnabled,
        bool effectiveEnabled,
        string configSummary)
    {
        var sb = new StringBuilder();
        sb.Append(desc.Description).Append("\n\n");

        if (!groupGlobalEnabled)
        {
            sb.Append("> **[提示]** 该工具所属分组的全局总开关当前处于关闭状态。按 `Ctrl+D` 启用此工具或在编辑表单开启时，会自动重新开启对应全局开关。\n\n");
        }
        else if (!cfg.Enabled)
        {
            sb.Append("> **[已停用]** 当前不会下发给 AI 模型，按 `Ctrl+D` 或 `Enter` 可随时重新启用。\n\n");
        }

        sb.Append("**当前配置**：").Append(configSummary).Append("\n\n");

        var parameters = AiToolRegistry.ExtractParameterSummaries(desc.Definition);
        if (parameters.Count > 0)
        {
            sb.Append("**Function Calling 参数**\n");
            foreach (var (name, required, paramDesc) in parameters)
            {
                var reqBadge = required ? "（必填）" : "（可选）";
                sb.Append("- `").Append(name).Append('`').Append(reqBadge);
                if (!string.IsNullOrWhiteSpace(paramDesc))
                {
                    sb.Append('：').Append(paramDesc);
                }

                sb.Append('\n');
            }
        }

        _ = effectiveEnabled;
        _ = global;
        return sb.ToString().TrimEnd();
    }

    private static IconInfo GetToolIcon(AiToolDescriptor desc) => desc.ToolId switch
    {
        WebSearchAiToolExecutor.WebSearchToolName => IconCatalog.WebSearch,
        WebSearchAiToolExecutor.FetchWebPageToolName => IconCatalog.Clipboard,
        TodoAiToolExecutor.CreateTodoToolName => IconCatalog.NewSession,
        TodoAiToolExecutor.SearchTodosToolName => IconCatalog.TodoList,
        TodoAiToolExecutor.CompleteTodoToolName => IconCatalog.TodoChecked,
        TodoAiToolExecutor.UpdateTodoToolName => IconCatalog.Edit,
        _ => IconCatalog.Tools,
    };

    private static bool MatchesFilter(AiToolDescriptor desc, bool effectiveEnabled, string filterId) => filterId switch
    {
        "enabled" => effectiveEnabled,
        "disabled" => !effectiveEnabled,
        "group:web" => string.Equals(desc.GroupId, AiToolGroupIds.Web, StringComparison.Ordinal),
        "group:todo" => string.Equals(desc.GroupId, AiToolGroupIds.Todo, StringComparison.Ordinal),
        _ => true,
    };

    private static bool MatchesQuery(AiToolDescriptor desc, bool effectiveEnabled, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return desc.ToolId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               desc.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               desc.ShortName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               desc.GroupDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               desc.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (desc.IsReadOnly && "只读 readonly read".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (!desc.IsReadOnly && "可写 写入 write".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (effectiveEnabled && "已启用 enabled".Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               (!effectiveEnabled && "已停用 disabled 关闭".Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private sealed partial class ToolsListFilters : Filters
    {
        public ToolsListFilters()
        {
            CurrentFilterId = "all";
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = "全部工具", Icon = IconCatalog.Tools },
            new Filter { Id = "enabled", Name = "已启用", Icon = IconCatalog.CheckMark },
            new Filter { Id = "disabled", Name = "已停用", Icon = IconCatalog.ToggleEnabled },
            new Filter { Id = "group:web", Name = "联网与网页工具", Icon = IconCatalog.WebSearch },
            new Filter { Id = "group:todo", Name = "Todo 待办工具", Icon = IconCatalog.TodoList },
        ];
    }
}
