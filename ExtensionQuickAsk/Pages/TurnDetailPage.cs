using System.Collections.Generic;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class TurnDetailPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly int _turnIndex;
    private readonly MarkdownContent _content = new(string.Empty);

    public TurnDetailPage(AppServices services, string sessionId, int turnIndex)
    {
        _services = services;
        _sessionId = sessionId;
        _turnIndex = turnIndex;

        Id = $"quickask.turn.{sessionId}.{turnIndex}";
        Name = $"查看第 {turnIndex} 轮完整回答";
        Title = $"第 {turnIndex} 轮完整对话";
        Icon = IconCatalog.History;
        _services.MermaidRenderer.DiagramRendered += RefreshBody;
    }

    public override IContent[] GetContent()
    {
        var session = _services.Repository.GetSession(_sessionId);
        var turn = _services.Repository.GetTurn(_sessionId, _turnIndex);
        if (session is null || turn is null)
        {
            Commands = [];
            return [new MarkdownContent("该历史轮次已不存在。")];
        }

        var assistantText = turn.AssistantMessage?.Content ?? string.Empty;
        var userText = turn.UserMessage?.Content ?? string.Empty;
        var commands = new List<IContextItem>();

        if (!string.IsNullOrWhiteSpace(assistantText))
        {
            commands.Add(new CommandContextItem(new AnonymousCommand(() => ClipboardHelper.SetText(assistantText))
            {
                Name = "复制完整回复",
                Icon = IconCatalog.Copy,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已复制第 {_turnIndex} 轮完整回复",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = "复制本轮完整回复",
            });

            var code = MarkdownConversationFormatter.ExtractLastCodeBlock(assistantText);
            if (!string.IsNullOrWhiteSpace(code))
            {
                commands.Add(new CommandContextItem(new AnonymousCommand(() => ClipboardHelper.SetText(code))
                {
                    Name = "复制本轮最后一个代码块",
                    Icon = IconCatalog.CodeBlock,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已复制第 {_turnIndex} 轮代码块",
                        Result = CommandResult.KeepOpen(),
                    }),
                })
                {
                    Title = "复制本轮最后一个代码块",
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(userText))
        {
            commands.Add(new CommandContextItem(new AnonymousCommand(() => ClipboardHelper.SetText(userText))
            {
                Name = "复制本轮提问",
                Icon = IconCatalog.Copy,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已复制第 {_turnIndex} 轮提问内容",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = "复制本轮提问",
            });
        }

        commands.Add(new CommandContextItem(_services.PageRegistry.GetOrCreate(_sessionId))
        {
            Title = "回到该会话最新对话",
            Icon = IconCatalog.Sessions,
        });

        Commands = [.. commands];
        RefreshBody();
        return [_content];
    }

    private void RefreshBody()
    {
        var session = _services.Repository.GetSession(_sessionId);
        var turn = _services.Repository.GetTurn(_sessionId, _turnIndex);
        if (session is null || turn is null)
        {
            return;
        }

        var global = _services.SettingsManager.GetSnapshot();
        _content.Body = MarkdownConversationFormatter.FormatTurnDetail(
            session,
            turn,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global));
    }
}
