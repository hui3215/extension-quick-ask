using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickAskLauncherPage : DynamicListPage, IDisposable
{
    private readonly AppServices _services;
    private readonly bool _subscribed;
    private QuickAskProviderFilters _filters;
    private bool _disposed;

    public QuickAskLauncherPage(AppServices services, bool subscribeLiveEvents = false)
    {
        _services = services;
        _subscribed = subscribeLiveEvents;
        Id = "quickask.cmd.quick";
        Name = UiStrings.LauncherName;
        Title = UiStrings.TopQuickAskTitle;
        Icon = IconCatalog.QuickAsk;
        PlaceholderText = UiStrings.LauncherPlaceholder;
        ShowDetails = true;

        _filters = CreateProviderFilters("default");
        Filters = _filters;

        UpdateAccentFromSelection(useCacheOnly: true);
        if (_subscribed)
        {
            _services.TaskManager.SessionUpdated += OnSessionUpdated;
        }
    }

    internal void RefreshLocalizedChrome()
    {
        if (_disposed)
        {
            return;
        }

        Name = UiStrings.LauncherName;
        Title = UiStrings.TopQuickAskTitle;
        PlaceholderText = UiStrings.LauncherPlaceholder;
        _filters = CreateProviderFilters(_filters.CurrentFilterId);
        Filters = _filters;
        RaiseItemsChanged();
    }

    private QuickAskProviderFilters CreateProviderFilters(string? currentFilterId)
    {
        var filters = new QuickAskProviderFilters(_services, currentFilterId);
        filters.PropChanged += (_, _) =>
        {
            UpdateAccentFromSelection();
            RaiseItemsChanged();
        };
        return filters;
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
        if (_subscribed)
        {
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
        }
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
        var multilinePage = _services.GetSharedQuickAskFormPage();
        var providerConfigPage = new ProviderConfigListPage(_services);
        var webSearchConfigPage = new WebSearchConfigListPage(_services);
        var templatesPage = new PromptTemplatesListPage(_services);

        // 0. Zero-config onboarding when no provider has a key and no local Ollama/localhost is configured
        var hasReadyProvider = allProviders.Any(c => c.Enabled && (c.HasApiKey || IsLocalBaseUrl(c.BaseUrl)));
        if (!hasReadyProvider)
        {
            items.Add(new ListItem(providerConfigPage)
            {
                Section = UiStrings.LauncherSectionOnboarding,
                Title = UiStrings.LauncherOnboardingKeyTitle,
                Subtitle = UiStrings.LauncherOnboardingKeySub,
                Icon = IconCatalog.ProviderConfig,
                Tags =
                [
                    new Tag(UiStrings.LauncherNoKeyTag)
                    {
                        Foreground = IconCatalog.PausedColor,
                        Background = IconCatalog.PausedBackground,
                    },
                ],
                Details = new Details
                {
                    Title = UiStrings.LauncherWelcomeTitle,
                    Body = UiStrings.LauncherWelcomeBody,
                    Size = ContentSize.Small,
                },
            });

            items.Add(new ListItem(new AnonymousCommand(RunDetectLocalOllama)
            {
                Name = UiStrings.LauncherDetectOllamaName,
                Icon = IconCatalog.TestConnection,
                Result = CommandResult.KeepOpen(),
            })
            {
                Section = UiStrings.LauncherSectionOnboarding,
                Title = UiStrings.LauncherDetectOllamaTitle,
                Subtitle = UiStrings.LauncherDetectOllamaSub,
                Icon = IconCatalog.TestConnection,
                Details = new Details
                {
                    Title = UiStrings.LauncherOllamaDetailsTitle,
                    Body = UiStrings.LauncherOllamaDetailsBody,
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
                var itemIcon = IconCatalog.GetStatusOrModelIcon(effStatus, session.ProviderId, session.Model);
                var page = _services.PageRegistry.GetLazyOrExisting(session.Id, session.Title, itemIcon);

                var tags = new List<ITag>();
                var statusTag = IconCatalog.CreateStatusTag(effStatus, live);
                if (statusTag is not null)
                {
                    tags.Add(statusTag);
                }

                tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));

                var subtitle = effStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming && live is not null
                    ? UiStrings.LauncherStreamingSub(live.TotalGeneratedChars, IconCatalog.FormatElapsedSeconds(live.ElapsedMs))
                    : UiStrings.LauncherRecentSub(session.TurnCount, MarkdownConversationFormatter.FormatRelativeTime(session.UpdatedAtUtc));

                items.Add(new ListItem(page)
                {
                    Section = UiStrings.LauncherSectionContinue,
                    Title = IconCatalog.FormatShortTitle(session.Title, 24),
                    Subtitle = subtitle,
                    Icon = itemIcon,
                    Tags = [.. tags],
                    Details = BuildSessionResumeDetails(session, effStatus, latestTurn, live),
                    MoreCommands =
                    [
                        new CommandContextItem(new QuickFollowUpPage(_services, session.Id, initialTitle: session.Title, initialProviderId: session.ProviderId))
                        {
                            Title = UiStrings.TopDirectFollowUp,
                            Icon = IconCatalog.FollowUp,
                            RequestedShortcut = KeyboardShortcuts.SecondaryAction,
                        },
                        new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: false))
                        {
                            Title = UiStrings.TopCopyFullReply,
                            Icon = IconCatalog.Copy,
                            RequestedShortcut = KeyboardShortcuts.CopyFullReply,
                        },
                        new CommandContextItem(SessionCommandBuilder.CreateCopyLatestReplyCommand(_services, session.Id, codeBlockOnly: true))
                        {
                            Title = UiStrings.TopCopyCodeBlock,
                            Icon = IconCatalog.CodeBlock,
                            RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
                        },
                        new CommandContextItem(multilinePage)
                        {
                            Title = UiStrings.TopMultilineFormTitle,
                            Icon = IconCatalog.AttachFile,
                            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                        },
                        new CommandContextItem(switchModelPage)
                        {
                            Title = UiStrings.LauncherSwitchDefaultModel,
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
                Section = UiStrings.LauncherSectionClipWeb,
                Title = UiStrings.LauncherFetchClipWebTitle(shortUrl),
                Subtitle = UiStrings.LauncherFetchClipWebSub(targetCfg.GetShortDisplayTag(), targetCfg.DefaultModel),
                Icon = IconCatalog.Clipboard,
                Tags =
                [
                    new Tag(UiStrings.LauncherWebFetchTag)
                    {
                        Foreground = IconCatalog.StreamingColor,
                        Background = IconCatalog.StreamingBackground,
                    },
                    IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel, targetCfg),
                ],
                Details = new Details
                {
                    Title = UiStrings.LauncherClipUrlDetailsTitle,
                    HeroImage = IconCatalog.GetModelIcon(targetCfg, targetCfg.DefaultModel),
                    Body = UiStrings.LauncherClipUrlDetailsBody(clipUrl.AbsoluteUri),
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
                Section = UiStrings.QuickFollowUpSectionClipboard,
                Title = UiStrings.LauncherAnalyzeClipTitle(clip.FormatSummary()),
                Subtitle = UiStrings.LauncherUsingModelSub(targetCfg.GetShortDisplayTag(), targetCfg.DefaultModel),
                Icon = IconCatalog.Clipboard,
                Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel, targetCfg)],
                Details = new Details
                {
                    Title = UiStrings.LauncherClipPreviewTitle,
                    HeroImage = IconCatalog.GetModelIcon(targetCfg, targetCfg.DefaultModel),
                    Body = clip.FormatPreviewMarkdown(340),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = UiStrings.LauncherTargetModelKey,
                            Data = new DetailsTags { Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel, targetCfg)] },
                        },
                    ],
                },
                MoreCommands =
                [
                    new CommandContextItem(multilinePage)
                    {
                        Title = UiStrings.TopMultilineFormTitle,
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(switchModelPage)
                    {
                        Title = UiStrings.LauncherSwitchDefaultModel,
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
            Name = UiStrings.LauncherFillCommand("/web"),
            Icon = IconCatalog.WebSearch,
            Result = CommandResult.KeepOpen(),
        })
        {
            Section = UiStrings.LauncherSectionTemplates,
            Title = UiStrings.LauncherWebCmdTitle,
            Subtitle = UiStrings.LauncherWebCmdSub(activeSearchEngineShort),
            Icon = IconCatalog.WebSearch,
            Tags =
            [
                IconCatalog.CreateSemanticTag(activeSearchEngineShort, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground),
            ],
            TextToSuggest = "/web ",
            Details = new Details
            {
                Title = UiStrings.LauncherWebDetailsTitle,
                Body = UiStrings.LauncherWebDetailsBody(WebSearchEngineMetadata.GetDisplayName(global.WebSearchEngine)),
                Size = ContentSize.Small,
            },
            MoreCommands =
            [
                new CommandContextItem(webSearchConfigPage)
                {
                    Title = UiStrings.LauncherConfigWebSearch,
                    Icon = IconCatalog.WebSearch,
                },
                new CommandContextItem(new ToolsListPage(_services))
                {
                    Title = UiStrings.LauncherManageAllTools,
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
                    ? UiStrings.LauncherTemplateClipBody(tmplPrefix, clip.FormatPreviewMarkdown(220))
                    : UiStrings.LauncherTemplateRoleBody(tmplPrefix, tmpl.SystemPrompt),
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
                    Name = UiStrings.LauncherFillCommand(tmpl.Command),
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
                Section = UiStrings.LauncherSectionTemplates,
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
                        Title = UiStrings.LauncherManageTemplates,
                        Icon = IconCatalog.Edit,
                    },
                ],
            });
        }

        // 4. Multiline / attachment form, template library & model settings
        items.Add(new ListItem(multilinePage)
        {
            Section = UiStrings.QuickFollowUpSectionMore,
            Title = UiStrings.TopMultilineFormTitle,
            Subtitle = UiStrings.LauncherMultilineSub,
            Icon = IconCatalog.AttachFile,
            MoreCommands =
            [
                new CommandContextItem(switchModelPage)
                {
                    Title = UiStrings.LauncherSwitchDefaultModel,
                    Icon = IconCatalog.SwitchModel,
                    RequestedShortcut = KeyboardShortcuts.SwitchModel,
                },
                new CommandContextItem(providerConfigPage)
                {
                    Title = UiStrings.LauncherConfigProviders,
                    Icon = IconCatalog.ProviderConfig,
                    RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
                },
            ],
        });

        items.Add(new ListItem(templatesPage)
        {
            Section = UiStrings.QuickFollowUpSectionMore,
            Title = UiStrings.LauncherTemplatesEntryTitle,
            Subtitle = UiStrings.LauncherTemplatesEntrySub,
            Icon = IconCatalog.TemplateSlash,
        });

        items.Add(new ListItem(_services.GetSharedNewSessionPage())
        {
            Section = UiStrings.QuickFollowUpSectionMore,
            Title = UiStrings.TopNewSessionTitle,
            Subtitle = UiStrings.LauncherNewSessionSub,
            Icon = IconCatalog.NewSession,
        });

        items.Add(new ListItem(switchModelPage)
        {
            Section = UiStrings.QuickFollowUpSectionMore,
            Title = UiStrings.LauncherSwitchDefaultModelTitle,
            Subtitle = UiStrings.LauncherCurrentDefaultSub(targetCfg.DisplayName, targetCfg.DefaultModel),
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
                    Section = UiStrings.LauncherSectionCompleteCmd,
                    Title = UiStrings.LauncherMemCompleteTitle,
                    Subtitle = UiStrings.LauncherMemCompleteSub,
                    Icon = IconCatalog.Memory,
                    TextToSuggest = "/mem ",
                });
            }

            if (token.StartsWith('/') && "/todo".StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new ListItem(new TodoListPage(_services))
                {
                    Section = UiStrings.LauncherSectionCompleteCmd,
                    Title = UiStrings.LauncherTodoCompleteTitle,
                    Subtitle = UiStrings.LauncherTodoCompleteSub,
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
                    Name = UiStrings.LauncherUseWebCmd,
                    Icon = IconCatalog.WebSearch,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Section = UiStrings.LauncherSectionCompleteCmd,
                    Title = UiStrings.LauncherWebCmdTitle,
                    Subtitle = UiStrings.LauncherWebCompleteSub(engineShort),
                    Icon = IconCatalog.WebSearch,
                    TextToSuggest = "/web ",
                    MoreCommands =
                    [
                        new CommandContextItem(new WebSearchConfigListPage(_services))
                        {
                            Title = UiStrings.LauncherConfigWebSearchShort,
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
                        Name = UiStrings.LauncherUseTemplate(tmpl.Command),
                        Icon = IconCatalog.TemplateSlash,
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Section = UiStrings.LauncherSectionCompleteCmd,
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
                        Name = UiStrings.LauncherRouteProviderName(providerHint.DisplayLabel),
                        Icon = pIcon,
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Section = UiStrings.LauncherSectionTempProvider,
                        Title = UiStrings.LauncherUseProviderTitle(providerHint.Token.Trim(), providerHint.DisplayLabel),
                        Subtitle = UiStrings.LauncherDefaultModelSub(pCfg.DefaultModel),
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
                            Name = UiStrings.LauncherUseModelName(modelHint.DisplayName),
                            Icon = mIcon,
                            Result = CommandResult.KeepOpen(),
                        })
                        {
                            Section = UiStrings.LauncherSectionTempModel,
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

        var multilineWithDraftPage = new QuickAskPage(_services, initialDraftPrompt: promptText, subscribeLiveEvents: false);
        var switchModelPage = new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () =>
        {
            UpdateAccentFromSelection();
            RaiseItemsChanged();
        });

        var titlePrefix = !string.IsNullOrWhiteSpace(parsed.PresetTitle)
            ? $"[{parsed.PresetTitle}] "
            : attachClipPrimary
                ? UiStrings.LauncherAttachClipPrefix
                : string.Empty;
        var titlePrompt = string.IsNullOrWhiteSpace(promptText) ? UiStrings.FallbackAnalyzeClipboard : promptText;

        var primaryTags = new List<ITag>
        {
            IconCatalog.CreateModelTag(targetCfg.ProviderId, resolvedModel),
        };
        if (parsed.ForceWebSearch)
        {
            primaryTags.Insert(0, IconCatalog.CreateSemanticTag(UiStrings.CommonWebSearchTag, IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground, IconCatalog.WebSearch));
        }

        if (!targetCfg.HasApiKey && !IsLocalBaseUrl(targetCfg.BaseUrl))
        {
            primaryTags.Add(new Tag(UiStrings.LauncherNoKeyShortTag)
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
                    ? UiStrings.LauncherFetchClipWebWithPrompt(clipUrl!.Host)
                    : UiStrings.LauncherAskClipWithSummary(clip.FormatSummary()),
                Subtitle = hasClipUrl ? UiStrings.LauncherFetchClipWebWithPromptSub : UiStrings.FallbackAskWithClipboardSubtitle,
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
            });
        }

        if (!parsed.ForceWebSearch)
        {
            primaryMore.Add(new CommandContextItem(forceWebPage)
            {
                Title = UiStrings.LauncherWebAskTitle(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine)),
                Subtitle = UiStrings.LauncherWebAskSub,
                Icon = IconCatalog.WebSearch,
                RequestedShortcut = KeyboardShortcuts.ToggleWebSearch,
            });
        }

        primaryMore.Add(new CommandContextItem(multilineWithDraftPage)
        {
            Title = UiStrings.LauncherToMultilineEditTitle,
            Subtitle = UiStrings.LauncherToMultilineEditSub,
            Icon = IconCatalog.AttachFile,
            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
        });

        primaryMore.Add(new CommandContextItem(switchModelPage)
        {
            Title = UiStrings.LauncherSwitchDefaultModelTitle,
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        primaryMore.Add(new CommandContextItem(new ProviderConfigListPage(_services))
        {
            Title = UiStrings.LauncherConfigProviders,
            Icon = IconCatalog.ProviderConfig,
            RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
        });

        var webSuffix = parsed.ForceWebSearch
            ? UiStrings.LauncherWebEngineSuffix(WebSearchEngineMetadata.GetShortName(global.WebSearchEngine))
            : string.Empty;

        items.Add(new ListItem(directPage)
        {
            Section = UiStrings.ChatAskNowName,
            Title = $"{titlePrefix}{IconCatalog.FormatShortTitle(titlePrompt, 36)}",
            Subtitle = $"{providerShort} · {resolvedModel}{webSuffix}{(attachClipPrimary && clip.HasAny ? UiStrings.LauncherAttachedSummarySuffix(clip.FormatSummary()) : string.Empty)}",
            Icon = parsed.ForceWebSearch ? IconCatalog.WebSearch : IconCatalog.GetModelIcon(targetCfg, resolvedModel),
            Tags = [.. primaryTags],
            Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, promptText, parsed, attachClipPrimary ? clip : null),
            MoreCommands = [.. primaryMore],
        });

        if (hasClipUrl && !attachClipPrimary)
        {
            items.Add(new ListItem(withClipboardPage)
            {
                Section = UiStrings.ChatAskNowName,
                Title = UiStrings.LauncherAskClipWebRowTitle(IconCatalog.FormatShortTitle(titlePrompt, 26)),
                Subtitle = UiStrings.LauncherAskClipWebRowSub(clipUrl!.Host, providerShort, resolvedModel),
                Icon = IconCatalog.Clipboard,
                Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, UiStrings.LauncherTargetUrlMd(promptText, clipUrl.AbsoluteUri), parsed, null),
            });
        }
        else if (clip.HasAny && !attachClipPrimary)
        {
            items.Add(new ListItem(withClipboardPage)
            {
                Section = UiStrings.ChatAskNowName,
                Title = UiStrings.LauncherAskClipRowTitle(IconCatalog.FormatShortTitle(titlePrompt, 28)),
                Subtitle = UiStrings.LauncherAskClipRowSub(clip.FormatSummary(), providerShort, resolvedModel),
                Icon = IconCatalog.Clipboard,
                Details = BuildPromptPreviewDetails(targetCfg, resolvedModel, promptText, parsed, clip),
                MoreCommands =
                [
                    new CommandContextItem(multilineWithDraftPage)
                    {
                        Title = UiStrings.LauncherToMultilineEditTitle,
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        items.Add(new ListItem(multilineWithDraftPage)
        {
            Section = UiStrings.QuickFollowUpSectionMore,
            Title = UiStrings.QuickFollowUpContinueInFormTitle,
            Subtitle = UiStrings.LauncherEditDraftSub,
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
                    Section = UiStrings.LauncherSectionMemory,
                    Title = UiStrings.FallbackOpenMemoriesTitle,
                    Subtitle = UiStrings.LauncherMemSubWithTab(counts.Total, counts.Enabled, counts.Pinned),
                    Icon = IconCatalog.Memory,
                    TextToSuggest = "/mem ",
                    Tags =
                    [
                        IconCatalog.CreateSemanticTag(UiStrings.LauncherMemEnabledTag(counts.Enabled), IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
                    ],
                    Details = new Details
                    {
                        Title = UiStrings.LauncherMemDetailsTitle,
                        Body = UiStrings.LauncherMemDetailsBody,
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
            Name = UiStrings.FallbackSaveMemoryName,
            Icon = IconCatalog.Memory,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.LauncherMemSavedZeroToken(IconCatalog.FormatShortTitle(derivedTitle, 18)),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var editFormPage = new EditMemoryFormPage(_services, existingMemory: null, initialDraftContent: content);

        return
        [
            new ListItem(quickSaveCmd)
            {
                Section = UiStrings.LauncherSectionQuickMem,
                Title = UiStrings.LauncherRememberTitle(IconCatalog.FormatShortTitle(content, 34)),
                Subtitle = UiStrings.LauncherRememberSub,
                Icon = IconCatalog.Memory,
                Tags =
                [
                    IconCatalog.CreateSemanticTag(UiStrings.LauncherLocalQuickNoteTag, IconCatalog.MemoryAccent, IconCatalog.PinnedBackground),
                ],
                Details = new Details
                {
                    Title = derivedTitle,
                    Body = UiStrings.LauncherMemContentDetailsBody(content),
                    Size = ContentSize.Small,
                },
                MoreCommands =
                [
                    new CommandContextItem(editFormPage)
                    {
                        Title = UiStrings.LauncherEditMemFormAction,
                        Icon = IconCatalog.Edit,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(memoriesPage)
                    {
                        Title = UiStrings.FallbackOpenMemoriesShort,
                        Icon = IconCatalog.Memory,
                    },
                ],
            },
            new ListItem(memoriesPage)
            {
                Section = UiStrings.LauncherSectionMemory,
                Title = UiStrings.LauncherOpenMemManageTitle,
                Subtitle = UiStrings.LauncherOpenMemManageSub,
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
                    Section = UiStrings.LauncherSectionTodo,
                    Title = UiStrings.FallbackOpenTodosTitle,
                    Subtitle = UiStrings.LauncherTodoSubWithTab(counts.OpenCount, counts.DueTodayCount, counts.OverdueCount),
                    Icon = IconCatalog.TodoList,
                    TextToSuggest = "/todo ",
                    Tags =
                    [
                        IconCatalog.CreateSemanticTag(UiStrings.LauncherTodoOpenTag(counts.OpenCount), IconCatalog.TodoAccent, IconCatalog.StreamingBackground),
                    ],
                    Details = new Details
                    {
                        Title = UiStrings.TopTodosTitle,
                        Body = UiStrings.LauncherTodoDetailsBody,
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
            Name = UiStrings.LauncherQuickAddTodoName,
            Icon = IconCatalog.TodoList,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.FallbackCreatedTodoToast(IconCatalog.FormatShortTitle(parsedTodo.Title, 18)),
                Result = CommandResult.KeepOpen(),
            }),
        };

        var editFormPage = new EditTodoFormPage(_services, existingTodo: null, initialDraft: parsedTodo);
        var previewParts = new List<string>(3) { UiStrings.LauncherTodoPriorityPreview(TodoMetadata.GetPriorityDisplayName(parsedTodo.Priority)) };
        if (!string.IsNullOrWhiteSpace(parsedTodo.Category))
        {
            previewParts.Add(UiStrings.LauncherTodoCategoryPreview(parsedTodo.Category));
        }

        if (!string.IsNullOrWhiteSpace(parsedTodo.DueDisplayLabel))
        {
            previewParts.Add(parsedTodo.RemindAtUtc.HasValue
                ? UiStrings.LauncherTodoDueRemindPreview(parsedTodo.DueDisplayLabel)
                : UiStrings.LauncherTodoDuePreview(parsedTodo.DueDisplayLabel));
        }

        var previewJoined = string.Join(" · ", previewParts);
        return
        [
            new ListItem(quickSaveCmd)
            {
                Section = UiStrings.LauncherSectionQuickTodo,
                Title = UiStrings.FallbackNewTodoTitle(IconCatalog.FormatShortTitle(parsedTodo.Title, 32)),
                Subtitle = UiStrings.LauncherQuickTodoSub(previewJoined),
                Icon = IconCatalog.TodoList,
                Tags = [.. tags],
                Details = new Details
                {
                    Title = parsedTodo.Title,
                    Body = UiStrings.LauncherTodoParsedDetailsBody(previewJoined),
                    Size = ContentSize.Small,
                },
                MoreCommands =
                [
                    new CommandContextItem(editFormPage)
                    {
                        Title = UiStrings.LauncherEditTodoFormAction,
                        Icon = IconCatalog.Edit,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                    new CommandContextItem(todoPage)
                    {
                        Title = UiStrings.FallbackOpenTodosShort,
                        Icon = IconCatalog.TodoList,
                    },
                ],
            },
            new ListItem(todoPage)
            {
                Section = UiStrings.LauncherSectionTodo,
                Title = UiStrings.LauncherOpenTodoManageTitle,
                Subtitle = UiStrings.LauncherOpenTodoManageSub,
                Icon = IconCatalog.TodoList,
            },
        ];
    }

    private void RunDetectLocalOllama()
    {
        var status = new StatusMessage
        {
            Message = UiStrings.LauncherDetectingOllamaStatus,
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
                        Message = UiStrings.LauncherOllamaConnectedToast(fetchResult.Models.Count, ollamaCfg.DefaultModel),
                        State = MessageState.Success,
                    }).Show();
                }
                else
                {
                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = UiStrings.LauncherOllamaNotRunningToast,
                        State = MessageState.Warning,
                    }).Show();
                }
            }
            catch
            {
                ExtensionHost.HideStatus(status);
                new ToastStatusMessage(new StatusMessage
                {
                    Message = UiStrings.LauncherOllamaUnreachableToast,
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

    private void UpdateAccentFromSelection(bool useCacheOnly = false)
    {
        var global = _services.SettingsManager.GetSnapshot();
        ProviderConfig cfg;
        if (useCacheOnly)
        {
            var snap = _services.FallbackMetadataCache.GetSnapshot();
            var filterId = _filters.CurrentFilterId;
            var pid = !string.IsNullOrWhiteSpace(filterId) && filterId.StartsWith("provider:", StringComparison.OrdinalIgnoreCase)
                ? filterId["provider:".Length..]
                : global.DefaultProviderId;
            cfg = _services.FallbackMetadataCache.ResolveProviderConfig(snap, pid);
        }
        else
        {
            cfg = ResolveTargetProviderConfig(null, global);
        }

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
            sb.Append(UiStrings.LauncherPreviewPromptHeading).Append(promptText);
        }

        if (!string.IsNullOrWhiteSpace(parsed.PresetTitle))
        {
            sb.Append(UiStrings.LauncherPreviewPresetHeading).Append(parsed.PresetTitle);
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
                    Key = UiStrings.LauncherRequestConfigKey,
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
                    Key = UiStrings.CommonStatusAndModel,
                    Data = new DetailsTags { Tags = [.. tags] },
                },
                new DetailsElement
                {
                    Key = UiStrings.CommonLastUpdated,
                    Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(session.UpdatedAtUtc) },
                },
            ],
        };
    }

    private sealed partial class QuickAskProviderFilters : Filters
    {
        private readonly AppServices _services;

        public QuickAskProviderFilters(AppServices services, string? initialFilterId = null)
        {
            _services = services;
            CurrentFilterId = string.IsNullOrWhiteSpace(initialFilterId) ? "default" : initialFilterId;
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
                    Name = UiStrings.LauncherFilterDefault(defaultCfg.GetShortDisplayTag()),
                    Icon = IconCatalog.GetProviderIcon(defaultCfg),
                },
                new Separator(UiStrings.LauncherFilterTempSwitch),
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
