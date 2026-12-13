using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class AiToolConfigFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly AiToolDescriptor _descriptor;
    private readonly Action? _onSaved;
    private readonly MarkdownContent _statusBanner;
    private AiToolConfigForm _form;

    public AiToolConfigFormPage(AppServices services, string toolId, Action? onSaved = null)
    {
        _services = services;
        _descriptor = AiToolRegistry.GetDescriptor(toolId)
            ?? throw new ArgumentException($"Unknown AI tool '{toolId}'.", nameof(toolId));
        _onSaved = onSaved;

        Id = $"quickask.tool.config.{_descriptor.ToolId}";
        Name = $"配置 {_descriptor.ShortName}";
        Title = $"工具配置 · {_descriptor.DisplayName}";
        Icon = IconCatalog.Tools;
        AccentColor = IconCatalog.WebSearchAccent;

        var cfg = _services.Repository.GetAiToolConfig(_descriptor.ToolId);
        var global = _services.SettingsManager.GetSnapshot();
        _statusBanner = new MarkdownContent(BuildStatusMarkdown(_descriptor, cfg, global, feedback: null));
        _form = new AiToolConfigForm(_services, _descriptor, cfg, global, RebuildForm);
        Commands = BuildPageCommands();
    }

    public override IContent[] GetContent() => [_statusBanner, _form];

    private IContextItem[] BuildPageCommands()
    {
        var list = new List<IContextItem>();
        if (string.Equals(_descriptor.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal))
        {
            list.Add(new CommandContextItem(new WebSearchConfigListPage(_services))
            {
                Title = "管理 8 种搜索引擎、API Key 与连通性测试",
                Subtitle = "配置 Bing / DuckDuckGo / Tavily / Brave / Serper / 博查 / SearXNG 密钥与自定义端点",
                Icon = IconCatalog.WebSearch,
                RequestedShortcut = KeyboardShortcuts.TestConnection,
            });
        }
        else if (string.Equals(_descriptor.GroupId, AiToolGroupIds.Todo, StringComparison.Ordinal))
        {
            list.Add(new CommandContextItem(new TodoListPage(_services))
            {
                Title = "打开 AI 待办清单 · Todo",
                Subtitle = "查看与管理本地待办事项",
                Icon = IconCatalog.TodoList,
            });
        }

        list.Add(new CommandContextItem(_services.SettingsManager.Settings.SettingsPage)
        {
            Title = "打开全局扩展设置",
            Subtitle = "查看全局工具开关、HTTP 代理与通知策略",
            Icon = IconCatalog.Settings,
        });
        return [.. list];
    }

    private void RebuildForm(string? feedbackMarkdown)
    {
        var cfg = _services.Repository.GetAiToolConfig(_descriptor.ToolId);
        var global = _services.SettingsManager.GetSnapshot();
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
            ? "**已启用**"
            : (!groupEnabled ? "**已停用（所属分组全局总开关关闭）**" : "**已停用**");
        var permLabel = desc.IsReadOnly ? "只读工具" : "写入工具";
        var summary = AiToolRegistry.FormatConfigSummary(desc, cfg, global);
        var extraHint = string.Equals(desc.ToolId, WebSearchAiToolExecutor.WebSearchToolName, StringComparison.Ordinal)
            ? "\n- 按 `Ctrl+T` 或右上角命令可进入**搜索引擎管理页**配置 Tavily / Brave / Serper / 博查 / SearXNG 密钥并测试连通性"
            : string.Empty;

        var text = $"### {desc.DisplayName}\n\n{desc.Description}\n\n- **当前状态**：{stateLabel} · `{permLabel}` · 所属分组：{desc.GroupDisplayName}\n- **当前配置**：{summary}{extraHint}";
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
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString($"启用 {descriptor.ShortName}（{descriptor.ToolId}）")}}",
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
                            "title": "保存配置",
                            "style": "positive",
                            "data": { "action": "save" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "恢复此工具默认设置",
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

                _onRebuildForm($"> [已恢复默认] **{_descriptor.ShortName}** 已恢复默认配置。");
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已恢复 {_descriptor.ShortName} 默认设置",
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

            _onRebuildForm($"> [已保存] **{_descriptor.ShortName}** 配置已生效。");
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"{_descriptor.ShortName} 配置已保存",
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
                                "label": "默认联网搜索引擎（如需填写 API Key 或测试连通性请按 Ctrl+T）",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(WebSearchEngineMetadata.NormalizeEngineId(global.WebSearchEngine))}}",
                                "choices": [
                                    {{string.Join(",\n", engineChoices)}}
                                ]
                            },
                            {
                                "type": "Input.Text",
                                "id": "maxResults",
                                "label": "默认返回结果条数（1 ~ 10）",
                                "placeholder": "5",
                                "value": "{{global.WebSearchMaxResults.ToString(CultureInfo.InvariantCulture)}}"
                            },
                            {
                                "type": "Input.ChoiceSet",
                                "id": "defaultTimeRange",
                                "label": "默认时效范围（模型未指定 time_range 时生效）",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultTimeRange)}}",
                                "choices": [
                                    { "title": "不限时间（默认）", "value": "any" },
                                    { "title": "最近一天 (day)", "value": "day" },
                                    { "title": "最近一周 (week)", "value": "week" },
                                    { "title": "最近一月 (month)", "value": "month" },
                                    { "title": "最近一年 (year)", "value": "year" }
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
                                "label": "单次最大提取正文字符数（1000 ~ 15000，默认 8000）",
                                "placeholder": "8000",
                                "value": "{{opt.DefaultMaxChars.ToString(CultureInfo.InvariantCulture)}}"
                            },
                            {
                                "type": "Input.Text",
                                "id": "timeoutSeconds",
                                "label": "单网页抓取超时时间（5 ~ 30 秒，默认 12）",
                                "placeholder": "12",
                                "value": "{{opt.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)}}"
                            },
                            {
                                "type": "Input.Toggle",
                                "id": "blockPrivateNetwork",
                                "title": "启用本机与内网地址 SSRF 安全拦截（强烈建议开启，防止提示词注入访问局域网）",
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
                                "label": "未指定优先级时的默认优先级",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultPriority)}}",
                                "choices": [
                                    { "title": "低 (low)", "value": "low" },
                                    { "title": "中 (medium · 默认)", "value": "medium" },
                                    { "title": "高 (high)", "value": "high" },
                                    { "title": "紧急 (urgent)", "value": "urgent" }
                                ]
                            },
                            {
                                "type": "Input.Text",
                                "id": "defaultCategory",
                                "label": "默认分类标签（可选，不含 #，例如 工作、学习；留空不自动加标签）",
                                "placeholder": "留空",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultCategory)}}"
                            },
                            {
                                "type": "Input.Toggle",
                                "id": "autoRemindOnExplicitTime",
                                "title": "当截止时间包含具体时刻（如 14:00）时自动开启本地桌面提醒",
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
                                "label": "未指定筛选条件时的默认视图",
                                "style": "compact",
                                "value": "{{AdaptiveCardHelpers.EscapeJsonString(opt.DefaultFilter)}}",
                                "choices": [
                                    { "title": "未完成 (open · 默认)", "value": "open" },
                                    { "title": "今日与逾期 (today_overdue)", "value": "today_overdue" },
                                    { "title": "高优先级 (high)", "value": "high" },
                                    { "title": "进行中 (in_progress)", "value": "in_progress" },
                                    { "title": "已完成 (completed)", "value": "completed" },
                                    { "title": "全部待办 (all)", "value": "all" }
                                ]
                            },
                            {
                                "type": "Input.Text",
                                "id": "defaultLimit",
                                "label": "默认最多返回待办条数（1 ~ 50，默认 20）",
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
                                "title": "允许 AI 按标题关键词模糊匹配待办（关闭后仅允许使用精确 todo_id 操作，防止误改）",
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
