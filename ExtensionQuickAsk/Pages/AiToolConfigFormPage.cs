using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class AiToolConfigFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly AiToolDescriptor _descriptor;
    private readonly Action? _onSaved;
    private MarkdownContent? _statusBanner;
    private AiToolConfigForm? _form;

    public AiToolConfigFormPage(AppServices services, string toolId, Action? onSaved = null)
    {
        _services = services;
        _descriptor = AiToolRegistry.GetDescriptor(toolId)
            ?? throw new ArgumentException($"Unknown AI tool '{toolId}'.", nameof(toolId));
        _onSaved = onSaved;

        // Zero SQLite reads and zero AdaptiveCard JSON generation in constructor.
        Id = $"quickask.tool.config.{_descriptor.ToolId}";
        Name = UiStrings.ToolFormName(_descriptor.ShortName);
        Title = UiStrings.ToolFormTitle(_descriptor.DisplayName);
        Icon = IconCatalog.Tools;
        AccentColor = IconCatalog.WebSearchAccent;
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var cfg = _services.Repository.GetAiToolConfig(_descriptor.ToolId);
        var global = _services.SettingsManager.GetSnapshot();
        _statusBanner = new MarkdownContent(BuildStatusMarkdown(_descriptor, cfg, global, feedback: null));
        _form = new AiToolConfigForm(_services, _descriptor, cfg, global, RebuildForm);
        Commands = BuildPageCommands();
        return [_statusBanner, _form];
    }

    private IContextItem[] BuildPageCommands()
    {
        var list = new List<IContextItem>();
        if (string.Equals(_descriptor.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal))
        {
            list.Add(new CommandContextItem(new WebSearchConfigListPage(_services))
            {
                Title = UiStrings.ToolFormManage8EnginesTitle,
                Subtitle = UiStrings.ToolFormManage8EnginesSub,
                Icon = IconCatalog.WebSearch,
                RequestedShortcut = KeyboardShortcuts.TestConnection,
            });
        }
        else if (string.Equals(_descriptor.GroupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
        {
            list.Add(new CommandContextItem(new TodoListPage(_services))
            {
                Title = UiStrings.ToolsOpenTodoTitle,
                Subtitle = UiStrings.ToolsOpenTodoSub,
                Icon = IconCatalog.TodoList,
            });
        }

        list.Add(new CommandContextItem(_services.SettingsPage)
        {
            Title = UiStrings.ProvOpenGlobalSettingsTitle,
            Subtitle = UiStrings.ToolFormGlobalSettingsSub,
            Icon = IconCatalog.Settings,
        });
        return [.. list];
    }

    private void RebuildForm(string? feedbackMarkdown)
    {
        var cfg = _services.Repository.GetAiToolConfig(_descriptor.ToolId);
        var global = _services.SettingsManager.GetSnapshot();
        _statusBanner ??= new MarkdownContent(string.Empty);
        _statusBanner.Body = BuildStatusMarkdown(_descriptor, cfg, global, feedbackMarkdown);
        _form = new AiToolConfigForm(_services, _descriptor, cfg, global, RebuildForm);
        _onSaved?.Invoke();
        RaiseItemsChanged();
    }

    private static string BuildStatusMarkdown(
        AiToolDescriptor desc,
        AiToolConfig cfg,
        GlobalChatSettings global,
        string? feedback)
    {
        var groupEnabled = AiToolRegistry.IsGroupGloballyEnabled(desc.GroupId, global);
        var effectiveEnabled = groupEnabled && cfg.Enabled;
        var stateLabel = effectiveEnabled
            ? UiStrings.ToolFormStateEnabled
            : (!groupEnabled ? UiStrings.ToolFormStateGroupDisabled : UiStrings.ToolFormStateDisabled);
        var permLabel = desc.IsReadOnly ? UiStrings.ToolsTagReadOnlyTool : UiStrings.ToolsTagWriteTool;
        var summary = AiToolRegistry.FormatConfigSummary(desc, cfg, global);
        var extraHint = string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal)
            ? UiStrings.ToolFormWebExtraHint
            : string.Empty;

        var text = UiStrings.ToolFormStatusMarkdown(desc.DisplayName, desc.Description, stateLabel, permLabel, desc.GroupDisplayName, summary, extraHint);
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            text += $"\n\n{feedback}";
        }

        return text;
    }

    private sealed partial class AiToolConfigForm : FormContent
    {
        private readonly AppServices _services;
        private readonly AiToolDescriptor _descriptor;
        private readonly Action<string?> _onRebuildForm;

        public AiToolConfigForm(
            AppServices services,
            AiToolDescriptor descriptor,
            AiToolConfig config,
            GlobalChatSettings global,
            Action<string?> onRebuildForm)
        {
            _services = services;
            _descriptor = descriptor;
            _onRebuildForm = onRebuildForm;

            var effectiveEnabled = AiToolRegistry.IsEffectivelyEnabled(descriptor, config, global);
            var bodyParts = new List<string>
            {
                $$"""
                        {
                            "type": "Input.Toggle",
                            "id": "enabled",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormEnableToggle(descriptor.ShortName, descriptor.ToolId))}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(effectiveEnabled ? "true" : "false")}}"
                        }
                    """,
            };

            AppendToolSpecificInputs(bodyParts, descriptor.ToolId, config, global);

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {{string.Join(",\n", bodyParts)}}
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ProvFormSaveButton)}}",
                            "style": "positive",
                            "data": { "action": "save" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormResetButton)}}",
                            "data": { "action": "reset" }
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var action = "save";
            try
            {
                var dataObj = JsonNode.Parse(data)?.AsObject();
                action = dataObj?["action"]?.ToString() ?? "save";
            }
            catch
            {
            }

            if (string.Equals(action, "reset", StringComparison.OrdinalIgnoreCase))
            {
                var defaults = AiToolRegistry.CreateDefaultConfig(_descriptor.ToolId);
                _services.Repository.SaveAiToolConfig(defaults);
                if (defaults.Enabled)
                {
                    EnsureGroupGloballyEnabled(_descriptor.GroupId);
                }

                if (string.Equals(_descriptor.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal))
                {
                    _services.SettingsManager.SetWebSearchMaxResults(GlobalChatSettings.Default.WebSearchMaxResults);
                }

                _onRebuildForm(UiStrings.ToolFormResetBanner(_descriptor.ShortName));
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ToolFormResetToast(_descriptor.ShortName),
                    Result = CommandResult.KeepOpen(),
                });
            }

            JsonObject? formObj = null;
            try
            {
                formObj = string.IsNullOrWhiteSpace(inputs) ? null : JsonNode.Parse(inputs)?.AsObject();
            }
            catch
            {
            }

            var enabled = !string.Equals(formObj?["enabled"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
            var configJson = BuildConfigJsonAndSyncGlobal(formObj);

            _services.Repository.SaveAiToolConfig(new AiToolConfig
            {
                ToolId = _descriptor.ToolId,
                Enabled = enabled,
                ConfigJson = configJson,
                UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            });

            if (enabled)
            {
                EnsureGroupGloballyEnabled(_descriptor.GroupId);
            }

            _onRebuildForm(UiStrings.ToolFormSavedBanner(_descriptor.ShortName));
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.ToolFormSavedToast(_descriptor.ShortName),
                Result = CommandResult.KeepOpen(),
            });
        }

        private string? BuildConfigJsonAndSyncGlobal(JsonObject? formObj)
        {
            switch (_descriptor.ToolId)
            {
                case WebSearchAiToolExecutor.WebSearchToolName:
                {
                    var engine = formObj?["webSearchEngine"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(engine))
                    {
                        _services.SettingsManager.SetWebSearchEngine(engine);
                    }

                    if (int.TryParse(formObj?["maxResults"]?.ToString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxRes))
                    {
                        _services.SettingsManager.SetWebSearchMaxResults(maxRes);
                    }

                    var timeRange = formObj?["defaultTimeRange"]?.ToString()?.Trim().ToLowerInvariant() switch
                    {
                        "day" => "day",
                        "week" => "week",
                        "month" => "month",
                        "year" => "year",
                        _ => "any",
                    };
                    return new WebSearchToolOptions(timeRange).ToJson();
                }

                case WebSearchAiToolExecutor.FetchWebPageToolName:
                {
                    var maxChars = int.TryParse(formObj?["defaultMaxChars"]?.ToString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedChars)
                        ? Math.Clamp(parsedChars, 1000, 15_000)
                        : FetchWebPageToolOptions.Default.DefaultMaxChars;
                    var timeout = int.TryParse(formObj?["timeoutSeconds"]?.ToString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTimeout)
                        ? Math.Clamp(parsedTimeout, 5, 30)
                        : FetchWebPageToolOptions.Default.TimeoutSeconds;
                    var blockPrivate = !string.Equals(formObj?["blockPrivateNetwork"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
                    return new FetchWebPageToolOptions(maxChars, timeout, blockPrivate).ToJson();
                }

                case TodoAiToolExecutor.CreateTodoToolName:
                {
                    var priority = formObj?["defaultPriority"]?.ToString()?.Trim().ToLowerInvariant() switch
                    {
                        "low" => "low",
                        "high" => "high",
                        "urgent" => "urgent",
                        _ => "medium",
                    };
                    var category = (formObj?["defaultCategory"]?.ToString() ?? string.Empty).Trim().TrimStart('#');
                    var autoRemind = !string.Equals(formObj?["autoRemindOnExplicitTime"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
                    return new CreateTodoToolOptions(priority, category, autoRemind).ToJson();
                }

                case TodoAiToolExecutor.SearchTodosToolName:
                {
                    var filter = formObj?["defaultFilter"]?.ToString()?.Trim().ToLowerInvariant() switch
                    {
                        "today_overdue" => "today_overdue",
                        "high" => "high",
                        "in_progress" => "in_progress",
                        "completed" => "completed",
                        "all" => "all",
                        _ => "open",
                    };
                    var limit = int.TryParse(formObj?["defaultLimit"]?.ToString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLimit)
                        ? Math.Clamp(parsedLimit, 1, 50)
                        : SearchTodosToolOptions.Default.DefaultLimit;
                    return new SearchTodosToolOptions(filter, limit).ToJson();
                }

                case TodoAiToolExecutor.CompleteTodoToolName:
                case TodoAiToolExecutor.UpdateTodoToolName:
                {
                    var allowFuzzy = !string.Equals(formObj?["allowFuzzyQueryMatch"]?.ToString(), "false", StringComparison.OrdinalIgnoreCase);
                    return new TodoMatchToolOptions(allowFuzzy).ToJson();
                }

                default:
                    return null;
            }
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

        private static void AppendToolSpecificInputs(
            List<string> bodyParts,
            string toolId,
            AiToolConfig config,
            GlobalChatSettings global)
        {
            switch (toolId)
            {
                case WebSearchAiToolExecutor.WebSearchToolName:
                {
                    var opt = WebSearchToolOptions.Parse(config.ConfigJson);
                    var engineChoices = new List<string>(WebSearchEngineMetadata.AllEngines.Count);
                    foreach (var engine in WebSearchEngineMetadata.AllEngines)
                    {
                        engineChoices.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(engine.DisplayName)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(engine.EngineId)}}" }""");
                    }

                    bodyParts.Add($$"""
                            {
                                "type": "Input.ChoiceSet",
                                "id": "webSearchEngine",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormWebEngineLabel)}}",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(WebSearchEngineMetadata.NormalizeEngineId(global.WebSearchEngine))}}",
                                "choices": [
                                    {{string.Join(",\n", engineChoices)}}
                                ]
                            },
                            {
                                "type": "Input.Text",
                                "id": "maxResults",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormWebMaxResultsLabel)}}",
                                "placeholder": "5",
                                "value": "{{global.WebSearchMaxResults.ToString(CultureInfo.InvariantCulture)}}"
                            },
                            {
                                "type": "Input.ChoiceSet",
                                "id": "defaultTimeRange",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormWebTimeRangeLabel)}}",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultTimeRange)}}",
                                "choices": [
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTimeAny)}}", "value": "any" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTimeDay)}}", "value": "day" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTimeWeek)}}", "value": "week" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTimeMonth)}}", "value": "month" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTimeYear)}}", "value": "year" }
                                ]
                            }
                        """);
                    break;
                }

                case WebSearchAiToolExecutor.FetchWebPageToolName:
                {
                    var opt = FetchWebPageToolOptions.Parse(config.ConfigJson);
                    bodyParts.Add($$"""
                            {
                                "type": "Input.Text",
                                "id": "defaultMaxChars",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFetchMaxCharsLabel)}}",
                                "placeholder": "8000",
                                "value": "{{opt.DefaultMaxChars.ToString(CultureInfo.InvariantCulture)}}"
                            },
                            {
                                "type": "Input.Text",
                                "id": "timeoutSeconds",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFetchTimeoutLabel)}}",
                                "placeholder": "12",
                                "value": "{{opt.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)}}"
                            },
                            {
                                "type": "Input.Toggle",
                                "id": "blockPrivateNetwork",
                                "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFetchBlockPrivateTitle)}}",
                                "valueOn": "true",
                                "valueOff": "false",
                                "value": "{{(opt.BlockPrivateNetwork ? "true" : "false")}}"
                            }
                        """);
                    break;
                }

                case TodoAiToolExecutor.CreateTodoToolName:
                {
                    var opt = CreateTodoToolOptions.Parse(config.ConfigJson);
                    bodyParts.Add($$"""
                            {
                                "type": "Input.ChoiceSet",
                                "id": "defaultPriority",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTodoPriorityLabel)}}",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultPriority)}}",
                                "choices": [
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormPriorityLow)}}", "value": "low" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormPriorityMedium)}}", "value": "medium" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormPriorityHigh)}}", "value": "high" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormPriorityUrgent)}}", "value": "urgent" }
                                ]
                            },
                            {
                                "type": "Input.Text",
                                "id": "defaultCategory",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTodoCategoryLabel)}}",
                                "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormLeaveBlank)}}",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultCategory)}}"
                            },
                            {
                                "type": "Input.Toggle",
                                "id": "autoRemindOnExplicitTime",
                                "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTodoAutoRemindTitle)}}",
                                "valueOn": "true",
                                "valueOff": "false",
                                "value": "{{(opt.AutoRemindOnExplicitTime ? "true" : "false")}}"
                            }
                        """);
                    break;
                }

                case TodoAiToolExecutor.SearchTodosToolName:
                {
                    var opt = SearchTodosToolOptions.Parse(config.ConfigJson);
                    bodyParts.Add($$"""
                            {
                                "type": "Input.ChoiceSet",
                                "id": "defaultFilter",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormSearchTodoFilterLabel)}}",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultFilter)}}",
                                "choices": [
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFilterOpen)}}", "value": "open" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFilterTodayOverdue)}}", "value": "today_overdue" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFilterHigh)}}", "value": "high" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFilterInProgress)}}", "value": "in_progress" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFilterCompleted)}}", "value": "completed" },
                                    { "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormFilterAll)}}", "value": "all" }
                                ]
                            },
                            {
                                "type": "Input.Text",
                                "id": "defaultLimit",
                                "label": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormSearchTodoLimitLabel)}}",
                                "placeholder": "20",
                                "value": "{{opt.DefaultLimit.ToString(CultureInfo.InvariantCulture)}}"
                            }
                        """);
                    break;
                }

                case TodoAiToolExecutor.CompleteTodoToolName:
                case TodoAiToolExecutor.UpdateTodoToolName:
                {
                    var opt = TodoMatchToolOptions.Parse(config.ConfigJson);
                    bodyParts.Add($$"""
                            {
                                "type": "Input.Toggle",
                                "id": "allowFuzzyQueryMatch",
                                "title": "{{AdaptiveCardHelpers.EscapeJsonString(UiStrings.ToolFormTodoFuzzyMatchTitle)}}",
                                "valueOn": "true",
                                "valueOff": "false",
                                "value": "{{(opt.AllowFuzzyQueryMatch ? "true" : "false")}}"
                            }
                        """);
                    break;
                }
            }
        }
    }
}
