using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal static partial class SessionCommandBuilder
{
    public static IContextItem[] BuildSessionCommands(
        AppServices services,
        ChatSession session,
        SessionRunStatus effectiveStatus,
        Action refreshPage,
        Action? onDeleted = null,
        ICommand? newQuickAskCommand = null,
        bool hasReasoningContent = false,
        bool isReasoningCollapsed = true,
        Action? onToggleReasoning = null,
        IReadOnlyList<ExtractedMarkdownImage>? renderedImages = null)
    {
        var list = new List<IContextItem>();
        var isRunning = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var quickFollowUpPage = new QuickFollowUpPage(services, session.Id, refreshPage);
        var copyFullReplyCmd = new CopyLatestReplyCommand(services, session.Id, codeBlockOnly: false);
        var copyLastCodeCmd = new CopyLatestReplyCommand(services, session.Id, codeBlockOnly: true);

        var canContinue = !isRunning &&
                          (effectiveStatus == SessionRunStatus.Paused ||
                           (effectiveStatus == SessionRunStatus.Error && services.TaskManager.CanContinueSession(session.Id)));

        if (isRunning)
        {
            // Primary (Enter): Stop generation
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
                Subtitle = "立即中止当前流式请求并保留已生成内容",
                RequestedShortcut = KeyboardShortcuts.StopGeneration,
            });

            // Secondary (Ctrl+Enter): Interrupt & follow up directly
            list.Add(new CommandContextItem(quickFollowUpPage)
            {
                Title = "打断并继续追问",
                Subtitle = "直接输入新追问，发送时自动停止当前流式回复",
                Icon = IconCatalog.FollowUp,
            });
        }
        else if (canContinue)
        {
            // Primary (Enter): Continue generation (supports both Paused and partial Error breakpoint resume)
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
                Subtitle = effectiveStatus == SessionRunStatus.Error
                    ? "从上次中断处自动衔接已生成内容继续输出"
                    : "从已暂停处自动衔接上下文继续输出",
                RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
            });

            // Secondary (Ctrl+Enter): Quick follow-up
            list.Add(new CommandContextItem(quickFollowUpPage)
            {
                Title = "继续追问",
                Subtitle = "打开极速追问台（右侧同步对照上轮答案）",
                Icon = IconCatalog.FollowUp,
            });
        }
        else
        {
            // Primary (Enter): Quick follow-up (zero-tab DynamicListPage)
            list.Add(new CommandContextItem(quickFollowUpPage)
            {
                Title = "继续追问",
                Subtitle = "打开极速追问台（支持上轮答案对照、快捷意图与剪贴板）",
                Icon = IconCatalog.FollowUp,
            });

            // Secondary (Ctrl+Enter): Copy latest full reply
            list.Add(new CommandContextItem(copyFullReplyCmd)
            {
                Title = "复制完整回复",
                Subtitle = "复制最新一条 AI 回复的完整 Markdown",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });
        }

        // Ensure Copy Full Reply is always accessible via Ctrl+Shift+C when streaming/continuable too
        if (isRunning || canContinue)
        {
            list.Add(new CommandContextItem(copyFullReplyCmd)
            {
                Title = "复制完整回复",
                Subtitle = "复制最新一条 AI 回复的完整 Markdown",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });
        }

        // Copy last code block (Ctrl+Shift+K)
        list.Add(new CommandContextItem(copyLastCodeCmd)
        {
            Title = "复制最后一个代码块",
            Subtitle = "提取最新回复中的最后一个代码块或 Mermaid 源码",
            Icon = IconCatalog.CodeBlock,
            RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
        });

        // Multi-code-block picker (Ctrl+Shift+B) when latest reply has >= 2 code blocks
        var latestReplyText = services.TaskManager.GetLiveSnapshot(session.Id)?.CurrentContent;
        if (string.IsNullOrWhiteSpace(latestReplyText))
        {
            latestReplyText = services.Repository.GetLastMessage(session.Id, ChatMessageRole.Assistant)?.Content;
        }

        var codeBlocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(latestReplyText);
        if (codeBlocks.Count >= 2 && !string.IsNullOrWhiteSpace(latestReplyText))
        {
            list.Add(new CommandContextItem(new CodeBlockPickerPage(services, latestReplyText, session.Title))
            {
                Title = $"选择代码块复制（共 {codeBlocks.Count} 段）",
                Subtitle = "按语言/关键词筛选并预览每一段代码，回车即复制",
                Icon = IconCatalog.CodeBlock,
                RequestedShortcut = KeyboardShortcuts.PickCodeBlock,
            });
        }

        // Image gallery picker (Ctrl+Shift+I) when rendered conversation contains >= 1 image
        if (renderedImages is { Count: > 0 })
        {
            list.Add(new CommandContextItem(new ImageGalleryPickerPage(services, renderedImages, session.Title))
            {
                Title = $"查看与操作图片（共 {renderedImages.Count} 张）",
                Subtitle = "大图预览、系统看图器打开、复制图片到剪贴板或定位缓存目录",
                Icon = IconCatalog.AttachImage,
                RequestedShortcut = KeyboardShortcuts.PickImage,
            });
        }

        // Multiline & attachment follow-up form (Ctrl+L)
        list.Add(new CommandContextItem(new FollowUpFormPage(services, session.Id, refreshPage))
        {
            Title = "多行 / 附件追问",
            Subtitle = "粘贴多行代码或附加本地文件与图片追问",
            Icon = IconCatalog.AttachFile,
            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
        });

        // Edit last user prompt & regenerate (Ctrl+E)
        if (session.TurnCount > 0)
        {
            var lastUserPrompt = services.Repository.GetLastMessage(session.Id, ChatMessageRole.User)?.Content ?? string.Empty;
            var hasNewlines = lastUserPrompt.Contains('\n', StringComparison.Ordinal);
            ICommand editLastCmd = hasNewlines
                ? new FollowUpFormPage(services, session.Id, refreshPage, initialDraftPrompt: lastUserPrompt, editLastTurnMode: true)
                : new QuickFollowUpPage(services, session.Id, refreshPage, editLastTurnMode: true, initialPrompt: lastUserPrompt);

            list.Add(new CommandContextItem(editLastCmd)
            {
                Title = "编辑上一条提问并重发",
                Subtitle = "修改上轮提问内容并替换该轮回复，不污染上下文",
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            });
        }

        // Toggle reasoning chain expand/collapse (Ctrl+Shift+T)
        if (hasReasoningContent && onToggleReasoning is not null)
        {
            var toggleLabel = isReasoningCollapsed ? "展开深度思考过程" : "收起深度思考过程";
            list.Add(new CommandContextItem(new AnonymousCommand(onToggleReasoning)
            {
                Name = toggleLabel,
                Icon = IconCatalog.ReasoningCapability,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = toggleLabel,
                Subtitle = "切换当前会话推理链的显示与折叠状态",
                RequestedShortcut = KeyboardShortcuts.ToggleReasoning,
            });
        }

        if (!isRunning && session.TurnCount > 0)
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
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            });
        }

        // New quick ask (Ctrl+N) — single canonical entry, no duplicate
        var askCmd = newQuickAskCommand ?? new QuickAskLauncherPage(services);
        list.Add(new CommandContextItem(askCmd)
        {
            Title = "发起新的快速提问",
            Subtitle = "打开极速提问台（当前对话安全保留在后台与历史中）",
            Icon = IconCatalog.QuickAsk,
            RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
        });

        list.Add(new Separator());

        // Switch model for this session (Ctrl+M)
        list.Add(new CommandContextItem(new SwitchModelPage(services, session.Id, filterProviderId: null, onSwitched: refreshPage))
        {
            Title = "切换当前会话模型",
            Subtitle = $"当前：{AiProviderMetadata.GetShortTagName(session.ProviderId)} / {session.Model}",
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        // Browse all history (Ctrl+H)
        list.Add(new CommandContextItem(new SessionHistoryPage(services, session.Id))
        {
            Title = $"浏览全部历史消息（共 {session.TurnCount} 轮）",
            Subtitle = "倒序分页懒加载、关键词检索与单轮精读",
            Icon = IconCatalog.History,
            RequestedShortcut = KeyboardShortcuts.OpenHistory,
        });

        // Insert new context boundary divider (Ctrl+Shift+N)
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
                Message = "已插入新上下文分割线（本地历史完整保留）",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = "从此处开启新上下文",
            Subtitle = "重置发送给 AI 的历史记忆，完整保留本地记录",
            RequestedShortcut = KeyboardShortcuts.NewContextDivider,
        });

        // Smart context summary compression (Ctrl+Shift+U)
        if (!isRunning && session.TurnCount >= 2)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = "正在调用模型压缩历史上下文为前情摘要…",
                    State = MessageState.Info,
                    Progress = new ProgressState { IsIndeterminate = true },
                };
                ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    var (ok, msg) = await services.TaskManager.CompressContextWithSummaryAsync(session.Id).ConfigureAwait(false);
                    ExtensionHost.HideStatus(statusMsg);
                    if (ok)
                    {
                        refreshPage();
                    }

                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = msg,
                        State = ok ? MessageState.Success : MessageState.Error,
                    }).Show();
                });
            })
            {
                Name = "压缩历史为摘要并开启新上下文",
                Icon = IconCatalog.SplitContext,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "智能压缩历史并开启新上下文",
                Subtitle = "提炼前情摘要作为新上下文起点，既省 Token 又不失忆",
                RequestedShortcut = KeyboardShortcuts.CompressContext,
            });
        }

        // Extract long-term memories from current conversation (Ctrl+Shift+M)
        if (!isRunning && session.TurnCount > 0)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = "正在从当前对话提炼长期记忆…",
                    State = MessageState.Info,
                    Progress = new ProgressState { IsIndeterminate = true },
                };
                ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    var (ok, msg, _, _) = await services.TaskManager.ExtractMemoriesFromSessionAsync(session.Id).ConfigureAwait(false);
                    ExtensionHost.HideStatus(statusMsg);
                    if (ok)
                    {
                        refreshPage();
                    }

                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = msg,
                        State = ok ? MessageState.Success : MessageState.Error,
                    }).Show();
                });
            })
            {
                Name = "从当前对话提炼记忆",
                Icon = IconCatalog.Memory,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "从当前对话提炼记忆",
                Subtitle = "AI 抽取稳定偏好、项目信息与约束并自动去重入库",
                RequestedShortcut = KeyboardShortcuts.ExtractMemory,
            });

            // Extract Todo items from current conversation (Ctrl+Shift+L): zero-token local checklist first, AI fallback
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = "正在从当前对话提取待办事项…",
                    State = MessageState.Info,
                    Progress = new ProgressState { IsIndeterminate = true },
                };
                ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    var (ok, msg, _, _, _) = await services.TaskManager.ExtractTodosFromSessionAsync(session.Id, forceAi: false).ConfigureAwait(false);
                    ExtensionHost.HideStatus(statusMsg);
                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = msg,
                        State = ok ? MessageState.Success : MessageState.Error,
                    }).Show();
                });
            })
            {
                Name = "从当前对话提取 Todo",
                Icon = IconCatalog.TodoList,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "从当前对话提取 Todo",
                Subtitle = "优先零消耗提取回复中的 - [ ] 清单，无列表时自动 AI 智能提取",
                RequestedShortcut = KeyboardShortcuts.ExtractTodo,
            });

            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = "正在调用 AI 智能提取对话中的行动项为 Todo…",
                    State = MessageState.Info,
                    Progress = new ProgressState { IsIndeterminate = true },
                };
                ExtensionHost.ShowStatus(statusMsg, StatusContext.Page);

                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    var (ok, msg, _, _, _) = await services.TaskManager.ExtractTodosFromSessionAsync(session.Id, forceAi: true).ConfigureAwait(false);
                    ExtensionHost.HideStatus(statusMsg);
                    new ToastStatusMessage(new StatusMessage
                    {
                        Message = msg,
                        State = ok ? MessageState.Success : MessageState.Error,
                    }).Show();
                });
            })
            {
                Name = "AI 智能提取行动项为 Todo",
                Icon = IconCatalog.AiSparkle,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = "AI 智能提取行动项为 Todo",
                Subtitle = "始终通过模型识别隐含下一步行动、优先级与截止日期",
            });
        }

        // Toggle long-term memory for this session
        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            services.TaskManager.SetSessionUseMemory(session.Id, !session.UseMemory);
            refreshPage();
        })
        {
            Name = session.UseMemory ? "本会话停用长期记忆" : "本会话启用长期记忆",
            Icon = IconCatalog.Memory,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = session.UseMemory ? "已在本会话停用长期记忆注入" : "已在本会话启用长期记忆注入",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = session.UseMemory ? "本会话停用长期记忆" : "本会话启用长期记忆",
            Subtitle = session.UseMemory ? "当前会话已开启记忆召回，点击可临时隔离" : "当前会话已隔离历史记忆，点击重新开启",
        });

        // Toggle web search tools for this session (Ctrl+Shift+W)
        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            services.TaskManager.SetSessionUseWebSearch(session.Id, !session.UseWebSearch);
            refreshPage();
        })
        {
            Name = session.UseWebSearch ? "本会话停用联网搜索" : "本会话启用联网搜索",
            Icon = IconCatalog.WebSearch,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = session.UseWebSearch ? "已在本会话停用联网搜索工具（/web 仍可单次触发）" : "已在本会话启用联网搜索工具（web_search / fetch_webpage）",
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = session.UseWebSearch ? "本会话停用联网搜索" : "本会话启用联网搜索",
            Subtitle = session.UseWebSearch
                ? $"当前会话允许 AI 联网检索（{WebSearchEngineMetadata.GetShortName(services.SettingsManager.GetSnapshot().WebSearchEngine)}）"
                : "当前会话已禁用联网搜索，点击或按 Ctrl+Shift+W 重新开启",
            RequestedShortcut = KeyboardShortcuts.ToggleWebSearch,
        });

        // Rename / Archive (F2)
        list.Add(new CommandContextItem(new RenameSessionPage(services, session.Id, refreshPage))
        {
            Title = session.IsTemporary ? "保存并重命名（归档）" : "重命名会话",
            Subtitle = session.IsTemporary ? "将临时快速提问归档为正式会话" : $"当前标题：{session.Title}",
            Icon = IconCatalog.Rename,
            RequestedShortcut = KeyboardShortcuts.Rename,
        });

        // Pin / Unpin (Ctrl+P)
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
            RequestedShortcut = KeyboardShortcuts.TogglePin,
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
            Subtitle = "复制全部历史对话到剪贴板",
            Icon = IconCatalog.Copy,
        });

        list.Add(new Separator());

        // Clear messages (keep session metadata) with Confirm
        list.Add(new CommandContextItem(CreateClearMessagesCommand(services, session, refreshPage))
        {
            Title = "清空消息记录（保留配置）",
            Subtitle = "清除本会话所有历史消息，保留标题与模型设置",
            Icon = IconCatalog.ClearMessages,
        });

        // Delete entire session with Confirm (Ctrl+Delete)
        list.Add(new CommandContextItem(CreateDeleteSessionCommand(services, session, onDeleted))
        {
            Title = "彻底删除此会话",
            Subtitle = "永久移除此会话及全部历史记录",
            Icon = IconCatalog.Delete,
            IsCritical = true,
            RequestedShortcut = KeyboardShortcuts.DeleteSession,
        });

        return [.. list];
    }

    public static ICommandResult CopyTextWithSettingsFeedback(
        AppServices services,
        string text,
        string successMessage)
    {
        ClipboardHelper.SetText(text);
        var hideAfterCopy = services.SettingsManager.GetSnapshot().HideAfterCopy;
        if (hideAfterCopy)
        {
            new ToastStatusMessage(new StatusMessage
            {
                Message = successMessage,
                State = MessageState.Success,
            }).Show();
            return CommandResult.Hide();
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = successMessage,
            Result = CommandResult.KeepOpen(),
        });
    }

    public static ICommand CreateCopyLatestReplyCommand(AppServices services, string sessionId, bool codeBlockOnly) =>
        new CopyLatestReplyCommand(services, sessionId, codeBlockOnly);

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
                    services.AutoScrollService.ClearSession(session.Id);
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

                return CopyTextWithSettingsFeedback(
                    _services,
                    code,
                    $"已复制最后一个代码块（{code.Length} 字符）");
            }

            return CopyTextWithSettingsFeedback(
                _services,
                text,
                $"已复制完整回复（{text.Length} 字符）");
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
                return CopyTextWithSettingsFeedback(
                    _services,
                    md,
                    $"已复制完整会话 Markdown（共 {messages.Count} 条消息）");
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
