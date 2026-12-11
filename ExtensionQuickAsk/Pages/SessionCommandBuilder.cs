using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace ExtensionQuickAsk.Pages;

internal static partial class SessionCommandBuilder
{
    public static IContextItem[] BuildSessionCommands(
        AppServices services,
        ChatSession session,
        SessionRunStatus effectiveStatus,
        Action refreshPage,
        Action? onDeleted = null,
        IContextItem[]? leadingExtraCommands = null)
    {
        var list = new List<IContextItem>();

        if (leadingExtraCommands is { Length: > 0 })
        {
            list.AddRange(leadingExtraCommands);
        }

        var isRunning = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;

        if (isRunning)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                services.TaskManager.StopSession(session.Id);
                refreshPage();
            })
            {
                Name = "停止生成",
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = "已停止生成并保留已输出片段",
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = "停止生成",
                Subtitle = "立即中止当前流式请求并完整保留已生成内容",
                RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.S),
            });
        }
        else
        {
            if (effectiveStatus == SessionRunStatus.Paused)
            {
                list.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    services.TaskManager.MarkSessionViewing(session.Id);
                    services.TaskManager.ContinueGeneration(session.Id);
                    refreshPage();
                })
                {
                    Name = "继续生成",
                    Icon = IconCatalog.ContinuePlay,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "继续生成",
                    Subtitle = "从已中止处自动衔接上下文继续输出",
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.G),
                });
            }

            list.Add(new CommandContextItem(new FollowUpFormPage(services, session.Id, refreshPage))
            {
                Title = "继续追问（独立表单）",
                Subtitle = "快速打开多行追问框，无需滚动到页面底部",
                Icon = IconCatalog.FollowUp,
                RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.Enter),
            });

            if (session.TurnCount > 0)
            {
                list.Add(new CommandContextItem(new AnonymousCommand(() =>
                {
                    services.TaskManager.MarkSessionViewing(session.Id);
                    services.TaskManager.RegenerateLastTurn(session.Id);
                    refreshPage();
                })
                {
                    Name = "重新生成上一条回复",
                    Icon = IconCatalog.Regenerate,
                    Result = CommandResult.KeepOpen(),
                })
                {
                    Title = "重新生成上一条回复",
                    Subtitle = "使用当前模型重新生成最后一轮回答",
                    RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.R),
                });
            }
        }

        // Copy full latest assistant reply
        list.Add(new CommandContextItem(new CopyLatestReplyCommand(services, session.Id, codeBlockOnly: false))
        {
            Title = "复制完整回复",
            Subtitle = "将最新一条 AI 回复的完整 Markdown 复制到剪贴板",
            Icon = IconCatalog.Copy,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.C),
        });

        // Copy last code block
        list.Add(new CommandContextItem(new CopyLatestReplyCommand(services, session.Id, codeBlockOnly: true))
        {
            Title = "复制最后一个代码块",
            Subtitle = "自动提取最新回复中的最后一个代码块并复制",
            Icon = IconCatalog.CodeBlock,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.K),
        });

        list.Add(new CommandContextItem(new QuickAskPage(services))
        {
            Title = "发起新的快速提问",
            Subtitle = "打开快速提问页（支持文件、图片与剪贴板）",
            Icon = IconCatalog.QuickAsk,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.N),
        });

        list.Add(new Separator());

        // Switch model for this session
        list.Add(new CommandContextItem(new SwitchModelPage(services, session.Id, filterProviderId: null, onSwitched: refreshPage))
        {
            Title = "快捷切换模型",
            Subtitle = $"当前：{AiProviderMetadata.GetShortTagName(session.ProviderId)} / {session.Model}",
            Icon = IconCatalog.SwitchModel,
        });

        // Browse all history (paginated DynamicListPage)
        list.Add(new CommandContextItem(new SessionHistoryPage(services, session.Id))
        {
            Title = $"浏览全部历史消息（共 {session.TurnCount} 轮）",
            Subtitle = "支持倒序分页懒加载、关键词搜索与单轮完整精读",
            Icon = IconCatalog.History,
            RequestedShortcut = KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.H),
        });

        // Insert new context boundary divider
        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            services.TaskManager.InsertContextResetDivider(session.Id);
            refreshPage();
        })
        {
            Name = "从此处开启新上下文",
            Icon = IconCatalog.SplitContext,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = "已插入新上下文分割线（本地历史完整保留，AI 将从此处重新记忆）",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = "从此处开启新上下文",
            Subtitle = "清空发送给 AI 的历史记忆，但完整保留本地聊天记录",
        });

        // Export to local .md file
        list.Add(new CommandContextItem(new ExportSessionCommand(services, session.Id, toClipboard: false))
        {
            Title = "导出会话为本地 .md 文件",
            Subtitle = $"保存至 {services.ExportService.ExportDirectory}",
            Icon = IconCatalog.Export,
        });

        // Copy full conversation Markdown
        list.Add(new CommandContextItem(new ExportSessionCommand(services, session.Id, toClipboard: true))
        {
            Title = "复制完整会话 Markdown",
            Subtitle = "将本会话全部历史消息以 Markdown 复制到剪贴板",
            Icon = IconCatalog.Copy,
        });

        // Rename / Archive
        list.Add(new CommandContextItem(new RenameSessionPage(services, session.Id, refreshPage))
        {
            Title = session.IsTemporary ? "保存并重命名（归档）" : "重命名会话",
            Subtitle = session.IsTemporary ? "将当前临时快速提问归档为正式会话" : $"当前标题：{session.Title}",
            Icon = IconCatalog.Rename,
        });

        // Pin / Unpin
        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            services.TaskManager.TogglePinSession(session.Id);
            refreshPage();
        })
        {
            Name = session.IsPinned ? "取消置顶" : "置顶会话",
            Icon = session.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = session.IsPinned ? "已取消置顶" : "已置顶该会话",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = session.IsPinned ? "取消置顶" : "置顶会话",
        });

        list.Add(new Separator());

        // Clear messages (keep session metadata) with Confirm
        list.Add(new CommandContextItem(CreateClearMessagesCommand(services, session, refreshPage))
        {
            Title = "清空消息记录（保留配置）",
            Subtitle = "清除本会话所有历史消息，保留标题与模型设置",
            Icon = IconCatalog.ClearMessages,
        });

        // Delete entire session with Confirm
        list.Add(new CommandContextItem(CreateDeleteSessionCommand(services, session, onDeleted))
        {
            Title = "彻底删除此会话",
            Subtitle = "永久移除此会话及全部历史记录",
            Icon = IconCatalog.Delete,
            IsCritical = true,
        });

        return [.. list];
    }

    public static ICommand CreateClearMessagesCommand(AppServices services, ChatSession session, Action? afterClear = null)
    {
        var runningHint = services.TaskManager.IsSessionRunning(session.Id)
            ? "\n\n注意：检测到该会话当前正在后台生成，确认后将先安全中止任务再清空记录。"
            : string.Empty;

        return new AnonymousCommand(null)
        {
            Name = "清空消息记录",
            Icon = IconCatalog.ClearMessages,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = $"确认清空「{session.Title}」的消息记录？",
                Description = $"将清空该会话内的 {session.TurnCount} 轮对话记录，但保留会话标题与模型配置（{session.Model}）以便继续复用。{runningHint}",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    services.TaskManager.ClearSessionMessages(session.Id);
                    afterClear?.Invoke();
                })
                {
                    Name = "确认清空消息",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已清空「{session.Title}」的消息记录",
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };
    }

    public static ICommand CreateDeleteSessionCommand(AppServices services, ChatSession session, Action? afterDelete = null, bool goBackAfterDelete = true)
    {
        var runningHint = services.TaskManager.IsSessionRunning(session.Id)
            ? "\n\n注意：检测到该会话当前正在后台生成，确认后将先安全中止后台任务再彻底删除。"
            : string.Empty;

        return new AnonymousCommand(null)
        {
            Name = "彻底删除会话",
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = $"确认彻底删除会话「{session.Title}」？",
                Description = $"将永久移除该会话及其全部 {session.TurnCount} 轮历史消息，此操作不可撤销。{runningHint}",
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    services.TaskManager.DeleteSession(session.Id);
                    services.PageRegistry.Remove(session.Id);
                    afterDelete?.Invoke();
                })
                {
                    Name = "确认彻底删除",
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = $"已删除会话「{session.Title}」",
                        Result = goBackAfterDelete ? CommandResult.GoBack() : CommandResult.KeepOpen(),
                    }),
                },
            }),
        };
    }

    private sealed partial class CopyLatestReplyCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly string _sessionId;
        private readonly bool _codeBlockOnly;

        public CopyLatestReplyCommand(AppServices services, string sessionId, bool codeBlockOnly)
        {
            _services = services;
            _sessionId = sessionId;
            _codeBlockOnly = codeBlockOnly;
            Name = codeBlockOnly ? "复制最后一个代码块" : "复制完整回复";
            Icon = codeBlockOnly ? IconCatalog.CodeBlock : IconCatalog.Copy;
        }

        public override ICommandResult Invoke()
        {
            var live = _services.TaskManager.GetLiveSnapshot(_sessionId);
            var text = live?.CurrentContent;
            if (string.IsNullOrWhiteSpace(text))
            {
                text = _services.Repository.GetLastMessage(_sessionId, ChatMessageRole.Assistant)?.Content;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "当前会话暂无可复制的 AI 回复",
                    Result = CommandResult.KeepOpen(),
                });
            }

            if (_codeBlockOnly)
            {
                var code = MarkdownConversationFormatter.ExtractLastCodeBlock(text);
                if (string.IsNullOrWhiteSpace(code))
                {
                    return CommandResult.ShowToast(new ToastArgs
                    {
                        Message = "最新一条回复中未检测到代码块",
                        Result = CommandResult.KeepOpen(),
                    });
                }

                ClipboardHelper.SetText(code);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已复制最后一个代码块（{code.Length} 字符）",
                    Result = CommandResult.KeepOpen(),
                });
            }

            ClipboardHelper.SetText(text);
            return CommandResult.ShowToast(new ToastArgs
            {
                Message = $"已复制完整回复（{text.Length} 字符）",
                Result = CommandResult.KeepOpen(),
            });
        }
    }

    private sealed partial class ExportSessionCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly string _sessionId;
        private readonly bool _toClipboard;

        public ExportSessionCommand(AppServices services, string sessionId, bool toClipboard)
        {
            _services = services;
            _sessionId = sessionId;
            _toClipboard = toClipboard;
            Name = toClipboard ? "复制会话 Markdown" : "导出为 .md 文件";
            Icon = toClipboard ? IconCatalog.Copy : IconCatalog.Export;
        }

        public override ICommandResult Invoke()
        {
            var session = _services.Repository.GetSession(_sessionId);
            if (session is null)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = "会话不存在或已被删除",
                    Result = CommandResult.KeepOpen(),
                });
            }

            var messages = _services.Repository.GetAllMessagesForExport(_sessionId);
            if (_toClipboard)
            {
                var md = MarkdownConversationFormatter.BuildExportMarkdown(session, messages);
                ClipboardHelper.SetText(md);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已复制完整会话 Markdown（共 {messages.Count} 条消息）",
                    Result = CommandResult.KeepOpen(),
                });
            }

            try
            {
                var path = _services.ExportService.ExportToMarkdownFile(session, messages);
                ClipboardHelper.SetText(path);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"已导出至：{path}（路径已复制）",
                    Result = CommandResult.KeepOpen(),
                });
            }
            catch (Exception ex)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = $"导出失败：{ex.Message}",
                    Result = CommandResult.KeepOpen(),
                });
            }
        }
    }
}
