using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class FollowUpFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Action? _onSubmitted;
    private readonly List<ChatAttachment> _attachments = [];
    private FollowUpCardForm _form;
    private string _draftPrompt = string.Empty;
    private bool _multiLineMode;
    private bool _attachClipboardDefault;

    public FollowUpFormPage(AppServices services, string sessionId, Action? onSubmitted = null)
    {
        _services = services;
        _sessionId = sessionId;
        _onSubmitted = onSubmitted;

        var session = services.Repository.GetSession(sessionId);
        Id = $"quickask.followup.{sessionId}";
        Name = "继续追问";
        Title = $"继续追问 · {IconCatalog.FormatShortTitle(session?.Title, 18)}";
        Icon = IconCatalog.FollowUp;

        _form = BuildForm();
        Commands = BuildCommands();
    }

    public override IContent[] GetContent()
    {
        _form = BuildForm();
        Commands = BuildCommands();
        return [_form];
    }

    private FollowUpCardForm BuildForm() =>
        new(_draftPrompt, _multiLineMode, _attachClipboardDefault, [.. _attachments], OnCardAction);

    private IContextItem[] BuildCommands() =>
    [
        new CommandContextItem(new AnonymousCommand(() => _ = PickFiles(imagesOnly: false))
        {
            Name = "上传文件",
            Icon = IconCatalog.AttachFile,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = "上传文件",
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.O),
        },
        new CommandContextItem(new AnonymousCommand(() => _ = PickFiles(imagesOnly: true))
        {
            Name = "选择图片",
            Icon = IconCatalog.AttachImage,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = "选择图片",
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.I),
        },
        new CommandContextItem(new AnonymousCommand(ToggleMultiLine)
        {
            Name = _multiLineMode ? "切换为回车直发单行模式" : "切换为多行输入模式",
            Icon = IconCatalog.Edit,
            Result = CommandResult.KeepOpen(),
        })
        {
            Title = _multiLineMode ? "切换为回车直发单行模式" : "切换为多行输入模式",
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.L),
        },
    ];

    private ICommandResult OnCardAction(string action, string prompt, bool attachClipboard)
    {
        _draftPrompt = prompt;
        _attachClipboardDefault = attachClipboard;

        if (string.Equals(action, "pickFile", StringComparison.OrdinalIgnoreCase))
        {
            return PickFiles(imagesOnly: false);
        }

        if (string.Equals(action, "pickImage", StringComparison.OrdinalIgnoreCase))
        {
            return PickFiles(imagesOnly: true);
        }

        if (string.Equals(action, "toggleMode", StringComparison.OrdinalIgnoreCase))
        {
            ToggleMultiLine();
            return CommandResult.KeepOpen();
        }

        if (string.Equals(action, "clearAttachments", StringComparison.OrdinalIgnoreCase))
        {
            _attachments.Clear();
            _form = BuildForm();
            RaiseItemsChanged();
            return CommandResult.KeepOpen();
        }

        return ExecuteSend(prompt, attachClipboard);
    }

    private CommandResult ExecuteSend(string prompt, bool attachClipboard)
    {
        var finalPrompt = prompt?.Trim() ?? string.Empty;
        var attachments = new List<ChatAttachment>(_attachments);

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
                Message = "请输入追问内容或添加附件",
                Result = CommandResult.KeepOpen(),
            });
        }

        _services.TaskManager.MarkSessionViewing(_sessionId);
        _services.TaskManager.StartPrompt(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        _draftPrompt = string.Empty;
        _attachments.Clear();
        _onSubmitted?.Invoke();
        return CommandResult.GoBack();
    }

    private CommandResult PickFiles(bool imagesOnly)
    {
        var picked = NativeFilePicker.PickAttachments(imagesOnly);
        if (picked.Count == 0)
        {
            return CommandResult.KeepOpen();
        }

        _attachments.AddRange(picked);
        _form = BuildForm();
        RaiseItemsChanged();
        return CommandResult.ShowToast(new ToastArgs
        {
            Message = $"已添加 {picked.Count} 个附件",
            Result = CommandResult.KeepOpen(),
        });
    }

    private void ToggleMultiLine()
    {
        _multiLineMode = !_multiLineMode;
        _form = BuildForm();
        Commands = BuildCommands();
        RaiseItemsChanged();
    }

    private sealed partial class FollowUpCardForm : FormContent
    {
        private readonly Func<string, string, bool, ICommandResult> _onAction;

        public FollowUpCardForm(
            string draftPrompt,
            bool multiLineMode,
            bool attachClipboardDefault,
            IReadOnlyList<ChatAttachment> attachments,
            Func<string, string, bool, ICommandResult> onAction)
        {
            _onAction = onAction;
            var clip = ClipboardInspectionService.Inspect(loadImageBytes: false);
            var placeholder = multiLineMode
                ? "输入追问内容（支持多行粘贴代码；按 Ctrl+L 切回 Enter 回车直发）…"
                : "输入追问内容后直接按 Enter 发送并返回对话（按 Ctrl+L 切换多行模式）…";

            var attachFacts = string.Empty;
            if (attachments.Count > 0)
            {
                var lines = attachments.Select(a =>
                    $$"""{ "title": "[{{(a.IsImage ? "图片" : "文件")}}]", "value": "{{AdaptiveCardHelpers.EscapeJsonString(a.FileName)}}" }""");
                attachFacts = $$"""
                    ,
                    {
                        "type": "FactSet",
                        "facts": [{{string.Join(",", lines)}}]
                    }
                    """;
            }

            var clearAction = attachments.Count > 0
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

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "prompt",
                            "label": "继续追问{{(multiLineMode ? "（多行模式）" : "（按 Enter 立即发送）")}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(placeholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftPrompt)}}",
                            "isMultiline": {{(multiLineMode ? "true" : "false")}}
                        }{{attachFacts}},
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString($"附带当前剪贴板内容（{clip.FormatSummary()}）")}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(attachClipboardDefault ? "true" : "false")}}"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "发送追问",
                            "style": "positive",
                            "data": { "action": "send" }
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
                            "title": "{{(multiLineMode ? "单行直发 (Ctrl+L)" : "多行输入 (Ctrl+L)")}}",
                            "data": { "action": "toggleMode" }
                        }{{clearAction}}
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var action = "send";
            try
            {
                action = JsonNode.Parse(data)?.AsObject()?["action"]?.ToString() ?? "send";
            }
            catch
            {
            }

            var obj = JsonNode.Parse(inputs)?.AsObject();
            var prompt = obj?["prompt"]?.ToString() ?? string.Empty;
            var attachClipboard = string.Equals(obj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            return _onAction(action, prompt, attachClipboard);
        }
    }
}
