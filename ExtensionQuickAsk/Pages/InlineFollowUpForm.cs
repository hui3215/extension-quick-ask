using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class InlineFollowUpForm : FormContent
{
    private readonly AppServices _services;
    private readonly Func<string?> _sessionIdAccessor;
    private readonly Action _onSubmitted;

    public InlineFollowUpForm(AppServices services, Func<string?> sessionIdAccessor, Action onSubmitted)
    {
        _services = services;
        _sessionIdAccessor = sessionIdAccessor;
        _onSubmitted = onSubmitted;

        var clip = ClipboardInspectionService.Inspect(loadImageBytes: false);
        var clipTitle = $"附加当前剪贴板内容（{clip.FormatSummary()}）";

        TemplateJson = $$"""
            {
                "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                "type": "AdaptiveCard",
                "version": "1.6",
                "body": [
                    {
                        "type": "Input.Text",
                        "id": "prompt",
                        "label": "继续追问（输入后直接按 Enter 发送；按 Ctrl+Enter 可打开带附件/多行追问框）",
                        "placeholder": "在此输入追问内容并按 Enter 立即发送…",
                        "isMultiline": false
                    },
                    {
                        "type": "Input.Toggle",
                        "id": "attachClipboard",
                        "title": "{{AdaptiveCardHelpers.EscapeJsonString(clipTitle)}}",
                        "valueOn": "true",
                        "valueOff": "false",
                        "value": "false"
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
        var sessionId = _sessionIdAccessor();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return CommandResult.KeepOpen();
        }

        var obj = JsonNode.Parse(inputs)?.AsObject();
        var prompt = obj?["prompt"]?.ToString()?.Trim() ?? string.Empty;
        var attachClipboard = string.Equals(obj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

        var attachments = new List<ChatAttachment>();
        if (attachClipboard)
        {
            var clip = ClipboardInspectionService.Inspect(loadImageBytes: true);
            if (clip.ImageAttachment is not null)
            {
                attachments.Add(clip.ImageAttachment);
            }

            if (!string.IsNullOrWhiteSpace(clip.Text))
            {
                prompt = string.IsNullOrWhiteSpace(prompt)
                    ? $"请分析以下剪贴板内容：\n\n```\n{clip.Text}\n```"
                    : $"{prompt}\n\n---\n剪贴板文本：\n```\n{clip.Text}\n```";
            }
        }

        if (string.IsNullOrWhiteSpace(prompt) && attachments.Count == 0)
        {
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = "请输入追问内容或勾选剪贴板后再发送",
                Result = CommandResult.KeepOpen(),
            });
        }

        _services.TaskManager.MarkSessionViewing(sessionId);
        _services.TaskManager.StartPrompt(sessionId, prompt, attachments.Count > 0 ? attachments : null);
        _onSubmitted();
        return CommandResult.KeepOpen();
    }

    internal static string TryReadClipboardText()
    {
        try
        {
            return ClipboardHelper.GetText()?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
