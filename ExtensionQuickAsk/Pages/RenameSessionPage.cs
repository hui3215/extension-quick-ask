using System;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class RenameSessionPage : ContentPage
{
    private readonly RenameForm _form;

    public RenameSessionPage(AppServices services, string sessionId, Action? onRenamed = null)
    {
        var session = services.Repository.GetSession(sessionId);
        Id = $"quickask.rename.{sessionId}";
        Name = session?.IsTemporary == true ? "保存并重命名会话" : "重命名会话";
        Title = session?.IsTemporary == true ? "保存/归档临时会话" : "重命名会话";
        Icon = IconCatalog.Rename;
        _form = new RenameForm(services, sessionId, session?.Title ?? "新对话", onRenamed);
    }

    public override IContent[] GetContent() => [_form];

    private sealed partial class RenameForm : FormContent
    {
        private readonly AppServices _services;
        private readonly string _sessionId;
        private readonly Action? _onRenamed;

        public RenameForm(AppServices services, string sessionId, string currentTitle, Action? onRenamed)
        {
            _services = services;
            _sessionId = sessionId;
            _onRenamed = onRenamed;

            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "title",
                            "label": "会话名称",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(currentTitle)}}",
                            "placeholder": "输入便于检索的简短标题（建议 ≤ 20 字）",
                            "isRequired": true,
                            "errorMessage": "会话名称不能为空"
                        }
                    ],
                    "actions": [
                        {
                            "type": "Action.Submit",
                            "title": "保存名称",
                            "style": "positive"
                        }
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            var obj = JsonNode.Parse(inputs)?.AsObject();
            var title = obj?["title"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "会话名称不能为空",
                    Result = CommandResult.KeepOpen(),
                });
            }

            _services.TaskManager.RenameSession(_sessionId, title);
            _onRenamed?.Invoke();
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"会话已保存为「{title}」",
                Result = CommandResult.GoBack(),
            });
        }
    }
}
