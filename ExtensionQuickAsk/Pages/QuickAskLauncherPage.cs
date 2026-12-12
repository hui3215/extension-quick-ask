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
        PlaceholderText = "输入问题回车即问 · Tab 补全 /tr /fix @ds · Ctrl+Enter 带剪贴板 · Ctrl+L 多行/附件";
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
        var rawQuery = SearchText?.Trim() ?? string.Empty;
        var clip = ClipboardInspectionService.InspectCachedMetadata();

        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return BuildEmptyDashboardItems(global, clip);
        }

        return BuildActivePromptItems(rawQuery, global, clip);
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

    private IListItem[] BuildEmptyDashboardItems(GlobalChatSettings global, ClipboardSnapshot clip)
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
                    Icon = IconCatalog.GetStatusOrProviderIcon(effStatus, session.ProviderId),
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

        // 2. Instant clipboard analysis when clipboard is non-empty
        if (clip.HasAny)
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
                Subtitle = $"使用 {AiProviderMetadata.GetShortTagName(targetCfg.ProviderId)} · {targetCfg.DefaultModel}",
                Icon = IconCatalog.Clipboard,
                Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel)],
                Details = new Details
                {
                    Title = "剪贴板预览",
                    HeroImage = IconCatalog.GetProviderIcon(targetCfg.ProviderId),
                    Body = clip.FormatPreviewMarkdown(340),
                    Size = ContentSize.Medium,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "目标模型",
                            Data = new DetailsTags { Tags = [IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel)] },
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

        // 3. Slash & @provider templates with Tab TextToSuggest autocomplete
        foreach (var tmpl in QuickPromptParser.Templates)
        {
            var tmplDetails = new Details
            {
                Title = $"{tmpl.Prefix.Trim()} · {tmpl.Title}",
                HeroImage = IconCatalog.GetProviderIcon(targetCfg.ProviderId),
                Body = tmpl.AttachClipboardByDefault
                    ? $"按 `Tab` 补全 `{tmpl.Prefix}` 后继续输入指令，提交时将自动附带当前剪贴板。\n\n{clip.FormatPreviewMarkdown(220)}"
                    : $"按 `Tab` 补全 `{tmpl.Prefix}` 后直接输入问题，回车即按该角色预设流式回答。\n\n> **角色预设**：{tmpl.SystemPrompt}",
                Size = ContentSize.Small,
            };

            ICommand tmplCommand = tmpl.AttachClipboardByDefault && clip.HasAny
                ? ChatSessionPage.CreateForDeferredPrompt(
                    _services,
                    new DeferredPromptRequest(
                        Prompt: string.Empty,
                        ProviderId: targetCfg.ProviderId,
                        Model: targetCfg.DefaultModel,
                        AttachClipboard: true))
                : new AnonymousCommand(() => SearchText = tmpl.Prefix)
                {
                    Name = $"填入 {tmpl.Prefix.Trim()}",
                    Icon = IconCatalog.TemplateSlash,
                    Result = CommandResult.KeepOpen(),
                };

            items.Add(new ListItem(tmplCommand)
            {
                Section = "快捷模板（按 Tab 补全）",
                Title = $"{tmpl.Prefix.Trim()}  {tmpl.Title}",
                Subtitle = tmpl.Subtitle,
                Icon = tmpl.AttachClipboardByDefault ? IconCatalog.Clipboard : IconCatalog.TemplateSlash,
                TextToSuggest = tmpl.Prefix,
                Details = tmplDetails,
            });
        }

        // 4. Multiline / attachment form & model settings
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

    private IListItem[] BuildActivePromptItems(string rawQuery, GlobalChatSettings global, ClipboardSnapshot clip)
    {
        var parsed = QuickPromptParser.Parse(rawQuery);
        var items = new List<IListItem>();

        // Offer inline Tab completion when user is typing a slash template or @provider prefix
        if (parsed.IsIncompleteTrigger)
        {
            var token = rawQuery.Trim();
            foreach (var tmpl in QuickPromptParser.Templates)
            {
                if (token.StartsWith('/') && tmpl.Prefix.TrimEnd().StartsWith(token, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new ListItem(new AnonymousCommand(() => SearchText = tmpl.Prefix)
                    {
                        Name = $"使用 {tmpl.Prefix.Trim()}",
                        Icon = IconCatalog.TemplateSlash,
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Section = "指令补全（按 Tab 或 Enter）",
                        Title = $"{tmpl.Prefix.Trim()}  {tmpl.Title}",
                        Subtitle = tmpl.Subtitle,
                        Icon = tmpl.AttachClipboardByDefault ? IconCatalog.Clipboard : IconCatalog.TemplateSlash,
                        TextToSuggest = tmpl.Prefix,
                    });
                }
            }

            foreach (var providerHint in QuickPromptParser.ProviderShortcuts)
            {
                if (token.StartsWith('@') && providerHint.Token.TrimEnd().StartsWith(token, StringComparison.OrdinalIgnoreCase))
                {
                    var pCfg = _services.Repository.GetProviderConfig(providerHint.ProviderId);
                    items.Add(new ListItem(new AnonymousCommand(() => SearchText = providerHint.Token)
                    {
                        Name = $"路由至 {providerHint.DisplayLabel}",
                        Icon = IconCatalog.GetProviderIcon(providerHint.ProviderId),
                        Result = CommandResult.KeepOpen(),
                    })
                    {
                        Section = "临时指定服务商（按 Tab 或 Enter）",
                        Title = $"{providerHint.Token.Trim()}  使用 {providerHint.DisplayLabel}",
                        Subtitle = $"默认模型：{pCfg.DefaultModel}",
                        Icon = IconCatalog.GetProviderIcon(providerHint.ProviderId),
                        Tags = [IconCatalog.CreateModelTag(pCfg.ProviderId, pCfg.DefaultModel)],
                        TextToSuggest = providerHint.Token,
                    });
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
        var providerShort = AiProviderMetadata.GetShortTagName(targetCfg.ProviderId);
        var attachClipPrimary = parsed.ForceAttachClipboard;

        var directPage = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: promptText,
                ProviderId: targetCfg.ProviderId,
                Model: targetCfg.DefaultModel,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: attachClipPrimary));

        var withClipboardPage = ChatSessionPage.CreateForDeferredPrompt(
            _services,
            new DeferredPromptRequest(
                Prompt: promptText,
                ProviderId: targetCfg.ProviderId,
                Model: targetCfg.DefaultModel,
                SystemPrompt: parsed.SystemPromptOverride,
                AttachClipboard: true));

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
            IconCatalog.CreateModelTag(targetCfg.ProviderId, targetCfg.DefaultModel),
        };
        if (!targetCfg.HasApiKey)
        {
            primaryTags.Add(new Tag("未配密钥")
            {
                Foreground = IconCatalog.PausedColor,
                Background = IconCatalog.PausedBackground,
            });
        }

        var primaryMore = new List<IContextItem>();
        if (clip.HasAny && !attachClipPrimary)
        {
            primaryMore.Add(new CommandContextItem(withClipboardPage)
            {
                Title = $"结合剪贴板提问（{clip.FormatSummary()}）",
                Subtitle = "自动附带当前剪贴板文本或截图一起发送",
                Icon = IconCatalog.Clipboard,
                RequestedShortcut = KeyboardShortcuts.SecondaryAction,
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

        items.Add(new ListItem(directPage)
        {
            Section = "立即提问",
            Title = $"{titlePrefix}{IconCatalog.FormatShortTitle(titlePrompt, 36)}",
            Subtitle = $"{providerShort} · {targetCfg.DefaultModel}{(attachClipPrimary && clip.HasAny ? $" · 附带 {clip.FormatSummary()}" : string.Empty)}",
            Icon = IconCatalog.GetProviderIcon(targetCfg.ProviderId),
            Tags = [.. primaryTags],
            Details = BuildPromptPreviewDetails(targetCfg, promptText, parsed, attachClipPrimary ? clip : null),
            MoreCommands = [.. primaryMore],
        });

        if (clip.HasAny && !attachClipPrimary)
        {
            items.Add(new ListItem(withClipboardPage)
            {
                Section = "立即提问",
                Title = $"结合剪贴板提问：{IconCatalog.FormatShortTitle(titlePrompt, 28)}",
                Subtitle = $"附带 {clip.FormatSummary()} · {providerShort} · {targetCfg.DefaultModel}",
                Icon = IconCatalog.Clipboard,
                Details = BuildPromptPreviewDetails(targetCfg, promptText, parsed, clip),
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
            Details = BuildPromptPreviewDetails(targetCfg, promptText, parsed, null),
        });

        return [.. items];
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
        AccentColor = IconCatalog.GetProviderAccentColor(cfg.ProviderId);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (!_disposed && info.RequiresListRefresh && string.IsNullOrWhiteSpace(SearchText))
        {
            RaiseItemsChanged();
        }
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
            IconCatalog.CreateModelTag(cfg.ProviderId, cfg.DefaultModel),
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
            Title = $"{cfg.DisplayName} · {cfg.DefaultModel}",
            HeroImage = IconCatalog.GetProviderIcon(cfg.ProviderId),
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
            HeroImage = IconCatalog.GetProviderIcon(session.ProviderId),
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
                    Name = $"默认 · {AiProviderMetadata.GetShortTagName(defaultCfg.ProviderId)}",
                    Icon = IconCatalog.GetProviderIcon(defaultCfg.ProviderId),
                },
                new Separator("临时切换服务商"),
            };

            foreach (var cfg in _services.Repository.GetAllProviderConfigs().Where(c => c.Enabled))
            {
                list.Add(new Filter
                {
                    Id = $"provider:{cfg.ProviderId}",
                    Name = $"{AiProviderMetadata.GetShortTagName(cfg.ProviderId)} ({IconCatalog.ShortenModelName(cfg.DefaultModel)})",
                    Icon = IconCatalog.GetProviderIcon(cfg.ProviderId),
                });
            }

            return [.. list];
        }
    }
}
