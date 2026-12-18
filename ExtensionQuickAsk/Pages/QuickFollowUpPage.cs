using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickFollowUpPage : DynamicListPage
{
    private static readonly (string Title, string Subtitle, string Prompt)[] QuickFollowUpPresets =
    [
        ("精简为关键要点", "结论先行，压缩为高密度要点列表", "请将上述回答精简为最核心的关键要点，结论先行。"),
        ("给出完整可运行代码", "补充完整实现与边界处理，便于直接复制使用", "请基于上述内容给出完整、可直接运行的代码实现，并注明关键注意事项。"),
        ("举一个具体示例", "用直观的真实场景或输入输出示例加以说明", "请结合一个具体、贴近实战的示例进一步说明上述内容。"),
        ("翻译为更自然的中文 / 英文", "自动检测语言并输出地道专业的双语对照或译文", "请将上述内容翻译为更自然地道的中文（若当前为中文则译为专业英文），保留专业术语与格式。"),
    ];

    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Action? _onSubmitted;
    private readonly bool _editLastTurnMode;

    public QuickFollowUpPage(
        AppServices services,
        string sessionId,
        Action? onSubmitted = null,
        bool editLastTurnMode = false,
        string? initialPrompt = null)
    {
        _services = services;
        _sessionId = sessionId;
        _onSubmitted = onSubmitted;
        _editLastTurnMode = editLastTurnMode;

        var session = services.Repository.GetSession(sessionId);
        Id = editLastTurnMode ? $"quickask.editlast.{sessionId}" : $"quickask.quickfollowup.{sessionId}";
        Name = editLastTurnMode ? "编辑上一条提问" : "继续追问";
        Title = editLastTurnMode
            ? $"编辑上轮提问 · {IconCatalog.FormatShortTitle(session?.Title, 16)}"
            : $"追问 · {IconCatalog.FormatShortTitle(session?.Title, 18)}";
        Icon = editLastTurnMode ? IconCatalog.Edit : IconCatalog.FollowUp;
        PlaceholderText = editLastTurnMode
            ? "修改上一条提问并按 Enter 替换重发 · Ctrl+L 切多行编辑…"
            : "输入追问回车即发 · Ctrl+Enter 附带剪贴板 · Ctrl+L 多行/附件…";
        ShowDetails = true;
        AccentColor = session is not null
            ? IconCatalog.GetProviderAccentColor(session.ProviderId)
            : IconCatalog.StreamingColor;

        if (!string.IsNullOrWhiteSpace(initialPrompt))
        {
            SetSearchNoUpdate(initialPrompt.Trim());
        }
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        var session = _services.Repository.GetSession(_sessionId);
        if (session is null)
        {
            return
            [
                new ListItem(new AnonymousCommand(null)
                {
                    Name = "返回",
                    Result = CommandResult.GoBack(),
                })
                {
                    Title = "该会话已不存在",
                    Subtitle = "按 Enter 返回上一页",
                    Icon = IconCatalog.StatusError,
                },
            ];
        }

        var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
        var latestTurns = _services.Repository.GetLatestTurnsBySessionIds([_sessionId]);
        latestTurns.TryGetValue(_sessionId, out var latestTurn);

        var clip = ClipboardInspectionService.InspectCachedMetadata();
        var contextDetails = BuildContextDetails(session, latestTurn, live, extraClipboardPreview: null);
        var query = SearchText?.Trim() ?? string.Empty;
        var items = new List<IListItem>();

        var multilineFormPage = new FollowUpFormPage(
            _services,
            _sessionId,
            _onSubmitted,
            initialDraftPrompt: query,
            editLastTurnMode: _editLastTurnMode);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var (cleanFollowUp, forceWeb) = ParseFollowUpWebPrefix(query);
            var effectivePrompt = string.IsNullOrWhiteSpace(cleanFollowUp) ? query : cleanFollowUp;
            var sendDirectCmd = CreateSendCommand(effectivePrompt, attachClipboard: false, forceWebSearch: forceWeb);
            var sendWithClipCmd = CreateSendCommand(effectivePrompt, attachClipboard: true, forceWebSearch: forceWeb);
            var actionVerb = _editLastTurnMode ? "保存修改并重新生成" : (forceWeb ? "联网搜索并追问" : "发送追问");

            var primaryMore = new List<IContextItem>();
            if (clip.HasAny)
            {
                primaryMore.Add(new CommandContextItem(sendWithClipCmd)
                {
                    Title = $"附带剪贴板{actionVerb}（{clip.FormatSummary()}）",
                    Icon = IconCatalog.Clipboard,
                    RequestedShortcut = KeyboardShortcuts.SecondaryAction,
                });
            }

            if (!forceWeb && !_editLastTurnMode)
            {
                primaryMore.Add(new CommandContextItem(CreateSendCommand(effectivePrompt, attachClipboard: false, forceWebSearch: true))
                {
                    Title = "联网搜索并发送追问",
                    Subtitle = "显式引导 AI 本轮调用 web_search 核实最新资料",
                    Icon = IconCatalog.WebSearch,
                    RequestedShortcut = KeyboardShortcuts.ToggleWebSearch,
                });
            }

            primaryMore.Add(new CommandContextItem(multilineFormPage)
            {
                Title = _editLastTurnMode ? "转入多行表单编辑上轮提问" : "转入多行 / 附件追问表单",
                Subtitle = "保留当前已输入内容并补充换行、文件或图片",
                Icon = IconCatalog.AttachFile,
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            });

            var primaryTags = new List<ITag> { IconCatalog.CreateModelTag(session.ProviderId, session.Model) };
            if (forceWeb)
            {
                primaryTags.Insert(0, IconCatalog.CreateSemanticTag("联网搜索", IconCatalog.WebSearchAccent, IconCatalog.StreamingBackground, IconCatalog.WebSearch));
            }

            items.Add(new ListItem(sendDirectCmd)
            {
                Section = _editLastTurnMode ? "编辑并重新生成" : "发送追问",
                Title = $"{actionVerb}：{IconCatalog.FormatShortTitle(effectivePrompt, 32)}",
                Subtitle = $"{AiProviderMetadata.GetShortTagName(session.ProviderId)} · {session.Model}",
                Icon = _editLastTurnMode ? IconCatalog.Edit : (forceWeb ? IconCatalog.WebSearch : IconCatalog.FollowUp),
                Tags = [.. primaryTags],
                Details = contextDetails,
                MoreCommands = [.. primaryMore],
            });

            if (clip.HasAny)
            {
                items.Add(new ListItem(sendWithClipCmd)
                {
                    Section = "发送追问",
                    Title = $"附带剪贴板发送：{IconCatalog.FormatShortTitle(query, 28)}",
                    Subtitle = $"将附带 {clip.FormatSummary()}",
                    Icon = IconCatalog.Clipboard,
                    Details = BuildContextDetails(session, latestTurn, live, extraClipboardPreview: clip.FormatPreviewMarkdown(220)),
                    MoreCommands =
                    [
                        new CommandContextItem(multilineFormPage)
                        {
                            Title = "转入多行 / 附件追问表单",
                            Icon = IconCatalog.AttachFile,
                            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                        },
                    ],
                });
            }

            items.Add(new ListItem(multilineFormPage)
            {
                Section = "更多输入方式",
                Title = "在多行 / 附件表单中继续编辑",
                Subtitle = "带入当前草稿并支持换行、上传文件或图片",
                Icon = IconCatalog.AttachFile,
                Details = contextDetails,
            });

            return [.. items];
        }

        // Empty search: quick follow-up intents + clipboard + multiline form
        if (clip.HasAny)
        {
            items.Add(new ListItem(CreateSendCommand(string.Empty, attachClipboard: true))
            {
                Section = "剪贴板",
                Title = $"结合剪贴板继续追问（{clip.FormatSummary()}）",
                Subtitle = "直接将当前剪贴板文本或截图发给本会话继续分析",
                Icon = IconCatalog.Clipboard,
                Details = BuildContextDetails(session, latestTurn, live, extraClipboardPreview: clip.FormatPreviewMarkdown(280)),
                MoreCommands =
                [
                    new CommandContextItem(multilineFormPage)
                    {
                        Title = "转入多行 / 附件追问表单",
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        foreach (var preset in QuickFollowUpPresets)
        {
            var presetCmd = CreateSendCommand(preset.Prompt, attachClipboard: false);
            items.Add(new ListItem(presetCmd)
            {
                Section = "快捷追问",
                Title = preset.Title,
                Subtitle = preset.Subtitle,
                Icon = IconCatalog.FollowUp,
                TextToSuggest = preset.Prompt,
                Details = contextDetails,
                MoreCommands =
                [
                    new CommandContextItem(multilineFormPage)
                    {
                        Title = "打开多行 / 附件追问表单",
                        Icon = IconCatalog.AttachFile,
                        RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
                    },
                ],
            });
        }

        items.Add(new ListItem(multilineFormPage)
        {
            Section = "更多输入方式",
            Title = "多行输入与文件 / 图片附件追问",
            Subtitle = "适合粘贴多段代码或上传本地文档与截图",
            Icon = IconCatalog.AttachFile,
            Details = contextDetails,
        });

        return [.. items];
    }

    private AnonymousCommand CreateSendCommand(string prompt, bool attachClipboard, bool forceWebSearch = false) =>
        new(() => SendAndReturn(prompt, attachClipboard, forceWebSearch))
        {
            Name = attachClipboard ? "附带剪贴板发送追问" : (forceWebSearch ? "联网搜索并追问" : "发送追问"),
            Icon = attachClipboard ? IconCatalog.Clipboard : (forceWebSearch ? IconCatalog.WebSearch : IconCatalog.FollowUp),
            Result = CommandResult.GoBack(),
        };

    private void SendAndReturn(string prompt, bool attachClipboard, bool forceWebSearch)
    {
        var finalPrompt = prompt?.Trim() ?? string.Empty;
        var attachments = new List<ChatAttachment>();

        if (attachClipboard)
        {
            var clip = ClipboardInspectionService.Inspect(loadImageBytes: true);
            var clipImages = clip.GetAllImageAttachments();
            if (clipImages.Count > 0)
            {
                attachments.AddRange(clipImages);
            }

            if (!string.IsNullOrWhiteSpace(clip.Text))
            {
                finalPrompt = string.IsNullOrWhiteSpace(finalPrompt)
                    ? $"请结合当前上下文分析以下剪贴板内容：\n\n```\n{clip.Text}\n```"
                    : $"{finalPrompt}\n\n---\n剪贴板文本：\n```\n{clip.Text}\n```";
            }
        }

        if (string.IsNullOrWhiteSpace(finalPrompt) && attachments.Count == 0)
        {
            return;
        }

        SetSearchNoUpdate(string.Empty);
        _services.TaskManager.MarkSessionViewing(_sessionId);
        if (_editLastTurnMode)
        {
            _services.TaskManager.EditLastTurnAndRegenerate(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        }
        else
        {
            _services.TaskManager.StartPrompt(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null, forceWebSearch: forceWebSearch);
        }

        _onSubmitted?.Invoke();
    }

    private static (string CleanPrompt, bool ForceWebSearch) ParseFollowUpWebPrefix(string input)
    {
        var trimmed = input.Trim();
        if (trimmed.StartsWith("/web ", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed[5..].Trim(), true);
        }

        if (trimmed.StartsWith("/search ", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed[8..].Trim(), true);
        }

        return (trimmed, false);
    }

    private static Details BuildContextDetails(
        ChatSession session,
        ChatTurn? latestTurn,
        ChatRuntimeSnapshot? live,
        string? extraClipboardPreview)
    {
        var body = MarkdownConversationFormatter.FormatFollowUpContextPreview(session, latestTurn, live);
        if (!string.IsNullOrWhiteSpace(extraClipboardPreview))
        {
            body = $"{extraClipboardPreview}\n\n---\n\n{body}";
        }

        var tags = new List<ITag>
        {
            IconCatalog.CreateModelTag(session.ProviderId, session.Model),
            new Tag($"第 {session.TurnCount + 1} 轮"),
        };

        var effStatus = live?.Status ?? session.Status;
        var statusTag = IconCatalog.CreateStatusTag(effStatus, live);
        if (statusTag is not null)
        {
            tags.Insert(0, statusTag);
        }

        return new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
            Body = body,
            Size = ContentSize.Medium,
            Metadata =
            [
                new DetailsElement
                {
                    Key = "当前会话",
                    Data = new DetailsTags { Tags = [.. tags] },
                },
            ],
        };
    }
}
