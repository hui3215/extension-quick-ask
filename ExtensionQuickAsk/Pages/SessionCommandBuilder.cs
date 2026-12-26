using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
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
        var quickFollowUpPage = new QuickFollowUpPage(
            services,
            session.Id,
            refreshPage,
            initialTitle: session.Title,
            initialProviderId: session.ProviderId);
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
                Name = UiStrings.CmdStopGen,
                Icon = IconCatalog.Stop,
                Result = CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.CmdStopGenToast,
                    Result = CommandResult.KeepOpen(),
                }),
            })
            {
                Title = UiStrings.CmdStopGen,
                Subtitle = UiStrings.CmdStopGenSub,
                RequestedShortcut = KeyboardShortcuts.StopGeneration,
            });

            // Secondary (Ctrl+Enter): Interrupt & follow up directly
            list.Add(new CommandContextItem(quickFollowUpPage)
            {
                Title = UiStrings.CmdInterruptFollowUp,
                Subtitle = UiStrings.CmdInterruptFollowUpSub,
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
                Name = UiStrings.CmdContinueGen,
                Icon = IconCatalog.ContinuePlay,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CmdContinueGen,
                Subtitle = effectiveStatus == SessionRunStatus.Error
                    ? UiStrings.CmdContinueGenErrorSub
                    : UiStrings.CmdContinueGenPausedSub,
                RequestedShortcut = KeyboardShortcuts.ContinueGeneration,
            });

            // Secondary (Ctrl+Enter): Quick follow-up
            list.Add(new CommandContextItem(quickFollowUpPage)
            {
                Title = UiStrings.QuickFollowUpName,
                Subtitle = UiStrings.CmdQuickFollowUpSubBrief,
                Icon = IconCatalog.FollowUp,
            });
        }
        else
        {
            // Primary (Enter): Quick follow-up (zero-tab DynamicListPage)
            list.Add(new CommandContextItem(quickFollowUpPage)
            {
                Title = UiStrings.QuickFollowUpName,
                Subtitle = UiStrings.CmdQuickFollowUpSubFull,
                Icon = IconCatalog.FollowUp,
            });

            // Secondary (Ctrl+Enter): Copy latest full reply
            list.Add(new CommandContextItem(copyFullReplyCmd)
            {
                Title = UiStrings.CmdCopyFullReply,
                Subtitle = UiStrings.CmdCopyFullReplySub,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });
        }

        // Ensure Copy Full Reply is always accessible via Ctrl+Shift+C when streaming/continuable too
        if (isRunning || canContinue)
        {
            list.Add(new CommandContextItem(copyFullReplyCmd)
            {
                Title = UiStrings.CmdCopyFullReply,
                Subtitle = UiStrings.CmdCopyFullReplySub,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });
        }

        // Copy last code block (Ctrl+Shift+K)
        list.Add(new CommandContextItem(copyLastCodeCmd)
        {
            Title = UiStrings.CmdCopyLastCode,
            Subtitle = UiStrings.CmdCopyLastCodeSub,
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
                Title = UiStrings.CmdPickCodeBlock(codeBlocks.Count),
                Subtitle = UiStrings.CmdPickCodeBlockSub,
                Icon = IconCatalog.CodeBlock,
                RequestedShortcut = KeyboardShortcuts.PickCodeBlock,
            });
        }

        // Image gallery picker (Ctrl+Shift+I) when rendered conversation contains >= 1 image
        if (renderedImages is { Count: > 0 })
        {
            list.Add(new CommandContextItem(new ImageGalleryPickerPage(services, renderedImages, session.Title))
            {
                Title = UiStrings.CmdPickImages(renderedImages.Count),
                Subtitle = UiStrings.CmdPickImagesSub,
                Icon = IconCatalog.AttachImage,
                RequestedShortcut = KeyboardShortcuts.PickImage,
            });
        }

        // Multiline & attachment follow-up form (Ctrl+L)
        list.Add(new CommandContextItem(new FollowUpFormPage(
            services,
            session.Id,
            refreshPage,
            initialTitle: session.Title,
            initialProviderId: session.ProviderId))
        {
            Title = UiStrings.FollowUpFormName,
            Subtitle = UiStrings.CmdMultilineFollowUpSub,
            Icon = IconCatalog.AttachFile,
            RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
        });

        // Edit last user prompt & regenerate (Ctrl+E)
        if (session.TurnCount > 0)
        {
            var lastUserPrompt = services.Repository.GetLastMessage(session.Id, ChatMessageRole.User)?.Content ?? string.Empty;
            var hasNewlines = lastUserPrompt.Contains('\n', StringComparison.Ordinal);
            ICommand editLastCmd = hasNewlines
                ? new FollowUpFormPage(services, session.Id, refreshPage, initialDraftPrompt: lastUserPrompt, editLastTurnMode: true, initialTitle: session.Title, initialProviderId: session.ProviderId)
                : new QuickFollowUpPage(services, session.Id, refreshPage, editLastTurnMode: true, initialPrompt: lastUserPrompt, initialTitle: session.Title, initialProviderId: session.ProviderId);

            list.Add(new CommandContextItem(editLastCmd)
            {
                Title = UiStrings.CmdEditLastPrompt,
                Subtitle = UiStrings.CmdEditLastPromptSub,
                Icon = IconCatalog.Edit,
                RequestedShortcut = KeyboardShortcuts.EditItem,
            });
        }

        // Toggle reasoning chain expand/collapse (Ctrl+Shift+T)
        if (hasReasoningContent && onToggleReasoning is not null)
        {
            var toggleLabel = isReasoningCollapsed ? UiStrings.CmdExpandReasoning : UiStrings.CmdCollapseReasoning;
            list.Add(new CommandContextItem(new AnonymousCommand(onToggleReasoning)
            {
                Name = toggleLabel,
                Icon = IconCatalog.ReasoningCapability,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = toggleLabel,
                Subtitle = UiStrings.CmdToggleReasoningSub,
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
                Name = UiStrings.CmdRegenerateLast,
                Icon = IconCatalog.Regenerate,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CmdRegenerateLast,
                Subtitle = UiStrings.CmdRegenerateLastSub,
                RequestedShortcut = KeyboardShortcuts.RegenerateOrRefresh,
            });
        }

        // New quick ask (Ctrl+N) — single canonical entry, no duplicate
        var askCmd = newQuickAskCommand ?? services.GetSharedLauncherPage();
        list.Add(new CommandContextItem(askCmd)
        {
            Title = UiStrings.CmdNewQuickAsk,
            Subtitle = UiStrings.CmdNewQuickAskSub,
            Icon = IconCatalog.QuickAsk,
            RequestedShortcut = KeyboardShortcuts.NewQuickAsk,
        });

        list.Add(new Separator());

        // Switch model for this session (Ctrl+M)
        list.Add(new CommandContextItem(new SwitchModelPage(services, session.Id, filterProviderId: null, onSwitched: refreshPage))
        {
            Title = UiStrings.CmdSwitchSessionModel,
            Subtitle = UiStrings.CmdCurrentModelSub(AiProviderMetadata.GetShortTagName(session.ProviderId), session.Model),
            Icon = IconCatalog.SwitchModel,
            RequestedShortcut = KeyboardShortcuts.SwitchModel,
        });

        // Browse all history (Ctrl+H)
        list.Add(new CommandContextItem(new SessionHistoryPage(services, session.Id, initialTitle: session.Title, initialProviderId: session.ProviderId))
        {
            Title = UiStrings.CmdBrowseHistory(session.TurnCount),
            Subtitle = UiStrings.CmdBrowseHistorySub,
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
            Name = UiStrings.CmdNewContext,
            Icon = IconCatalog.SplitContext,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = UiStrings.CmdNewContextToast,
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = UiStrings.CmdNewContext,
            Subtitle = UiStrings.CmdNewContextSub,
            RequestedShortcut = KeyboardShortcuts.NewContextDivider,
        });

        // Smart context summary compression (Ctrl+Shift+U)
        if (!isRunning && session.TurnCount >= 2)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = UiStrings.CmdCompressingStatus,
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
                Name = UiStrings.CmdCompressName,
                Icon = IconCatalog.SplitContext,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CmdCompressTitle,
                Subtitle = UiStrings.CmdCompressSub,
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
                    Message = UiStrings.CmdExtractingMemoryStatus,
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
                Name = UiStrings.CmdExtractMemory,
                Icon = IconCatalog.Memory,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CmdExtractMemory,
                Subtitle = UiStrings.CmdExtractMemorySub,
                RequestedShortcut = KeyboardShortcuts.ExtractMemory,
            });

            // Extract Todo items from current conversation (Ctrl+Shift+L): zero-token local checklist first, AI fallback
            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = UiStrings.CmdExtractingTodosStatus,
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
                Name = UiStrings.CmdExtractTodos,
                Icon = IconCatalog.TodoList,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CmdExtractTodos,
                Subtitle = UiStrings.CmdExtractTodosSub,
                RequestedShortcut = KeyboardShortcuts.ExtractTodo,
            });

            list.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                var statusMsg = new StatusMessage
                {
                    Message = UiStrings.CmdAiExtractingTodosStatus,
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
                Name = UiStrings.CmdAiExtractTodos,
                Icon = IconCatalog.AiSparkle,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = UiStrings.CmdAiExtractTodos,
                Subtitle = UiStrings.CmdAiExtractTodosSub,
            });
        }

        // Toggle long-term memory for this session
        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            services.TaskManager.SetSessionUseMemory(session.Id, !session.UseMemory);
            refreshPage();
        })
        {
            Name = session.UseMemory ? UiStrings.CmdDisableSessionMemory : UiStrings.CmdEnableSessionMemory,
            Icon = IconCatalog.Memory,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = session.UseMemory ? UiStrings.CmdDisableSessionMemoryToast : UiStrings.CmdEnableSessionMemoryToast,
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = session.UseMemory ? UiStrings.CmdDisableSessionMemory : UiStrings.CmdEnableSessionMemory,
            Subtitle = session.UseMemory ? UiStrings.CmdDisableSessionMemorySub : UiStrings.CmdEnableSessionMemorySub,
        });

        // Toggle web search tools for this session (Ctrl+Shift+W)
        list.Add(new CommandContextItem(new AnonymousCommand(() =>
        {
            services.TaskManager.SetSessionUseWebSearch(session.Id, !session.UseWebSearch);
            refreshPage();
        })
        {
            Name = session.UseWebSearch ? UiStrings.CmdDisableSessionWeb : UiStrings.CmdEnableSessionWeb,
            Icon = IconCatalog.WebSearch,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = session.UseWebSearch ? UiStrings.CmdDisableSessionWebToast : UiStrings.CmdEnableSessionWebToast,
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = session.UseWebSearch ? UiStrings.CmdDisableSessionWeb : UiStrings.CmdEnableSessionWeb,
            Subtitle = session.UseWebSearch
                ? UiStrings.CmdDisableSessionWebSub(WebSearchEngineMetadata.GetShortName(services.SettingsManager.GetSnapshot().WebSearchEngine))
                : UiStrings.CmdEnableSessionWebSub,
            RequestedShortcut = KeyboardShortcuts.ToggleWebSearch,
        });

        // Rename / Archive (F2)
        list.Add(new CommandContextItem(new RenameSessionPage(services, session.Id, refreshPage, initialTitle: session.Title, isTemporary: session.IsTemporary))
        {
            Title = session.IsTemporary ? UiStrings.CmdArchiveRename : UiStrings.CmdRenameSession,
            Subtitle = session.IsTemporary ? UiStrings.CmdArchiveRenameSub : UiStrings.CmdCurrentTitleSub(session.Title),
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
            Name = session.IsPinned ? UiStrings.CmdUnpinSession : UiStrings.CmdPinSession,
            Icon = session.IsPinned ? IconCatalog.Unpin : IconCatalog.Pin,
            Result = CommandResult.ShowToast(new ToastArgs
            {
                Message = session.IsPinned ? UiStrings.CmdUnpinnedToast : UiStrings.CmdPinnedToast,
                Result = CommandResult.KeepOpen(),
            }),
        })
        {
            Title = session.IsPinned ? UiStrings.CmdUnpinSession : UiStrings.CmdPinSession,
            RequestedShortcut = KeyboardShortcuts.TogglePin,
        });

        // Export to local .md file
        list.Add(new CommandContextItem(new ExportSessionCommand(services, session.Id, toClipboard: false))
        {
            Title = UiStrings.CmdExportMdFile,
            Subtitle = UiStrings.CmdExportSaveToSub(services.ExportService.ExportDirectory),
            Icon = IconCatalog.Export,
        });

        // Copy full conversation Markdown
        list.Add(new CommandContextItem(new ExportSessionCommand(services, session.Id, toClipboard: true))
        {
            Title = UiStrings.CmdCopyFullSessionMd,
            Subtitle = UiStrings.CmdCopyFullSessionMdSub,
            Icon = IconCatalog.Copy,
        });

        list.Add(new Separator());

        // Clear messages (keep session metadata) with Confirm
        list.Add(new CommandContextItem(CreateClearMessagesCommand(services, session, refreshPage))
        {
            Title = UiStrings.CmdClearMessagesTitle,
            Subtitle = UiStrings.CmdClearMessagesSub,
            Icon = IconCatalog.ClearMessages,
        });

        // Delete entire session with Confirm (Ctrl+Delete)
        list.Add(new CommandContextItem(CreateDeleteSessionCommand(services, session, onDeleted))
        {
            Title = UiStrings.CmdDeleteSessionTitle,
            Subtitle = UiStrings.CmdDeleteSessionSub,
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
            ? UiStrings.CmdClearRunningHint
            : string.Empty;

        return new AnonymousCommand(null)
        {
            Name = UiStrings.CmdClearMessagesName,
            Icon = IconCatalog.ClearMessages,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.CmdClearConfirmTitle(session.Title),
                Description = UiStrings.CmdClearConfirmDesc(session.TurnCount, session.Model, runningHint),
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    services.TaskManager.ClearSessionMessages(session.Id);
                    afterClear?.Invoke();
                })
                {
                    Name = UiStrings.CmdClearConfirmPrimary,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.CmdClearSuccessToast(session.Title),
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            }),
        };
    }

    public static ICommand CreateDeleteSessionCommand(AppServices services, ChatSession session, Action? afterDelete = null, bool goBackAfterDelete = true)
    {
        var runningHint = services.TaskManager.IsSessionRunning(session.Id)
            ? UiStrings.CmdDeleteRunningHint
            : string.Empty;

        return new AnonymousCommand(null)
        {
            Name = UiStrings.CmdDeleteSessionName,
            Icon = IconCatalog.Delete,
            Result = CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.CmdDeleteConfirmTitle(session.Title),
                Description = UiStrings.CmdDeleteConfirmDesc(session.TurnCount, runningHint),
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    services.TaskManager.DeleteSession(session.Id);
                    services.PageRegistry.Remove(session.Id);
                    afterDelete?.Invoke();
                })
                {
                    Name = UiStrings.CmdDeleteConfirmPrimary,
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.CmdDeleteSuccessToast(session.Title),
                        Result = goBackAfterDelete ? CommandResult.GoBack() : CommandResult.KeepOpen(),
                    }),
                },
            }),
        };
    }

    public static ICommand CreateDeleteAllSessionsCommand(AppServices services, Action? afterDelete = null) =>
        new DeleteAllSessionsCommand(services, afterDelete);

    private sealed partial class DeleteAllSessionsCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly Action? _afterDelete;

        public DeleteAllSessionsCommand(AppServices services, Action? afterDelete)
        {
            _services = services;
            _afterDelete = afterDelete;
            Name = UiStrings.CmdDeleteAllSessionsName;
            Icon = IconCatalog.Delete;
        }

        public override ICommandResult Invoke()
        {
            var totalSessions = _services.Repository.GetSessionCount();
            var runningTasks = _services.TaskManager.RunningTaskCount;

            if (totalSessions == 0 && runningTasks == 0)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.ClearAllNothingToast,
                    Result = CommandResult.KeepOpen(),
                });
            }

            var runningWarning = runningTasks > 0
                ? UiStrings.ClearAllRunningWarning(runningTasks)
                : string.Empty;

            return CommandResult.Confirm(new ConfirmationArgs
            {
                Title = UiStrings.CmdDeleteAllConfirmTitle(totalSessions),
                Description = UiStrings.ClearAllConfirmDesc(runningWarning),
                IsPrimaryCommandCritical = true,
                PrimaryCommand = new AnonymousCommand(() =>
                {
                    _services.TaskManager.DeleteAllSessions();
                    _services.PageRegistry.ClearAll();
                    _afterDelete?.Invoke();
                })
                {
                    Name = UiStrings.CmdDeleteAllConfirmPrimary(totalSessions),
                    Result = CommandResult.ShowToast(new ToastArgs
                    {
                        Message = UiStrings.CmdDeleteAllSuccessToast(totalSessions),
                        Result = CommandResult.KeepOpen(),
                    }),
                },
            });
        }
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
            Name = codeBlockOnly ? UiStrings.CmdCopyLastCode : UiStrings.CmdCopyFullReply;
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
                    Message = UiStrings.CmdNoReplyToCopy,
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
                        Message = UiStrings.CmdNoCodeBlockFound,
                        Result = CommandResult.KeepOpen(),
                    });
                }

                return CopyTextWithSettingsFeedback(
                    _services,
                    code,
                    UiStrings.CmdCopiedLastCodeToast(code.Length));
            }

            return CopyTextWithSettingsFeedback(
                _services,
                text,
                UiStrings.CmdCopiedFullReplyToast(text.Length));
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
            Name = toClipboard ? UiStrings.CmdExportCopyName : UiStrings.CmdExportFileName;
            Icon = toClipboard ? IconCatalog.Copy : IconCatalog.Export;
        }

        public override ICommandResult Invoke()
        {
            var session = _services.Repository.GetSession(_sessionId);
            if (session is null)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.CmdSessionMissingToast,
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
                    UiStrings.CmdExportCopiedToast(messages.Count));
            }

            try
            {
                var path = _services.ExportService.ExportToMarkdownFile(session, messages);
                ClipboardHelper.SetText(path);
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.CmdExportSavedToast(path),
                    Result = CommandResult.KeepOpen(),
                });
            }
            catch (Exception ex)
            {
                return CommandResult.ShowToast(new ToastArgs
                {
                    Message = UiStrings.CmdExportFailedToast(ex.Message),
                    Result = CommandResult.KeepOpen(),
                });
            }
        }
    }
}
