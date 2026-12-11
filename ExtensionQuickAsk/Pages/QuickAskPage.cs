using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickAskPage : ContentPage, IDisposable
{
    private const int OemCommaVirtualKey = 188;

    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new(string.Empty);
    private readonly Lock _lock = new();
    private readonly List<ChatAttachment> _pendingAttachments = [];
    private QuickAskCardForm _askForm;
    private InlineFollowUpForm _followUpForm;
    private string? _activeSessionId;
    private string _draftPrompt = string.Empty;
    private string? _selectedProviderModel;
    private bool _singleLineEnterMode;
    private bool _attachClipboardDefault;
    private SessionRunStatus _lastCmdStatus = (SessionRunStatus)(-1);
    private int _lastCmdTurns = -1;
    private bool _disposed;

    public QuickAskPage(AppServices services)
    {
        _services = services;
        Id = "quickask.cmd.quick";
        Name = "快速提问";
        Title = "快速提问";
        Icon = IconCatalog.QuickAsk;

        _askForm = CreateAskForm();
        _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
    }

    public override IContent[] GetContent()
    {
        lock (_lock)
        {
            if (_activeSessionId is null)
            {
                _services.TaskManager.MarkSessionDismissed();
                _askForm = CreateAskForm();
                Title = "快速提问";
                Icon = IconCatalog.QuickAsk;
                IsLoading = false;
                Commands = BuildFormModeCommands();
                return [_askForm];
            }

            _services.TaskManager.MarkSessionViewing(_activeSessionId);
            RefreshActiveSessionLocked(rebuildCommands: true);
            return [_markdownContent, _followUpForm];
        }
    }

    public void ResetToAskForm()
    {
        lock (_lock)
        {
            _activeSessionId = null;
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _lastCmdStatus = (SessionRunStatus)(-1);
            _lastCmdTurns = -1;
            _askForm = CreateAskForm();
            Title = "快速提问";
            Icon = IconCatalog.QuickAsk;
            IsLoading = false;
            Commands = BuildFormModeCommands();
        }

        RaiseItemsChanged();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _services.TaskManager.SessionUpdated -= OnSessionUpdated;
            _services.MermaidRenderer.DiagramRendered -= OnDiagramRendered;
        }
    }

    private QuickAskCardForm CreateAskForm() =>
        new(
            _services,
            _draftPrompt,
            _selectedProviderModel,
            _singleLineEnterMode,
            _attachClipboardDefault,
            [.. _pendingAttachments],
            OnCardAction);

    private ICommandResult OnCardAction(
        string action,
        string prompt,
        string selectedProviderModel,
        bool attachClipboard,
        int? removeAttachmentIndex)
    {
        lock (_lock)
        {
            _draftPrompt = prompt;
            _selectedProviderModel = selectedProviderModel;
            _attachClipboardDefault = attachClipboard;
        }

        switch (action)
        {
            case "pickFile":
                return PickAttachmentsAndRefresh(imagesOnly: false);

            case "pickImage":
                return PickAttachmentsAndRefresh(imagesOnly: true);

            case "clearAttachments":
                lock (_lock)
                {
                    _pendingAttachments.Clear();
                    _askForm = CreateAskForm();
                }

                RaiseItemsChanged();
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "已清空全部已选附件",
                    Result = CommandResult.KeepOpen(),
                });

            case "removeAttachment" when removeAttachmentIndex.HasValue:
                lock (_lock)
                {
                    if (removeAttachmentIndex.Value >= 0 && removeAttachmentIndex.Value < _pendingAttachments.Count)
                    {
                        _pendingAttachments.RemoveAt(removeAttachmentIndex.Value);
                    }

                    _askForm = CreateAskForm();
                }

                RaiseItemsChanged();
                return CommandResult.KeepOpen();

            case "toggleInputMode":
                ToggleInputMode();
                return CommandResult.KeepOpen();

            case "ask":
            default:
                return ExecuteAsk(prompt, selectedProviderModel, attachClipboard);
        }
    }

    private CommandResult ExecuteAsk(string prompt, string? selectedProviderModel, bool attachClipboard)
    {
        var finalPrompt = prompt?.Trim() ?? string.Empty;
        List<ChatAttachment> attachments;
        lock (_lock)
        {
            attachments = [.. _pendingAttachments];
        }

        if (attachClipboard)
        {
            var clip = ClipboardInspectionService.Inspect(loadImageBytes: true);
            if (clip.ImageAttachment is not null)
            {
                attachments.Add(clip.ImageAttachment);
            }

            if (!string.IsNullOrWhiteSpace(clip.Text))
            {
                finalPrompt = string.IsNullOrWhiteSpace(finalPrompt)
                    ? $"请分析以下剪贴板内容：\n\n```\n{clip.Text}\n```"
                    : $"{finalPrompt}\n\n---\n剪贴板文本：\n```\n{clip.Text}\n```";
            }
        }

        if (string.IsNullOrWhiteSpace(finalPrompt) && attachments.Count == 0)
        {
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = "请输入问题内容、添加文件/图片或勾选剪贴板后再提问",
                Result = CommandResult.KeepOpen(),
            });
        }

        string? providerId = null;
        string? model = null;
        if (!string.IsNullOrWhiteSpace(selectedProviderModel))
        {
            var parts = selectedProviderModel.Split("||", StringSplitOptions.None);
            if (parts.Length == 2)
            {
                providerId = parts[0];
                model = parts[1];
            }
        }

        var session = _services.TaskManager.CreateQuickSessionAndSend(
            finalPrompt,
            providerId,
            model,
            attachments: attachments.Count > 0 ? attachments : null);

        lock (_lock)
        {
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _activeSessionId = session.Id;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
            _services.TaskManager.MarkSessionViewing(session.Id);
            RefreshActiveSessionLocked(rebuildCommands: true);
        }

        RaiseItemsChanged();
        return CommandResult.KeepOpen();
    }

    private CommandResult PickAttachmentsAndRefresh(bool imagesOnly)
    {
        var picked = NativeFilePicker.PickAttachments(imagesOnly);
        if (picked.Count == 0)
        {
            return CommandResult.KeepOpen();
        }

        lock (_lock)
        {
            foreach (var item in picked)
            {
                _pendingAttachments.Add(item);
            }

            _askForm = CreateAskForm();
        }

        RaiseItemsChanged();
        return CommandResult.ShowToast(new ToastArgs
        {
            Message = $"已添加 {picked.Count} 个{(imagesOnly ? "图片" : "附件")}：{string.Join("、", picked.Select(p => p.FileName))}",
            Result = CommandResult.KeepOpen(),
        });
    }

    private void ToggleInputMode()
    {
        lock (_lock)
        {
            _singleLineEnterMode = !_singleLineEnterMode;
            _askForm = CreateAskForm();
            Commands = BuildFormModeCommands();
        }

        RaiseItemsChanged();
    }

    private void OnFollowUpSubmitted()
    {
        lock (_lock)
        {
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
            RefreshActiveSessionLocked(rebuildCommands: true);
        }

        RaiseItemsChanged();
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        lock (_lock)
        {
            if (_disposed || _activeSessionId is null)
            {
                return;
            }

            if (!string.Equals(info.SessionId, _activeSessionId, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(info.SessionId))
            {
                return;
            }

            RefreshActiveSessionLocked(rebuildCommands: !info.IsContentDelta);
        }
    }

    private void OnDiagramRendered()
    {
        lock (_lock)
        {
            if (!_disposed && _activeSessionId is not null)
            {
                RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }
    }

    private void RefreshActiveSessionLocked(bool rebuildCommands)
    {
        if (_activeSessionId is null)
        {
            return;
        }

        var session = _services.Repository.GetSession(_activeSessionId);
        if (session is null)
        {
            _activeSessionId = null;
            Title = "快速提问";
            IsLoading = false;
            Commands = BuildFormModeCommands();
            return;
        }

        var global = _services.SettingsManager.GetSnapshot();
        var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
        var effectiveStatus = live?.Status ?? session.Status;

        var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_activeSessionId, global.MaxRenderedTurns);
        var contextMessages = _services.Repository.GetMessagesForContext(_activeSessionId, session.ContextBoundaryId, global.MaxContextTurns);
        var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global);

        Title = session.Title;
        Icon = IconCatalog.GetStatusOrProviderIcon(effectiveStatus, session.ProviderId);
        IsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        _markdownContent.Body = MarkdownConversationFormatter.FormatConversation(
            session,
            recentMessages,
            live,
            stats,
            global.MaxRenderedTurns,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global));

        if (rebuildCommands || _lastCmdStatus != effectiveStatus || _lastCmdTurns != session.TurnCount)
        {
            _lastCmdStatus = effectiveStatus;
            _lastCmdTurns = session.TurnCount;

            var leading = new IContextItem[]
            {
                new CommandContextItem(new AnonymousCommand(ResetToAskForm)
                {
                    Name = "发起新的快速提问",
                    Icon = IconCatalog.QuickAsk,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "发起新的快速提问",
                    Subtitle = "返回快速提问表单（当前对话保留在后台与历史中）",
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.N),
                },
            };

            Commands = SessionCommandBuilder.BuildSessionCommands(
                _services,
                session,
                effectiveStatus,
                () =>
                {
                    lock (_lock)
                    {
                        RefreshActiveSessionLocked(rebuildCommands: true);
                    }
                },
                onDeleted: ResetToAskForm,
                leadingExtraCommands: leading);
        }
    }

    private IContextItem[] BuildFormModeCommands() =>
    [
        new CommandContextItem(new QuickSubmitShortcutCommand(this))
        {
            Title = "立即提问（使用剪贴板 / 已选附件）",
            Subtitle = _singleLineEnterMode
                ? "单行模式下也可在输入框直接按 Enter 提交"
                : "直接发送已选附件与剪贴板内容，或按 Ctrl+L 切换回车直发",
            Icon = IconCatalog.QuickAsk,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.Enter),
        },
        new CommandContextItem(new ProviderConfigListPage(_services))
        {
            Title = "配置 AI 服务商与模型",
            Subtitle = "管理 API Key、Base URL 与自动获取模型列表",
            Icon = IconCatalog.ProviderConfig,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: (VirtualKey)OemCommaVirtualKey),
        },
        new CommandContextItem(new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () =>
        {
            lock (_lock)
            {
                _selectedProviderModel = null;
                _askForm = CreateAskForm();
            }

            RaiseItemsChanged();
        }))
        {
            Title = "切换默认模型",
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.M),
        },
        new CommandContextItem(new AnonymousCommand(() => _ = PickAttachmentsAndRefresh(imagesOnly: false))
        {
            Name = "上传文件",
            Icon = IconCatalog.AttachFile,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = "上传文件",
            Subtitle = "选择本地代码、文档、CSV 或图片作为提问附件",
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.O),
        },
        new CommandContextItem(new AnonymousCommand(() => _ = PickAttachmentsAndRefresh(imagesOnly: true))
        {
            Name = "选择图片",
            Icon = IconCatalog.AttachImage,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = "选择图片",
            Subtitle = "添加多模态图片输入（支持 PNG / JPG / WebP）",
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.I),
        },
        new CommandContextItem(new AnonymousCommand(ToggleInputMode)
        {
            Name = _singleLineEnterMode ? "切换为多行输入模式" : "切换为回车直发单行模式",
            Icon = IconCatalog.Edit,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = _singleLineEnterMode ? "切换为多行输入模式" : "切换为回车直发单行模式",
            Subtitle = _singleLineEnterMode
                ? "当前：单行输入框按 Enter 直接提交"
                : "当前：多行输入框（支持换行粘贴代码）",
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.L),
        },
    ];

    private sealed partial class QuickSubmitShortcutCommand : InvokableCommand
    {
        private readonly QuickAskPage _page;

        public QuickSubmitShortcutCommand(QuickAskPage page)
        {
            _page = page;
            Name = "立即提问";
            Icon = IconCatalog.QuickAsk;
        }

        public override ICommandResult Invoke()
        {
            string draft;
            string? selected;
            bool hasAttachments;
            lock (_page._lock)
            {
                draft = _page._draftPrompt;
                selected = _page._selectedProviderModel;
                hasAttachments = _page._pendingAttachments.Count > 0;
            }

            var clip = ClipboardInspectionService.Inspect(loadImageBytes: false);
            if (!string.IsNullOrWhiteSpace(draft) || hasAttachments || clip.HasAny)
            {
                return _page.ExecuteAsk(draft, selected, attachClipboard: clip.HasAny);
            }

            return CommandResult.ShowToast(new ToastArgs
            {
                Message = "请点击卡片内「立即提问」提交文本，或按 Ctrl+L 切换为 Enter 回车直发模式",
                Result = CommandResult.KeepOpen(),
            });
        }
    }

    private sealed partial class QuickAskCardForm : FormContent
    {
        private readonly Func<string, string, string, bool, int?, ICommandResult> _onAction;

        public QuickAskCardForm(
            AppServices services,
            string draftPrompt,
            string? selectedProviderModel,
            bool singleLineEnterMode,
            bool attachClipboardDefault,
            IReadOnlyList<ChatAttachment> attachments,
            Func<string, string, string, bool, int?, ICommandResult> onAction)
        {
            _onAction = onAction;

            var global = services.SettingsManager.GetSnapshot();
            var configs = services.Repository.GetAllProviderConfigs().Where(c => c.Enabled).ToList();
            var choices = new List<string>();
            var defaultChoiceVal = selectedProviderModel ?? string.Empty;

            foreach (var cfg in configs)
            {
                foreach (var modelInfo in cfg.GetEnabledModels().Take(8))
                {
                    var val = $"{cfg.ProviderId}||{modelInfo.Id}";
                    if (string.IsNullOrEmpty(defaultChoiceVal) &&
                        string.Equals(cfg.ProviderId, global.DefaultProviderId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(modelInfo.Id, cfg.DefaultModel, StringComparison.OrdinalIgnoreCase))
                    {
                        defaultChoiceVal = val;
                    }

                    var ctx = modelInfo.FormatContextBadge();
                    var cap = modelInfo.SupportsVision ? " · 视觉" : string.Empty;
                    var keyHint = cfg.HasApiKey ? string.Empty : " [未配密钥]";
                    var label = $"{AiProviderMetadata.GetShortTagName(cfg.ProviderId)} · {modelInfo.Id} ({ctx}{cap}){keyHint}";
                    choices.Add($$"""{ "title": "{{AdaptiveCardHelpers.EscapeJsonString(label)}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(val)}}" }""");
                }
            }

            if (string.IsNullOrEmpty(defaultChoiceVal) && configs.Count > 0)
            {
                defaultChoiceVal = $"{configs[0].ProviderId}||{configs[0].DefaultModel}";
            }

            var clipboardInfo = ClipboardInspectionService.Inspect(loadImageBytes: false);
            var clipboardTitle = $"结合当前剪贴板内容提问（{clipboardInfo.FormatSummary()}）";
            var placeholder = singleLineEnterMode
                ? "输入问题后直接按 Enter 立即提问（按 Ctrl+L 切回多行模式）…"
                : "输入任意问题、代码片段，或搭配图片与文件提问（支持多行；按 Ctrl+L 可切换 Enter 直发）…";

            var attachmentBlockJson = BuildAttachmentsBlockJson(attachments);
            var clearActionJson = attachments.Count > 0
                ? """
                  ,
                  {
                      "type": "Action.Submit",
                      "title": "清空附件",
                      "style": "destructive",
                      "data": { "action": "clearAttachments" }
                  }
                  """
                : string.Empty;

            var modeToggleTitle = singleLineEnterMode ? "切换多行 (Ctrl+L)" : "单行直发 (Ctrl+L)";

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "ColumnSet",
                            "columns": [
                                {
                                    "type": "Column",
                                    "width": "stretch",
                                    "verticalContentAlignment": "Center",
                                    "items": [
                                        {
                                            "type": "TextBlock",
                                            "text": "快速提问",
                                            "weight": "Bolder",
                                            "size": "Medium"
                                        },
                                        {
                                            "type": "TextBlock",
                                            "text": "提交后流式回复，可随时按 Esc 转入后台并在 Dock 栏查看进度",
                                            "isSubtle": true,
                                            "size": "Small",
                                            "spacing": "None",
                                            "wrap": true
                                        }
                                    ]
                                },
                                {
                                    "type": "Column",
                                    "width": "auto",
                                    "verticalContentAlignment": "Center",
                                    "items": [
                                        {
                                            "type": "Input.ChoiceSet",
                                            "id": "providerModel",
                                            "style": "compact",
                                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(defaultChoiceVal)}}",
                                            "choices": [
                                                {{string.Join(",\n", choices)}}
                                            ]
                                        }
                                    ]
                                }
                            ]
                        },
                        {
                            "type": "Container",
                            "style": "emphasis",
                            "spacing": "Medium",
                            "items": [
                                {
                                    "type": "TextBlock",
                                    "text": "上传文件 (Ctrl+O)  |  选择图片 (Ctrl+I)  |  切换默认模型 (Ctrl+M)  |  服务商配置 (Ctrl+,)",
                                    "isSubtle": true,
                                    "size": "Small",
                                    "wrap": true
                                },
                                {
                                    "type": "Input.Text",
                                    "id": "prompt",
                                    "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(placeholder)}}",
                                    "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftPrompt)}}",
                                    "isMultiline": {{(singleLineEnterMode ? "false" : "true")}}
                                }{{attachmentBlockJson}}
                            ]
                        },
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(clipboardTitle)}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(attachClipboardDefault ? "true" : "false")}}",
                            "spacing": "Small"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "立即提问",
                            "style": "positive",
                            "data": { "action": "ask" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "上传文件",
                            "data": { "action": "pickFile" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "添加图片",
                            "data": { "action": "pickImage" }
                        },
                        {
                            "type": "Action.Submit",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString(modeToggleTitle)}}",
                            "data": { "action": "toggleInputMode" }
                        }{{clearActionJson}}
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var action = "ask";
            int? removeIdx = null;
            try
            {
                var dataObj = JsonNode.Parse(data)?.AsObject();
                action = dataObj?["action"]?.ToString() ?? "ask";
                if (int.TryParse(dataObj?["index"]?.ToString(), out var parsedIdx))
                {
                    removeIdx = parsedIdx;
                }
            }
            catch
            {
            }

            var obj = JsonNode.Parse(inputs)?.AsObject();
            var prompt = obj?["prompt"]?.ToString() ?? string.Empty;
            var providerModel = obj?["providerModel"]?.ToString() ?? string.Empty;
            var attachClipboard = string.Equals(obj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

            return _onAction(action, prompt, providerModel, attachClipboard, removeIdx);
        }

        private static string BuildAttachmentsBlockJson(IReadOnlyList<ChatAttachment> attachments)
        {
            if (attachments.Count == 0)
            {
                return string.Empty;
            }

            var facts = new List<string>(attachments.Count);
            for (var i = 0; i < attachments.Count; i++)
            {
                var att = attachments[i];
                var kind = att.IsImage ? "图片" : "文件";
                var kb = Math.Max(1, (int)Math.Ceiling(att.SizeBytes / 1024.0));
                facts.Add($$"""{ "title": "[{{kind}}]", "value": "{{AdaptiveCardHelpers.EscapeJsonString($"{att.FileName} ({kb} KB)")}}" }""");
            }

            return $$"""
                ,
                {
                    "type": "FactSet",
                    "spacing": "Small",
                    "facts": [
                        {{string.Join(",\n", facts)}}
                    ]
                }
                """;
        }
    }
}
