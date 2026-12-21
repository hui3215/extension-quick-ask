using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class ToolsListPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly Action? _onChanged;
    private ToolsListFilters _filters;

    public ToolsListPage(AppServices services, Action? onChanged = null)
    {
        _services = services;
        _onChanged = onChanged;

        Id = "quickask.page.tools";
        Name = UiStrings.TopToolsTitle;
        Title = UiStrings.ToolsPageTitle;
        Icon = IconCatalog.Tools;
        AccentColor = IconCatalog.WebSearchAccent;
        PlaceholderText = UiStrings.ToolsPagePlaceholder;
        ShowDetails = true;

        _filters = new ToolsListFilters();
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;
    }

    internal void RefreshLocalizedChrome()
    {
        Name = UiStrings.TopToolsTitle;
        Title = UiStrings.ToolsPageTitle;
        PlaceholderText = UiStrings.ToolsPagePlaceholder;
        var currentFilter = _filters.CurrentFilterId;
        _filters = new ToolsListFilters(currentFilter);
        _filters.PropChanged += (_, _) => RaiseItemsChanged();
        Filters = _filters;
        RaiseItemsChanged();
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
                Name = UiStrings.ToolsResetFilterCmd,
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.ToolsNoMatchTitle,
                Subtitle = UiStrings.ToolsNoMatchSubtitle,
                Icon = IconCatalog.Tools,
            });
        }

        return [.. items];
    }

    private ListItem BuildOverviewItem(GlobalChatSettings global, int enabledCount, int totalCount)
    {
        var webEngineShort = WebSearchEngineMetadata.GetShortName(global.WebSearchEngine);
        var webGroupStatus = global.EnableWebSearchToolsInChat ? UiStrings.ToolsGroupGlobalOnWithEngine(webEngineShort) : UiStrings.ToolsGroupGlobalOff;
        var todoGroupStatus = global.EnableTodoToolsInChat ? UiStrings.ToolsGroupGlobalOn : UiStrings.ToolsGroupGlobalOff;

        var webSearchConfigPage = new WebSearchConfigListPage(_services);
        var enableAllCmd = new AnonymousCommand(EnableAllTools)
        {
            Name = UiStrings.ToolsEnableAllCmd,
            Icon = IconCatalog.CheckMark,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.ToolsEnabledAllToast(totalCount),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var resetAllCmd = new AnonymousCommand(null)
        {
            Name = UiStrings.ToolsResetAllCmd,
            Icon = IconCatalog.Regenerate,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.ToolsResetAllConfirmTitle,
                Description = UiStrings.ToolsResetAllConfirmDesc,
                PrimaryCommand = new AnonymousCommand(ResetAllToolsToDefaults)
                {
                    Name = UiStrings.ToolsConfirmReset,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.ToolsResetAllToast,
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };

        return new ListItem(webSearchConfigPage)
        {
            Section = UiStrings.ToolsSectionOverview,
            Title = UiStrings.ToolsOverviewTitle(enabledCount, totalCount),
            Subtitle = UiStrings.ToolsOverviewSubtitle(webEngineShort),
            Icon = IconCatalog.Tools,
            Tags =
            [
                IconCatalog.CreateSemanticTag(
                    UiStrings.ProvToolsCountTag(enabledCount, totalCount),
                    enabledCount > 0 ? IconCatalog.UnreadColor : IconCatalog.MutedColor,
                    enabledCount > 0 ? IconCatalog.UnreadBackground : IconCatalog.MutedBackground),
                IconCatalog.CreateSemanticTag(webEngineShort, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground),
            ],
            Details = new Details
            {
                Title = UiStrings.ToolsOverviewDetailsTitle,
                Body = UiStrings.ToolsOverviewBody(enabledCount, totalCount, webGroupStatus, todoGroupStatus),
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(webSearchConfigPage)
                {
                    Title = UiStrings.ToolsManageEnginesTitle(webEngineShort),
                    Subtitle = UiStrings.ToolsManageEnginesSubtitle,
                    Icon = IconCatalog.WebSearch,
                },
                new CommandContextItem(enableAllCmd)
                {
                    Title = UiStrings.ToolsEnableAllItemTitle,
                    Icon = IconCatalog.CheckMark,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Web, enable: true))
                {
                    Title = UiStrings.ToolsEnableAllWebTitle,
                    Icon = IconCatalog.WebSearch,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Web, enable: false))
                {
                    Title = UiStrings.ToolsDisableAllWebTitle,
                    Icon = IconCatalog.ToggleEnabled,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Todo, enable: true))
                {
                    Title = UiStrings.ToolsEnableAllTodoTitle,
                    Icon = IconCatalog.TodoList,
                },
                new CommandContextItem(CreateGroupBatchCommand(AiToolGroupIds.Todo, enable: false))
                {
                    Title = UiStrings.ToolsDisableAllTodoTitle,
                    Icon = IconCatalog.ToggleEnabled,
                },
                new Separator(),
                new CommandContextItem(resetAllCmd)
                {
                    Title = UiStrings.ToolsResetAllItemTitle,
                    Icon = IconCatalog.Regenerate,
                },
                new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
                {
                    Title = UiStrings.ProvOpenGlobalSettingsTitle,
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
            Name = effectiveEnabled ? UiStrings.ToolsToggleDisableName(capturedShort) : UiStrings.ToolsToggleEnableName(capturedShort),
            Icon = IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = nextEnabled
                    ? UiStrings.ToolsEnabledSingleToast(capturedShort, capturedToolId)
                    : UiStrings.ToolsDisabledSingleToast(capturedShort, capturedToolId),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var rowTags = new List<ITag>(3);
        if (!groupGlobalEnabled)
        {
            rowTags.Add(new Tag(UiStrings.ToolsGroupGlobalOff)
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
            ? IconCatalog.CreateSemanticTag(UiStrings.ToolsTagReadOnly, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground)
            : IconCatalog.CreateSemanticTag(UiStrings.ToolsTagWritable, IconCatalog.PausedColor, IconCatalog.PausedBackground));

        if (string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal) && rowTags.Count < 3)
        {
            rowTags.Add(new Tag(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)));
        }

        var configSummary = AiToolRegistry.FormatConfigSummary(desc, cfg, global);
        var moreCommands = new List<IContextItem>
        {
            new CommandContextItem(toggleCmd)
            {
                Title = effectiveEnabled ? UiStrings.ToolsDisableThisTitle : UiStrings.ToolsEnableThisTitle,
                Subtitle = effectiveEnabled
                    ? UiStrings.ToolsDisableThisSub
                    : (!groupGlobalEnabled ? UiStrings.ToolsEnableWithGroupSub : UiStrings.ToolsEnableThisSub),
                Icon = IconCatalog.ToggleEnabled,
                RequestedShortcut = KeyboardShortcuts.ToggleEnable,
            },
            new CommandContextItem(configFormPage)
            {
                Title = UiStrings.ToolsEditThisTitle,
                Subtitle = UiStrings.ToolsEditThisSub,
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            },
        };

        if (string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal))
        {
            moreCommands.Add(new CommandContextItem(new WebSearchConfigListPage(_services))
            {
                Title = UiStrings.ToolsManageEnginesAltTitle(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)),
                Subtitle = UiStrings.ToolsManageEnginesAltSub,
                Icon = IconCatalog.WebSearch,
                RequestedShortcut = KeyboardShortcuts.TestConnection,
            });
        }
        else if (string.Equals(desc.GroupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
        {
            moreCommands.Add(new CommandContextItem(new TodoListPage(_services))
            {
                Title = UiStrings.ToolsOpenTodoTitle,
                Subtitle = UiStrings.ToolsOpenTodoSub,
                Icon = IconCatalog.TodoList,
            });
        }

        moreCommands.Add(new Separator());
        moreCommands.Add(new CommandContextItem(CreateGroupBatchCommand(capturedGroupId, enable: true))
        {
            Title = UiStrings.ToolsEnableGroupTitle(desc.GroupDisplayName),
            Icon = IconCatalog.CheckMark,
        });
        moreCommands.Add(new CommandContextItem(CreateGroupBatchCommand(capturedGroupId, enable: false))
        {
            Title = UiStrings.ToolsDisableGroupTitle(desc.GroupDisplayName),
            Icon = IconCatalog.ToggleEnabled,
        });

        var detailsBody = BuildToolDetailsBody(desc, cfg, global, groupGlobalEnabled, effectiveEnabled, configSummary);
        var statusTag = effectiveEnabled
            ? IconCatalog.CreateSemanticTag(UiStrings.ToolsTagEnabled, IconCatalog.UnreadColor, IconCatalog.UnreadBackground)
            : (!groupGlobalEnabled
                ? IconCatalog.CreateSemanticTag(UiStrings.ToolsGroupGlobalOff, IconCatalog.PausedColor, IconCatalog.PausedBackground)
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
                        Key = UiStrings.ToolsMetaStatusProps,
                        Data = new DetailsTags
                        {
                            Tags =
                            [
                                statusTag,
                                desc.IsReadOnly
                                    ? IconCatalog.CreateSemanticTag(UiStrings.ToolsTagReadOnlyTool, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground)
                                    : IconCatalog.CreateSemanticTag(UiStrings.ToolsTagWriteTool, IconCatalog.PausedColor, IconCatalog.PausedBackground),
                                new Tag(desc.GroupDisplayName),
                            ],
                        },
                    },
                    new DetailsElement
                    {
                        Key = UiStrings.ToolsMetaCurrentConfig,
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
            Name = enable ? UiStrings.ToolsBatchEnableName(groupName) : UiStrings.ToolsBatchDisableName(groupName),
            Icon = enable ? IconCatalog.CheckMark : IconCatalog.ToggleEnabled,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = enable ? UiStrings.ToolsBatchEnabledToast(groupName) : UiStrings.ToolsBatchDisabledToast(groupName),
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
            sb.Append(UiStrings.ToolsDetailGroupOffBanner);
        }
        else if (!cfg.Enabled)
        {
            sb.Append(UiStrings.ToolsDetailDisabledBanner);
        }

        sb.Append(UiStrings.ToolsDetailConfigPrefix).Append(configSummary).Append("\n\n");

        var parameters = AiToolRegistry.ExtractParameterSummaries(desc.Definition);
        if (parameters.Count > 0)
        {
            sb.Append(UiStrings.ToolsDetailParamsHeader);
            foreach (var (name, required, paramDesc) in parameters)
            {
                var reqBadge = required ? UiStrings.ToolsParamRequired : UiStrings.ToolsParamOptional;
                sb.Append("- `").Append(name).Append('`').Append(reqBadge);
                if (!string.IsNullOrWhiteSpace(paramDesc))
                {
                    sb.Append(": ").Append(paramDesc);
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
        public ToolsListFilters(string? currentFilterId = null)
        {
            CurrentFilterId = string.IsNullOrWhiteSpace(currentFilterId) ? "all" : currentFilterId;
        }

        public override IFilterItem[] GetFilters() =>
        [
            new Filter { Id = "all", Name = UiStrings.ToolsFilterAll, Icon = IconCatalog.Tools },
            new Filter { Id = "enabled", Name = UiStrings.ToolsFilterEnabled, Icon = IconCatalog.CheckMark },
            new Filter { Id = "disabled", Name = UiStrings.ToolsFilterDisabled, Icon = IconCatalog.ToggleEnabled },
            new Filter { Id = "group:web", Name = UiStrings.ToolsFilterWeb, Icon = IconCatalog.WebSearch },
            new Filter { Id = "group:todo", Name = UiStrings.ToolsFilterTodo, Icon = IconCatalog.TodoList },
        ];
    }
}
