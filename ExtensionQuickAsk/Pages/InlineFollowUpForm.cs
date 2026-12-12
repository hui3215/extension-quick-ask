using System;
using System.Text.Json.Nodes;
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

        TemplateJson = """
            {
                "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                "type": "AdaptiveCard",
                "version": "1.6",
                "body": [
                    {
                        "type": "Input.Text",
                        "id": "prompt",
                        "placeholder": "继续追问…（也可随时按 Enter 打开极速追问台）",
                        "isMultiline": false
                    }
                ],
                "actions": [
                    {
                        "type": "Action.Submit",
                        "title": "发送",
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

        if (string.IsNullOrWhiteSpace(prompt))
        {
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = "请输入追问内容",
                Result = CommandResult.KeepOpen(),
            });
        }

        _services.TaskManager.MarkSessionViewing(sessionId);
        _services.TaskManager.StartPrompt(sessionId, prompt);
        _onSubmitted();
        return CommandResult.KeepOpen();
    }
}
