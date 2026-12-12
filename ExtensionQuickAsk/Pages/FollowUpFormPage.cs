using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class FollowUpFormPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly Action? _onSubmitted;
    private readonly bool _editLastTurnMode;
    private readonly List<ChatAttachment> _attachments = [];
    private FollowUpCardForm _form;
    private string _draftPrompt;
    private bool _multiLineMode = true;
    private bool _attachClipboardDefault;

    public FollowUpFormPage(
        AppServices services,
        string sessionId,
        Action? onSubmitted = null,
        string? initialDraftPrompt = null,
        bool editLastTurnMode = false)
    {
        _services = services;
        _sessionId = sessionId;
        _onSubmitted = onSubmitted;
        _editLastTurnMode = editLastTurnMode;
        _draftPrompt = initialDraftPrompt?.Trim() ?? string.Empty;

        var session = services.Repository.GetSession(sessionId);
        Id = editLastTurnMode ? $"quickask.editlast.form.{sessionId}" : $"quickask.followup.{sessionId}";
        Name = editLastTurnMode ? "编辑上一条提问（多行）" : "多行 / 附件追问";
        Title = editLastTurnMode
            ? $"编辑上轮提问 · {IconCatalog.FormatShortTitle(session?.Title, 16)}"
            : $"多行追问 · {IconCatalog.FormatShortTitle(session?.Title, 18)}";
        Icon = editLastTurnMode ? IconCatalog.Edit : IconCatalog.AttachFile;
        AccentColor = session is not null
            ? IconCatalog.GetProviderAccentColor(session.ProviderId)
            : IconCatalog.StreamingColor;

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

    private IContextItem[] BuildCommands()
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(new AnonymousCommand(() => _ = PickFiles(imagesOnly: false))
            {
                Name = "上传文件",
                Icon = IconCatalog.AttachFile,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "上传文件",
                Subtitle = "附加本地代码、文档、CSV 或图片",
                RequestedShortcut = KeyboardShortcuts.AttachFile,
            },
            new CommandContextItem(new AnonymousCommand(() => _ = PickFiles(imagesOnly: true))
            {
                Name = "选择图片",
                Icon = IconCatalog.AttachImage,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "选择图片",
                Subtitle = "附加多模态图片输入（PNG / JPG / WebP）",
                RequestedShortcut = KeyboardShortcuts.AttachImage,
            },
            new CommandContextItem(new AnonymousCommand(ToggleMultiLine)
            {
                Name = _multiLineMode ? "切换为单行输入" : "切换为多行输入",
                Icon = IconCatalog.Edit,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = _multiLineMode ? "切换为单行输入" : "切换为多行输入",
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            },
        };

        if (_attachments.Count > 0)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(ClearAttachments)
            {
                Name = "清空附件",
                Icon = IconCatalog.Delete,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = $"清空已选附件 ({_attachments.Count})",
                IsCritical = true,
            });
        }

        return [.. list];
    }

    private CommandResult OnCardAction(string prompt, bool attachClipboard)
    {
        _draftPrompt = prompt;
        _attachClipboardDefault = attachClipboard;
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
                Message = "请输入追问内容、添加附件或勾选剪贴板后再发送",
                Result = CommandResult.KeepOpen(),
            });
        }

        _services.TaskManager.MarkSessionViewing(_sessionId);
        if (_editLastTurnMode)
        {
            _services.TaskManager.EditLastTurnAndRegenerate(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        }
        else
        {
            _services.TaskManager.StartPrompt(_sessionId, finalPrompt, attachments.Count > 0 ? attachments : null);
        }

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
        Commands = BuildCommands();
        RaiseItemsChanged();
        return CommandResult.ShowToast(new ToastArgs
        {
            Message = $"已添加 {picked.Count} 个附件",
            Result = CommandResult.KeepOpen(),
        });
    }

    private void ClearAttachments()
    {
        _attachments.Clear();
        _form = BuildForm();
        Commands = BuildCommands();
        RaiseItemsChanged();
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
        private readonly Func<string, bool, ICommandResult> _onSubmit;

        public FollowUpCardForm(
            string draftPrompt,
            bool multiLineMode,
            bool attachClipboardDefault,
            IReadOnlyList<ChatAttachment> attachments,
            Func<string, bool, ICommandResult> onSubmit)
        {
            _onSubmit = onSubmit;
            var clip = ClipboardInspectionService.InspectCachedMetadata();
            var placeholder = multiLineMode
                ? "输入多行追问或粘贴代码片段…"
                : "输入追问内容…";

            var attachFacts = string.Empty;
            if (attachments.Count > 0)
            {
                var lines = attachments.Select(a =>
                    $$"""{ "title": "{{(a.IsImage ? "图片" : "文件")}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString(a.FileName)}}" }""");
                attachFacts = $$"""
                    ,
                    {
                        "type": "FactSet",
                        "spacing": "Small",
                        "facts": [{{string.Join(",", lines)}}]
                    }
                    """;
            }

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "prompt",
                            "label": "追问内容",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(placeholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftPrompt)}}",
                            "isMultiline": {{(multiLineMode ? "true" : "false")}}
                        }{{attachFacts}},
                        {
                            "type": "Input.Toggle",
                            "id": "attachClipboard",
                            "title": "{{AdaptiveCardHelpers.EscapeJsonString($"附带剪贴板（{clip.FormatSummary()}）")}}",
                            "valueOn": "true",
                            "valueOff": "false",
                            "value": "{{(attachClipboardDefault ? "true" : "false")}}",
                            "spacing": "Small"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "发送追问",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var prompt = obj?["prompt"]?.ToString() ?? string.Empty;
            var attachClipboard = string.Equals(obj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            return _onSubmit(prompt, attachClipboard);
        }
    }
}
