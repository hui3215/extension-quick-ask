using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickAskLauncherPage : DynamicListPage, IDisposable
{
    private readonly AppServices _services;
    private readonly QuickAskProviderFilters _filters;
    private bool _disposed;

    public QuickAskLauncherPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.quick";
        Name = "快速提问";
        Title = "快速提问 · AI Chat";
        Icon = IconCatalog.QuickAsk;
        PlaceholderText = "输入问题回车即问 · Tab 补全 /指令 与 @服务商 · Ctrl+Enter 附剪贴板 · Ctrl+L 多行/附件";
        ShowDetails = true;

        _filters = new QuickAskProviderFilters(_services);
        _filters.PropChanged += (_, _) =>
        {
            UpdateAccentFromSelection();
            RaiseItemsChanged();
        };
        Filters = _filters;

        UpdateAccentFromSelection();
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();

        var global = _services.SettingsManager.GetSnapshot();
        var allProviders = _services.Repository.GetAllProviderConfigs();
        var allTemplates = _services.Repository.GetAllPromptTemplates();
        var rawQuery = SearchText?.Trim() ?? string.Empty;
        var clip = ClipboardInspectionService.InspectCachedMetadata();

        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return BuildEmptyDashboardItems(global, allProviders, allTemplates, clip);
        }

        return BuildActivePromptItems(rawQuery, global, allProviders, allTemplates, clip);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _services.TaskManager.SessionUpdated -= OnSessionUpdated;
    }

    private IListItem[] BuildEmptyDashboardItems(
        GlobalChatSettings global,
        IReadOnlyList<ProviderConfig> allProviders,
        IReadOnlyList<PromptTemplate> allTemplates,
        ClipboardSnapshot clip)
    {
        var items = new List<IListItem>();
        var targetCfg = ResolveTargetProviderConfig(providerOverride: null, global);
        var switchModelPage = new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () =>
        {
            UpdateAccentFromSelection();
            RaiseItemsChanged();
        });
        var multilinePage = new QuickAskPage(_services);
        var providerConfigPage = new ProviderConfigListPage(_services);
        var webSearchConfigPage = new WebSearchConfigListPage(_services);
        var templatesPage = new PromptTemplatesListPage(_services);

        // 0. Zero-config onboarding when no provider has a key and no local Ollama/localhost is configured
        var hasReadyProvider = allProviders.Any(c => c.Enabled && (c.HasApiKey || IsLocalBaseUrl(c.BaseUrl)));
        if (!hasReadyProvider)
        {
            items.Add(new ListItem(providerConfigPage)
            {
                Section = "快速上手",
                Title = "第一步：配置 AI 服务商 API Key",
                Subtitle = "支持 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 及任意兼容网关（DPAPI 加密）",
                Icon = IconCatalog.ProviderConfig,
                Tags =
                [
                    new Tag("未配置密钥")
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    },
                ],
                Details = new Details
                {
                    Title = "欢迎使用 AI Chat（QuickAsk）",
                    Body = "检测到尚未配置任何云端 API Key 或本地模型服务。\n\n- 按 `Enter` 前往配置 OpenAI / Claude / DeepSeek / Gemini / 智谱 GLM 密钥\n- 或选择下方**「一键探测本地 Ollama」**免密钥接入本机离线大模型",
                    Size = ContentSize.Small,
                },
            });

            items.Add(new ListItem(new AnonymousCommand(RunDetectLocalOllama)
            {
                Name = "一键探测并接入本地 Ollama",
                Icon = IconCatalog.TestConnection,
                Result = CommandResult.KeepOpen(),
            })
            {
                Section = "快速上手",
                Title = "一键探测并接入本地 Ollama（免 API Key）",
                Subtitle = "自动检测 http://localhost:11434/v1 并导入本机已拉取的模型",
                Icon = IconCatalog.TestConnection,
                Details = new Details
                {
                    Title = "本地私有化模型接入",
                    Body = "如果您在本机安装了 [Ollama](https://ollama.com)，按 `Enter` 即可 1.5 秒自动探测并导入所有本地模型，无需 API Key，数据 100% 留在本地。",
                    Size = ContentSize.Small,
                },
            });
        }

        // 1. Recent / unread / streaming sessions for 1-keystroke resume
        var recentSessions = _services.Repository.QuerySessions(limit: 20)
            .OrderByDescending(s => GetResumePriority(_services.TaskManager.GetLiveSnapshot(s.Id)?.Status ?? s.Status))
            .ThenByDescending(s => s.UpdatedAtUtc)
            .Take(3)
            .ToList();

        if (recentSessions.Count > 0)
        {
            var latestTurns = _services.Repository.GetLatestTurnsBySessionIds([.. recentSessions.Select(s => s.Id)]);
            foreach (var session in recentSessions)
            {
                var live = _services.TaskManager.GetLiveSnapshot(session.Id);
                var effStatus = live?.Status ?? session.Status;
                latestTurns.TryGetValue(session.Id, out var latestTurn);
                var page = _services.PageRegistry.GetOrCreate(session.Id);

                var tags = new List<ITag>();
                var statusTag = IconCatalog.CreateStatusTag(effStatus, live);
                if (statusTag is not null)
                {
                    tags.Add(statusTag);
                }

                tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));

                var subtitle = effStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming && live is not null
                    ? $"生成中 · 已输出 {live.TotalGeneratedChars} 字 · {IconCatalog.FormatElapsedSeconds(live.ElapsedMs)}"
                    : $"{session.TurnCount} 轮 · {MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc)}";

                items.Add(new ListItem(page)
                {
                    Section = "继续对话",
                    Title = IconCatalog.FormatShortTitle(session.Title, 24),
                    Subtitle = subtitle,
                    Icon = IconCatalog.GetStatusOrModelIcon(effStatus, session.ProviderId, session.Model),
                    Tags = [.. tags],
                    Details = BuildSessionResumeDetails(session, effStatus, latestTurn, live),
                    MoreCommands =
                    [
                        new CommandContextItem(new QuickFollowUpPage(_services, session.Id))
                        {
                            Title = "直接继续追问",
                            Icon = IconCatalog.FollowUp,
                            RequestedShortcut = KeyboardShortcuts.SecondaryAction,
                        },
                        new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: false))
                        {
                            Title = "复制最新完整回复",
                            Icon = IconCatalog.Copy,
                            RequestedShortcut = KeyboardShortcuts.CopyFullReply,
                        },
                        new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: true))
                        {
                            Title = "复制最新代码块",
                            Icon = IconCatalog.CodeBlock,
                            RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
                        },
                        new CommandContextItem(multilinePage)
                        {
                            Title = "多行输入与文件 / 图片附件",
                            Icon = IconCatalog.AttachFile,
                            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                        },
                        new CommandContextItem(switchModelPage)
                        {
                            Title = "切换默认模型",
                            Icon = IconCatalog.SwitchModel,
                            RequestedShortcut = KeyboardShortcuts.SwitchModel,
                        },
                    ],
                });
            }
        }

        // 2. Smart Clipboard URL detection OR general clipboard analysis
        if (WebPageContentFetcher.TryExtractSingleHttpUrl(clip.Text, out var clipUrl) && clipUrl is not null)
        {
            var urlSummarizePage = ChatSessionPage.CreateForDeferredPrompt(
                _services,
                new DeferredPromptRequest(
                    Prompt: string.Empty,
                    ProviderId: targetCfg.ProviderId,
                    Model: targetCfg.DefaultModel,
                    FetchUrl: clipUrl.AbsoluteUri));

            var shortUrl = IconCatalog.FormatShortTitle($"{clipUrl.Host}{clipUrl.AbsolutePath}", 34);
            items.Add(new ListItem(urlSummarizePage)
            {
                Section = "剪贴板网页",
                Title = $"抓取网页并总结：{shortUrl}",
                Subtitle = $"使用 {targetCfg.GetShortDisplayTag()} · {targetCfg.DefaultModel} 抓取正文并提炼要点",
                Icon = IconCatalog.Clipboard,
                Tags =
                [
                    new Tag("网页抓取")
                    {
                        Foreground = IconCatalog.StreamingColor,
                        Background = IconCatalog.StreamingBackground,
                    },
                    IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel, targetCfg),
                ],
                Details = new Details
                {
                    Title = "剪贴板链接已识别",
                    HeroImage = IconCatalog.GetModelIcon(targetCfg, targetCfg.DefaultModel),
                    Body = $"检测到剪贴板包含网页链接：\n\n`{clipUrl.AbsoluteUri}`\n\n按 `Enter` 自动抓取正文并总结；也可直接在上方输入具体问题（如“提炼 API 变更点”）。",
                    Size = ContentSize.Small,
                },
            });
        }
        else if (clip.HasAny)
        {
            var clipChatPage = ChatSessionPage.CreateForDeferredPrompt(
                _services,
                new DeferredPromptRequest(
                    Prompt: string.Empty,
                    ProviderId: targetCfg.ProviderId,
                    Model: targetCfg.DefaultModel,
                    AttachClipboard: true));

            items.Add(new ListItem(clipChatPage)
            {
                Section = "剪贴板",
                Title = $"一键分析当前剪贴板（{clip.FormatSummary()}）",
                Subtitle = $"使用 {targetCfg.GetShortDisplayTag()} · {targetCfg.DefaultModel}",
                Icon = IconCatalog.Clipboard,
                Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel, targetCfg)],
                Details = new Details
                {
                    Title = "剪贴板预览",
                    HeroImage = IconCatalog.GetModelIcon(targetCfg, targetCfg.DefaultModel),
                    Body = clip.FormatPreviewMarkdown(340),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "目标模型",
                            Data = new DetailsTags { Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel, targetCfg)] },
                        },
                    ],
                },
                MoreCommands =
                [
                    new CommandContextItem(multilinePage)
                    {
                        Title = "多行输入与文件 / 图片附件",
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(switchModelPage)
                    {
                        Title = "切换默认模型",
                        Icon = IconCatalog.SwitchModel,
                        RequestedShortcut = KeyboardShortcuts.SwitchModel,
                    },
                ],
            });
        }

        // 3. Built-in /web search shortcut + Dynamic Slash templates from SQLite with Tab TextToSuggest autocomplete
        var activeSearchEngineShort = WebSearchEngineMetadata.GetShortName(global.WebSearchEngine);
        items.Add(new ListItem(new AnonymousCommand(() => SearchText = "/web ")
        {
            Name = "填入 /web",
            Icon = IconCatalog.WebSearch,
            Result = CommandResult.KeepOpen(),
        })
        {
            Section = "快捷模板（按 Tab 补全）",
            Title = "/web  联网搜索并回答",
            Subtitle = $"强制联网检索最新资料并附来源链接 · 当前引擎：{activeSearchEngineShort}",
            Icon = IconCatalog.WebSearch,
            Tags =
            [
                IconCatalog.CreateSemanticTag(activeSearchEngineShort, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground),
            ],
            TextToSuggest = "/web ",
            Details = new Details
            {
                Title = "/web · 实时联网搜索",
                Body = $"按 `Tab` 补全 `/web ` 后输入问题（支持组合如 `@ds /web .NET 10 新特性`），模型将优先调用 `web_search` 与 `fetch_webpage` 核实最新公开资料并附上引用链接。\n\n- **当前搜索引擎**：{WebSearchEngineMetadata.GetDisplayName(global.WebSearchEngine)}",
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(webSearchConfigPage)
                {
                    Title = "配置联网搜索引擎与 API Key",
                    Icon = IconCatalog.WebSearch,
                },
                new CommandContextItem(new ToolsListPage(_services))
                {
                    Title = "管理全部 AI 工具（Tools）",
                    Icon = IconCatalog.Tools,
                },
            ],
        });

        foreach (var tmpl in allTemplates)
        {
            var tmplPrefix = tmpl.NormalizedCommandWithSpace;
            var tmplProviderCfg = !string.IsNullOrWhiteSpace(tmpl.DefaultProviderId)
                ? _services.Repository.GetProviderConfig(tmpl.DefaultProviderId)
                : targetCfg;
            var tmplModel = !string.IsNullOrWhiteSpace(tmpl.DefaultModel)
                ? tmpl.DefaultModel
                : tmplProviderCfg.DefaultModel;

            var tmplDetails = new Details
            {
                Title = $"{tmpl.Command} · {tmpl.Title}",
                HeroImage = IconCatalog.GetModelIcon(tmplProviderCfg, tmplModel),
                Body = tmpl.AttachClipboard
                    ? $"按 `Tab` 补全 `{tmplPrefix}` 后继续输入指令，提交时将自动附带当前剪贴板。\n\n{clip.FormatPreviewMarkdown(220)}"
                    : $"按 `Tab` 补全 `{tmplPrefix}` 后直接输入问题，回车即按该角色预设流式回答。\n\n> **角色预设**：{tmpl.SystemPrompt}",
                Size = ContentSize.Small,
            };

            ICommand tmplCommand = tmpl.AttachClipboard && clip.HasAny
                ? ChatSessionPage.CreateForDeferredPrompt(
                    _services,
                    new DeferredPromptRequest(
                        Prompt: string.Empty,
                        ProviderId: tmplProviderCfg.ProviderId,
                        Model: tmplModel,
                        SystemPrompt: string.IsNullOrWhiteSpace(tmpl.SystemPrompt) ? null : tmpl.SystemPrompt,
                        AttachClipboard: true))
                : new AnonymousCommand(() => SearchText = tmplPrefix)
                {
                    Name = $"填入 {tmpl.Command}",
                    Icon = IconCatalog.TemplateSlash,
                    Result = CommandResult.KeepOpen(),
                };

            var tmplTags = new List<ITag>();
            if (!string.IsNullOrWhiteSpace(tmpl.DefaultModel))
            {
                tmplTags.Add(IconCatalog.CreateModelTag(tmplProviderCfg.ProviderId, tmplModel));
            }

            items.Add(new ListItem(tmplCommand)
            {
                Section = "快捷模板（按 Tab 补全）",
                Title = $"{tmpl.Command}  {tmpl.Title}",
                Subtitle = tmpl.Subtitle,
                Icon = tmpl.AttachClipboard ? IconCatalog.Clipboard : IconCatalog.TemplateSlash,
                Tags = [.. tmplTags],
                TextToSuggest = tmplPrefix,
                Details = tmplDetails,
                MoreCommands =
                [
                    new CommandContextItem(templatesPage)
                    {
                        Title = "管理自定义快捷模板库",
                        Icon = IconCatalog.Edit,
                    },
                ],
            });
        }

        // 4. Multiline / attachment form, template library & model settings
        items.Add(new ListItem(multilinePage)
        {
            Section = "更多输入方式",
            Title = "多行输入与文件 / 图片附件",
            Subtitle = "粘贴多段代码、上传本地文档或添加多模态截图提问",
            Icon = IconCatalog.AttachFile,
            MoreCommands =
            [
                new CommandContextItem(switchModelPage)
                {
                    Title = "切换默认模型",
                    Icon = IconCatalog.SwitchModel,
                    RequestedShortcut = KeyboardShortcuts.SwitchModel,
                },
                new CommandContextItem(providerConfigPage)
                {
                    Title = "配置 AI 服务商与 API",
                    Icon = IconCatalog.ProviderConfig,
                    RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
                },
            ],
        });

        items.Add(new ListItem(templatesPage)
        {
            Section = "更多输入方式",
            Title = "管理快捷提示词模板库",
            Subtitle = "新增 /pr /sql /commit 等自定义斜杠指令与模型绑定",
            Icon = IconCatalog.TemplateSlash,
        });

        items.Add(new ListItem(new NewSessionPage(_services))
        {
            Section = "更多输入方式",
            Title = "新建定制 AI 会话",
            Subtitle = "指定会话标题、System Prompt 角色与专属模型",
            Icon = IconCatalog.NewSession,
        });

        items.Add(new ListItem(switchModelPage)
        {
            Section = "更多输入方式",
            Title = "切换默认 AI 模型",
            Subtitle = $"当前默认：{targetCfg.DisplayName} · {targetCfg.DefaultModel}",
            Icon = IconCatalog.SwitchModel,
            Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel)],
        });

        return [.. items];
    }

    private IListItem[] BuildActivePromptItems(
        string rawQuery,
        GlobalChatSettings global,
        IReadOnlyList<ProviderConfig> allProviders,
        IReadOnlyList<PromptTemplate> allTemplates,
        ClipboardSnapshot clip)
    {
        var parsed = QuickPromptParser.Parse(rawQuery, allTemplates, allProviders);
        var items = new List<IListItem>();

        if (parsed.ActionKind is QuickActionKind.Remember or QuickActionKind.OpenMemories)
        {
            return BuildMemorySlashItems(parsed);
        }

        if (parsed.ActionKind is QuickActionKind.AddTodo or QuickActionKind.OpenTodos)
        {
            return BuildTodoSlashItems(parsed);
        }

        // Offer inline Tab completion when user is typing a slash template or @provider prefix
        if (parsed.IsIncompleteTrigger)
        {
            var token = rawQuery.Trim();
            if (token.StartsWith('/') &&
                ("/mem".StartsWith(token, StringComparison.OrdinalIgnoreCase) ||
                 "/remember".StartsWith(token, StringComparison.OrdinalIgnoreCase)))
            {
                items.Add(new ListItem(new MemoriesListPage(_services))
                {
                    Section = "指令补全（按 Tab 或 Enter）",
                    Title = "/mem  长期记忆库 / 快速记入记忆",
                    Subtitle = "Enter 直达长期记忆库 · 按 Tab 补全 /mem 后输入正文零延迟入库",
                    Icon = IconCatalog.Memory,
                    TextToSuggest = "/mem ",
                });
            }

            if (token.StartsWith('/') && "/todo".StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new ListItem(new TodoListPage(_services))
                {
                    Section = "指令补全（按 Tab 或 Enter）",
                    Title = "/todo  AI 待办清单 / 快速新建待办",
                    Subtitle = "Enter 直达待办清单 · 按 Tab 补全 /todo 后输入内容（支持 !高 #标签 @明天 14:00）",
                    Icon = IconCatalog.TodoList,
                    TextToSuggest = "/todo ",
                });
            }

            if (token.StartsWith('/') &&
                ("/web".StartsWith(token, StringComparison.OrdinalIgnoreCase) ||
                 "/search".StartsWith(token, StringComparison.OrdinalIgnoreCase)))
            {
                var engineShort = WebSearchEngineMetadata.GetShortName(global.WebSearchEngine);
                items.Add(new ListItem(new AnonymousCommand(() => SearchText = "/web ")
                {
                    Name = "使用 /web 联网搜索",
                    Icon = IconCatalog.WebSearch,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Section = "指令补全（按 Tab 或 Enter）",
                    Title = "/web  联网搜索并回答",
                    Subtitle = $"按 Tab 补全 /web 后输入问题 · 当前引擎：{engineShort}（支持与 @服务商 组合）",
                    Icon = IconCatalog.WebSearch,
                    TextToSuggest = "/web ",
                    MoreCommands =
                    [
                        new CommandContextItem(new WebSearchConfigListPage(_services))
                        {
                            Title = "配置联网搜索引擎",
                            Icon = IconCatalog.WebSearch,
                        },
                    ],
                });
            }

            foreach (var tmpl in allTemplates)
            {
                if (token.StartsWith('/') && tmpl.Command.StartsWith(token, StringComparison.OrdinalIgnoreCase))
                {
                    var prefix = tmpl.NormalizedCommandWithSpace;
                    items.Add(new ListItem(new AnonymousCommand(() => SearchText = prefix)
                    {
                        Name = $"使用 {tmpl.Command}",
                        Icon = IconCatalog.TemplateSlash,
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Section = "指令补全（按 Tab 或 Enter）",
                        Title = $"{tmpl.Command}  {tmpl.Title}",
                        Subtitle = tmpl.Subtitle,
                        Icon = tmpl.AttachClipboard ? IconCatalog.Clipboard : IconCatalog.TemplateSlash,
                        TextToSuggest = prefix,
                    });
                }
            }

            foreach (var providerHint in QuickPromptParser.BuildProviderShortcuts(allProviders))
            {
                if (token.StartsWith('@') && providerHint.Token.TrimEnd().StartsWith(token, StringComparison.OrdinalIgnoreCase))
                {
                    var pCfg = _services.Repository.GetProviderConfig(providerHint.ProviderId);
                    var pIcon = IconCatalog.GetProviderIcon(pCfg);
                    items.Add(new ListItem(new AnonymousCommand(() => SearchText = providerHint.Token)
                    {
                        Name = $"路由至 {providerHint.DisplayLabel}",
                        Icon = pIcon,
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Section = "临时指定服务商（按 Tab 或 Enter）",
                        Title = $"{providerHint.Token.Trim()}  使用 {providerHint.DisplayLabel}",
                        Subtitle = $"默认模型：{pCfg.DefaultModel}",
                        Icon = pIcon,
                        Tags = [IconCatalog.CreateModelTag(pCfg.ProviderId, pCfg.DefaultModel, pCfg)],
                        TextToSuggest = providerHint.Token,
                    });
                }
            }

            if (token.StartsWith('@'))
            {
                var modelQuery = token[1..];
                foreach (var modelHint in QuickPromptParser.BuildModelShortcuts(allProviders))
                {
                    if (modelHint.Token.TrimEnd().StartsWith(token, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrEmpty(modelQuery) &&
                         (modelHint.ModelId.Contains(modelQuery, StringComparison.OrdinalIgnoreCase) ||
                          modelHint.DisplayName.Contains(modelQuery, StringComparison.OrdinalIgnoreCase))))
                    {
                        var mCfg = _services.Repository.GetProviderConfig(modelHint.ProviderId);
                        var mIcon = IconCatalog.GetModelIcon(mCfg, modelHint.ModelId);
                        items.Add(new ListItem(new AnonymousCommand(() => SearchText = modelHint.Token)
                        {
                            Name = $"使用模型 {modelHint.DisplayName}",
                            Icon = mIcon,
                            Result = CommandResult.KeepOpen(),
                        })
                        {
                            Section = "快捷指定已启用模型（按 Tab 或 Enter）",
                            Title = $"{modelHint.Token.Trim()}  {modelHint.DisplayName}",
                            Subtitle = $"{modelHint.ProviderDisplayLabel} · {modelHint.ModelId}",
                            Icon = mIcon,
                            TextToSuggest = modelHint.Token,
                        });
                    }
                }
            }

            if (items.Count > 0)
            {
                return [.. items];
            }
        }

        var promptText = parsed.CleanPrompt;
        if (string.IsNullOrWhiteSpace(promptText) && !parsed.ForceAttachClipboard)
        {
            promptText = rawQuery;
        }

        var targetCfg = ResolveTargetProviderConfig(parsed.ProviderIdOverride, global);
        var resolvedModel = !string.IsNullOrWhiteSpace(parsed.ModelIdOverride)
            ? parsed.ModelIdOverride
            : targetCfg.DefaultModel;
        var providerShort = targetCfg.GetShortDisplayTag();
        var attachClipPrimary = parsed.ForceAttachClipboard;
        var hasClipUrl = WebPageContentFetcher.TryExtractSingleHttpUrl(clip.Text, out var clipUrl) && clipUrl is not null;

        var directPage = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: promptText,
                ProviderId: targetCfg.ProviderId,
                Model: resolvedModel,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: attachClipPrimary,
                ForceWebSearch: parsed.ForceWebSearch));

        var forceWebPage = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: promptText,
                ProviderId: targetCfg.ProviderId,
                Model: resolvedModel,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: attachClipPrimary,
                ForceWebSearch: true));

        var withClipboardPage = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: promptText,
                ProviderId: targetCfg.ProviderId,
                Model: resolvedModel,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: !hasClipUrl,
                FetchUrl: hasClipUrl ? clipUrl!.AbsoluteUri : null,
                ForceWebSearch: parsed.ForceWebSearch));

        var multilineWithDraftPage = new QuickAskPage(_services, initialDraftPrompt: promptText);
        var switchModelPage = new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () =>
        {
            UpdateAccentFromSelection();
            RaiseItemsChanged();
        });

        var titlePrefix = !string.IsNullOrWhiteSpace(parsed.PresetTitle)
            ? $"[{parsed.PresetTitle}] "
            : attachClipPrimary
                ? "[附剪贴板] "
                : string.Empty;
        var titlePrompt = string.IsNullOrWhiteSpace(promptText) ? "分析当前剪贴板内容" : promptText;

        var primaryTags = new List<ITag>
        {
            IconCatalog.CreateModelTag(targetCfg.ProviderId, resolvedModel),
        };
        if (parsed.ForceWebSearch)
        {
            primaryTags.Insert(0, IconCatalog.CreateSemanticTag("联网搜索", IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground, IconCatalog.WebSearch));
        }

        if (!targetCfg.HasApiKey && !IsLocalBaseUrl(targetCfg.BaseUrl))
        {
            primaryTags.Add(new Tag("未配密钥")
            {
                Foreground = IconCatalog.PausedColor,
                Background = IconCatalog.PausedBackground,
            });
        }

        var primaryMore = new List<IContextItem>();
        if ((clip.HasAny || hasClipUrl) && !attachClipPrimary)
        {
            primaryMore.Add(new CommandContextItem(withClipboardPage)
            {
                Title = hasClipUrl
                    ? $"抓取剪贴板网页并结合提问（{clipUrl!.Host}）"
                    : $"结合剪贴板提问（{clip.FormatSummary()}）",
                Subtitle = hasClipUrl ? "自动抓取链接正文作为背景参考" : "自动附带当前剪贴板文本或截图一起发送",
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });
        }

        if (!parsed.ForceWebSearch)
        {
            primaryMore.Add(new CommandContextItem(forceWebPage)
            {
                Title = $"联网搜索并提问（{WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)}）",
                Subtitle = "显式要求 AI 先联网查证最新公开资料再作答",
                Icon = IconCatalog.WebSearch,
                RequestedShortcut = KeyboardShortcuts.ToggleWebSearch,
            });
        }

        primaryMore.Add(new CommandContextItem(multilineWithDraftPage)
        {
            Title = "转入多行 / 附件表单继续编辑",
            Subtitle = "携带当前问题并支持换行、上传文件或图片",
            Icon = IconCatalog.AttachFile,
            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
        });

        primaryMore.Add(new CommandContextItem(switchModelPage)
        {
            Title = "切换默认 AI 模型",
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        primaryMore.Add(new CommandContextItem(new ProviderConfigListPage(_services))
        {
            Title = "配置 AI 服务商与 API",
            Icon = IconCatalog.ProviderConfig,
            RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
        });

        var webSuffix = parsed.ForceWebSearch
            ? $" · 联网引擎：{WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)}"
            : string.Empty;

        items.Add(new ListItem(directPage)
        {
            Section = "立即提问",
            Title = $"{titlePrefix}{IconCatalog.FormatShortTitle(titlePrompt, 36)}",
            Subtitle = $"{providerShort} · {resolvedModel}{webSuffix}{(attachClipPrimary && clip.HasAny ? $" · 附带 {clip.FormatSummary()}" : string.Empty)}",
            Icon = parsed.ForceWebSearch ? IconCatalog.WebSearch : IconCatalog.GetModelIcon(targetCfg, resolvedModel),
            Tags = [.. primaryTags],
            Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, promptText, parsed, attachClipPrimary ? clip : null),
            MoreCommands = [.. primaryMore],
        });

        if (hasClipUrl && !attachClipPrimary)
        {
            items.Add(new ListItem(withClipboardPage)
            {
                Section = "立即提问",
                Title = $"结合剪贴板网页提问：{IconCatalog.FormatShortTitle(titlePrompt, 26)}",
                Subtitle = $"抓取 {clipUrl!.Host} 正文 · {providerShort} · {resolvedModel}",
                Icon = IconCatalog.Clipboard,
                Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, $"{promptText}\n\n**目标链接**：`{clipUrl.AbsoluteUri}`", parsed, null),
            });
        }
        else if (clip.HasAny && !attachClipPrimary)
        {
            items.Add(new ListItem(withClipboardPage)
            {
                Section = "立即提问",
                Title = $"结合剪贴板提问：{IconCatalog.FormatShortTitle(titlePrompt, 28)}",
                Subtitle = $"附带 {clip.FormatSummary()} · {providerShort} · {resolvedModel}",
                Icon = IconCatalog.Clipboard,
                Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, promptText, parsed, clip),
                MoreCommands =
                [
                    new CommandContextItem(multilineWithDraftPage)
                    {
                        Title = "转入多行 / 附件表单继续编辑",
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        items.Add(new ListItem(multilineWithDraftPage)
        {
            Section = "更多输入方式",
            Title = "在多行 / 附件表单中继续编辑",
            Subtitle = "带入当前草稿，添加多行代码、文件或图片附件",
            Icon = IconCatalog.AttachFile,
            Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, promptText, parsed, null),
        });

        return [.. items];
    }

    private IListItem[] BuildMemorySlashItems(ParsedQuickPrompt parsed)
    {
        var memoriesPage = new MemoriesListPage(_services);
        if (parsed.ActionKind == QuickActionKind.OpenMemories)
        {
            var counts = _services.Repository.GetMemorySummaryCounts();
            return
            [
                new ListItem(memoriesPage)
                {
                    Section = "长期记忆库",
                    Title = "打开 AI 长期记忆库 · Memory",
                    Subtitle = $"共 {counts.Total} 条记忆 · {counts.Enabled} 条已启用 · {counts.Pinned} 条常驻 · 按 Tab 补全 /mem 速记",
                    Icon = IconCatalog.Memory,
                    TextToSuggest = "/mem ",
                    Tags =
                    [
                        IconCatalog.CreateSemanticTag($"{counts.Enabled} 条启用", IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
                    ],
                    Details = new Details
                    {
                        Title = "AI 长期记忆库",
                        Body = "按 `Enter` 直接进入记忆库管理；或按 `Tab` 补全 `/mem ` 后输入内容回车零延迟入库（不消耗 LLM Token）。",
                        Size = ContentSize.Small,
                    },
                },
            ];
        }

        var content = parsed.CleanPrompt;
        var derivedTitle = UserMemory.DeriveShortTitle(content);
        var quickSaveCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SaveMemory(new UserMemory
            {
                Title = derivedTitle,
                Content = content,
                Category = MemoryCategories.Fact,
                IsEnabled = true,
                IsPinned = false,
            });
            SetSearchNoUpdate(string.Empty);
            _services.TaskManager.NotifyMemoriesChanged();
            RaiseItemsChanged();
        })
        {
            Name = "记入长期记忆",
            Icon = IconCatalog.Memory,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已记入长期记忆「{IconCatalog.FormatShortTitle(derivedTitle, 18)}」（零 Token 消耗）",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var editFormPage = new EditMemoryFormPage(_services, existingMemory: null, initialDraftContent: content);

        return
        [
            new ListItem(quickSaveCmd)
            {
                Section = "零延迟记入长期记忆",
                Title = $"记住：{IconCatalog.FormatShortTitle(content, 34)}",
                Subtitle = "Enter 零 Token 本地落库 · Ctrl+L 打开表单配置分类、关键词与常驻置顶",
                Icon = IconCatalog.Memory,
                Tags =
                [
                    IconCatalog.CreateSemanticTag("本地速记", IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
                ],
                Details = new Details
                {
                    Title = derivedTitle,
                    Body = $"**记忆正文**\n\n{content}\n\n按 `Enter` 立即本地入库；按 `Ctrl+L` 进入表单设置分类或常驻置顶。",
                    Size = ContentSize.Small,
                },
                MoreCommands =
                [
                    new CommandContextItem(editFormPage)
                    {
                        Title = "转入表单编辑分类与常驻置顶",
                        Icon = IconCatalog.Edit,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(memoriesPage)
                    {
                        Title = "打开 AI 长期记忆库",
                        Icon = IconCatalog.Memory,
                    },
                ],
            },
            new ListItem(memoriesPage)
            {
                Section = "长期记忆库",
                Title = "打开 AI 长期记忆库管理",
                Subtitle = "浏览、筛选、置顶或备份全部本地长期记忆",
                Icon = IconCatalog.Memory,
            },
        ];
    }

    private IListItem[] BuildTodoSlashItems(ParsedQuickPrompt parsed)
    {
        var todoPage = new TodoListPage(_services);
        if (parsed.ActionKind == QuickActionKind.OpenTodos)
        {
            var counts = _services.Repository.GetTodoSummaryCounts();
            return
            [
                new ListItem(todoPage)
                {
                    Section = "AI 待办清单",
                    Title = "打开 AI 待办清单 · Todo",
                    Subtitle = $"待完成 {counts.OpenCount} · 今日到期 {counts.DueTodayCount} · 逾期 {counts.OverdueCount} · 按 Tab 补全 /todo 速记",
                    Icon = IconCatalog.TodoList,
                    TextToSuggest = "/todo ",
                    Tags =
                    [
                        IconCatalog.CreateSemanticTag($"{counts.OpenCount} 项待办", IconCatalog.TodoAccent, IconCatalog.StreamingBackground),
                    ],
                    Details = new Details
                    {
                        Title = "AI 待办清单 · Todo",
                        Body = "按 `Enter` 打开待办清单；或按 `Tab` 补全 `/todo ` 后输入内容（支持 `!高` `!紧急` `#工作` `@明天 14:00`）零延迟速记。",
                        Size = ContentSize.Small,
                    },
                },
            ];
        }

        var parsedTodo = TodoQuickInputParser.Parse(parsed.CleanPrompt);
        var tags = new List<ITag>(3);
        if (parsedTodo.HasExplicitPriority || parsedTodo.Priority >= TodoPriority.High)
        {
            tags.Add(IconCatalog.CreateSemanticTag(
                TodoMetadata.GetPriorityDisplayName(parsedTodo.Priority),
                parsedTodo.Priority == TodoPriority.Urgent ? IconCatalog.ErrorColor : IconCatalog.PausedColor,
                parsedTodo.Priority == TodoPriority.Urgent ? IconCatalog.ErrorBackground : IconCatalog.PausedBackground,
                IconCatalog.PriorityFlag));
        }

        if (!string.IsNullOrWhiteSpace(parsedTodo.Category))
        {
            tags.Add(IconCatalog.CreateSemanticTag($"#{parsedTodo.Category}", IconCatalog.PinnedColor, IconCatalog.PinnedBackground));
        }

        if (!string.IsNullOrWhiteSpace(parsedTodo.DueDisplayLabel))
        {
            tags.Add(IconCatalog.CreateSemanticTag(
                parsedTodo.DueDisplayLabel,
                IconCatalog.TodoAccent,
                IconCatalog.StreamingBackground,
                parsedTodo.RemindAtUtc.HasValue ? IconCatalog.ReminderBell : IconCatalog.Calendar));
        }

        var quickSaveCmd = new AnonymousCommand(() =>
        {
            _services.Repository.SaveTodo(parsedTodo.ToTodoItem());
            SetSearchNoUpdate(string.Empty);
            _services.TaskManager.NotifyTodosChanged();
            RaiseItemsChanged();
        })
        {
            Name = "快速新建待办",
            Icon = IconCatalog.TodoList,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已新建待办「{IconCatalog.FormatShortTitle(parsedTodo.Title, 18)}」",
                Result = CommandResult.KeepOpen(),
            }),
        };

        var editFormPage = new EditTodoFormPage(_services, existingTodo: null, initialDraft: parsedTodo);
        var previewParts = new List<string>(3) { $"优先级：{TodoMetadata.GetPriorityDisplayName(parsedTodo.Priority)}" };
        if (!string.IsNullOrWhiteSpace(parsedTodo.Category))
        {
            previewParts.Add($"分类：#{parsedTodo.Category}");
        }

        if (!string.IsNullOrWhiteSpace(parsedTodo.DueDisplayLabel))
        {
            previewParts.Add(parsedTodo.RemindAtUtc.HasValue ? $"截止并提醒：{parsedTodo.DueDisplayLabel}" : $"截止：{parsedTodo.DueDisplayLabel}");
        }

        return
        [
            new ListItem(quickSaveCmd)
            {
                Section = "零延迟新建待办",
                Title = $"新建待办：{IconCatalog.FormatShortTitle(parsedTodo.Title, 32)}",
                Subtitle = $"{string.Join(" · ", previewParts)} · Enter 立即创建 · Ctrl+L 完整表单",
                Icon = IconCatalog.TodoList,
                Tags = [.. tags],
                Details = new Details
                {
                    Title = parsedTodo.Title,
                    Body = $"**解析结果**：{string.Join(" · ", previewParts)}\n\n按 `Enter` 立即本地入库（零 Token）；按 `Ctrl+L` 转入完整表单补充备注与提醒时间。",
                    Size = ContentSize.Small,
                },
                MoreCommands =
                [
                    new CommandContextItem(editFormPage)
                    {
                        Title = "转入完整表单补充备注与提醒",
                        Icon = IconCatalog.Edit,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(todoPage)
                    {
                        Title = "打开 AI 待办清单",
                        Icon = IconCatalog.TodoList,
                    },
                ],
            },
            new ListItem(todoPage)
            {
                Section = "AI 待办清单",
                Title = "打开 AI 待办清单管理",
                Subtitle = "按逾期 / 今日 / 进行中分组查看并让 AI 拆解待办",
                Icon = IconCatalog.TodoList,
            },
        ];
    }

    private void RunDetectLocalOllama()
    {
        var status = new StatusMessage
        {
            Message = "正在探测本机 Ollama 服务（http://localhost:11434/v1）…",
            State = MessageState.Info,
            Progress = new ProgressState { IsIndeterminate = true },
        };
        ExtensionHost.ShowStatus(status, StatusContext.Page);

        _ = Task.Run(async () =>
        {
            try
            {
                var preset = _services.ModelCatalog.GetCustomPresets().First(p => p.PresetId == "ollama");
                var ollamaCfg = ProviderConfig.CreateFromCustomPreset(preset, "ollama");
                var provider = _services.ProviderFactory.GetProvider(ollamaCfg);
                var settings = _services.SettingsManager.GetSnapshot() with { TimeoutSeconds = 5 };
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var fetchResult = await provider.FetchModelsAsync(ollamaCfg, string.Empty, settings, cts.Token).ConfigureAwait(false);
                ExtensionHost.HideStatus(status);

                if (fetchResult.Success && fetchResult.Models.Count > 0)
                {
                    ollamaCfg.MergeFetchedModels(fetchResult.Models);
                    ollamaCfg.DefaultModel = fetchResult.Models[0].Id;
                    _services.Repository.SaveProviderConfig(ollamaCfg);
                    _services.InvalidateQuickAskMetadataCache();
                    _services.SettingsManager.SetDefaultProvider(ollamaCfg.ProviderId, ollamaCfg.DisplayName);
                    UpdateAccentFromSelection();
                    RaiseItemsChanged();

                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = $"已接入本地 Ollama（共 {fetchResult.Models.Count} 个模型，默认：{ollamaCfg.DefaultModel}）",
                        State = MessageState.Success,
                    }).Show();
                }
                else
                {
                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = "未检测到运行中的本地 Ollama（请先启动 Ollama 并拉取至少一个模型）",
                        State = MessageState.Warning,
                    }).Show();
                }
            }
            catch
            {
                ExtensionHost.HideStatus(status);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = "未检测到本地 Ollama（http://localhost:11434 未响应）",
                    State = MessageState.Warning,
                }).Show();
            }
        });
    }

    private ProviderConfig ResolveTargetProviderConfig(string? providerOverride, GlobalChatSettings global)
    {
        if (!string.IsNullOrWhiteSpace(providerOverride))
        {
            return _services.Repository.GetProviderConfig(providerOverride);
        }

        var filterId = _filters.CurrentFilterId;
        if (!string.IsNullOrWhiteSpace(filterId) && filterId.StartsWith("provider:", StringComparison.OrdinalIgnoreCase))
        {
            return _services.Repository.GetProviderConfig(filterId["provider:".Length..]);
        }

        return _services.Repository.GetProviderConfig(global.DefaultProviderId);
    }

    private void UpdateAccentFromSelection()
    {
        var global = _services.SettingsManager.GetSnapshot();
        var cfg = ResolveTargetProviderConfig(null, global);
        AccentColor = IconCatalog.GetProviderAccentColor(cfg);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh && string.IsNullOrWhiteSpace(SearchText))
        {
            RaiseItemsChanged();
        }
    }

    private static bool IsLocalBaseUrl(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback ||
               string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetResumePriority(SessionRunStatus status) => status switch
    {
        SessionRunStatus.CompletedUnread => 4,
        SessionRunStatus.Streaming or SessionRunStatus.Pending => 3,
        SessionRunStatus.Error or SessionRunStatus.Paused => 2,
        _ => 1,
    };

    private static Details BuildPromptPreviewDetails(
        ProviderConfig cfg,
        string resolvedModel,
        string promptText,
        ParsedQuickPrompt parsed,
        ClipboardSnapshot? clipboardToAttach)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(promptText))
        {
            sb.Append("**提问内容**\n\n").Append(promptText);
        }

        if (!string.IsNullOrWhiteSpace(parsed.PresetTitle))
        {
            sb.Append("\n\n> **角色预设**：").Append(parsed.PresetTitle);
        }

        if (clipboardToAttach is { HasAny: true })
        {
            sb.Append("\n\n---\n\n").Append(clipboardToAttach.FormatPreviewMarkdown(240));
        }

        var tags = new List<ITag>
        {
            IconCatalog.CreateModelTag(cfg.ProviderId, resolvedModel, cfg),
        };
        if (!string.IsNullOrWhiteSpace(parsed.PresetKey))
        {
            tags.Add(new Tag(parsed.PresetKey)
            {
                Foreground = IconCatalog.PinnedColor,
                Background = IconCatalog.PinnedBackground,
            });
        }

        return new Details
        {
            Title = $"{cfg.DisplayName} · {resolvedModel}",
            HeroImage = IconCatalog.GetModelIcon(cfg, resolvedModel),
            Body = sb.ToString().Trim(),
            Size = ContentSize.Medium,
            Metadata =
            [
                new DetailsElement
                {
                    Key = "请求配置",
                    Data = new DetailsTags { Tags = [.. tags] },
                },
            ],
        };
    }

    private static Details BuildSessionResumeDetails(
        ChatSession session,
        SessionRunStatus status,
        ChatTurn? latestTurn,
        ChatRuntimeSnapshot? live)
    {
        var tags = new List<ITag>();
        var statusTag = IconCatalog.CreateStatusTag(status, live);
        if (statusTag is not null)
        {
            tags.Add(statusTag);
        }

        tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
            Body = MarkdownConversationFormatter.FormatSessionPreviewMarkdown(session, latestTurn, live),
            Size = ContentSize.Medium,
            Metadata =
            [
                new DetailsElement
                {
                    Key = "状态与模型",
                    Data = new DetailsTags { Tags = [.. tags] },
                },
                new DetailsElement
                {
                    Key = "最近更新",
                    Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
                },
            ],
        };
    }

    private sealed partial class QuickAskProviderFilters : Filters
    {
        private readonly AppServices _services;

        public QuickAskProviderFilters(AppServices services)
        {
            _services = services;
            CurrentFilterId = "default";
        }

        public override IFilterItem[] GetFilters()
        {
            var global = _services.SettingsManager.GetSnapshot();
            var defaultCfg = _services.Repository.GetProviderConfig(global.DefaultProviderId);
            var list = new List<IFilterItem>
            {
                new Filter
                {
                    Id = "default",
                    Name = $"默认 · {defaultCfg.GetShortDisplayTag()}",
                    Icon = IconCatalog.GetProviderIcon(defaultCfg),
                },
                new Separator("临时切换服务商"),
            };

            foreach (var cfg in _services.Repository.GetAllProviderConfigs().Where(c => c.Enabled))
            {
                list.Add(new Filter
                {
                    Id = $"provider:{cfg.ProviderId}",
                    Name = $"{cfg.GetShortDisplayTag()} ({IconCatalog.ShortenModelName(cfg.DefaultModel)})",
                    Icon = IconCatalog.GetProviderIcon(cfg),
                });
            }

            return [.. list];
        }
    }
}
