using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class QuickAskPage : ContentPage, IDisposable
{
    private readonly AppServices _services;
    private readonly MarkdownContent _markdownContent = new(string.Empty);
    private readonly Lock _lock = new();
    private readonly List<ChatAttachment> _pendingAttachments = [];
    private QuickAskCardForm _askForm;
    private InlineFollowUpForm _followUpForm;
    private IContent[] _contentItems;
    private string? _activeSessionId;
    private string _draftPrompt;
    private bool _singleLineEnterMode;
    private bool _attachClipboardDefault;
    private bool? _collapseReasoningOverride;
    private bool _isStreamingLayoutActive;
    private string _lastStaticMarkdown = string.Empty;
    private IReadOnlyList<ExtractedMarkdownImage> _lastRenderedImages = [];
    private SessionRunStatus _lastCmdStatus = (SessionRunStatus)(-1);
    private int _lastCmdTurns = -1;
    private bool _lastCmdHasReasoning;
    private bool _lastCmdReasoningCollapsed;
    private string _lastCmdImagesSignature = string.Empty;
    private SessionRunStatus _lastScrollTrackedStatus = (SessionRunStatus)(-1);
    private long _lastScrollTrackedMessageId = -1;
    private bool _disposed;

    public QuickAskPage(AppServices services, string? initialDraftPrompt = null)
    {
        _services = services;
        _draftPrompt = initialDraftPrompt?.Trim() ?? string.Empty;
        Id = "quickask.cmd.quick.form";
        Name = "多行 / 附件提问";
        Title = "多行与附件提问";
        Icon = IconCatalog.AttachFile;

        var global = _services.SettingsManager.GetSnapshot();
        AccentColor = IconCatalog.GetProviderAccentColor(global.DefaultProviderId);

        _askForm = CreateAskForm();
        _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
        _contentItems = [_markdownContent, _followUpForm];
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
        _services.MermaidRenderer.DiagramRendered += OnDiagramRendered;
        _services.RemoteImageCache.ImageUpdated += OnRemoteImageUpdated;
    }

    public override IContent[] GetContent()
    {
        IContent[] result;
        string? streamingSessionId = null;
        string? streamingTitle = null;
        RefreshOutcome outcome = default;

        lock (_lock)
        {
            if (_activeSessionId is null)
            {
                _services.TaskManager.MarkSessionDismissed();
                _askForm = CreateAskForm();
                Title = "多行与附件提问";
                Icon = IconCatalog.AttachFile;
                IsLoading = false;
                Details = BuildFormDetailsLocked();
                Commands = BuildFormModeCommands();
                return [_askForm];
            }

            _services.TaskManager.MarkSessionViewing(_activeSessionId);
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
            if (live is not null && live.Status is SessionRunStatus.Pending or SessionRunStatus.Streaming)
            {
                streamingSessionId = _activeSessionId;
                streamingTitle = Title;
            }

            result = _contentItems;
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true, dispatchScroll: false);
        if (streamingSessionId is not null)
        {
            _services.AutoScrollService.NotifyStreamStartedOrOpened(streamingSessionId, streamingTitle);
        }

        return result;
    }

    public void ResetToAskForm()
    {
        string? previousSessionId;
        lock (_lock)
        {
            previousSessionId = _activeSessionId;
            _activeSessionId = null;
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _collapseReasoningOverride = null;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdStatus = (SessionRunStatus)(-1);
            _lastCmdTurns = -1;
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _askForm = CreateAskForm();
            Title = "多行与附件提问";
            Icon = IconCatalog.AttachFile;
            IsLoading = false;
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        _services.AutoScrollService.ClearSession(previousSessionId);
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
            _services.RemoteImageCache.ImageUpdated -= OnRemoteImageUpdated;
        }
    }

    private QuickAskCardForm CreateAskForm()
    {
        var global = _services.SettingsManager.GetSnapshot();
        var cfg = _services.Repository.GetProviderConfig(global.DefaultProviderId);
        return new QuickAskCardForm(
            cfg,
            _draftPrompt,
            _singleLineEnterMode,
            _attachClipboardDefault,
            [.. _pendingAttachments],
            OnCardAction);
    }

    private Details BuildFormDetailsLocked()
    {
        var global = _services.SettingsManager.GetSnapshot();
        var cfg = _services.Repository.GetProviderConfig(global.DefaultProviderId);
        var clip = ClipboardInspectionService.InspectCachedMetadata();

        var tags = new List<ITag>
        {
            IconCatalog.CreateModelTag(cfg.ProviderId, cfg.DefaultModel, cfg),
            new Tag(_singleLineEnterMode ? "单行模式" : "多行模式"),
        };

        var body = clip.HasAny
            ? clip.FormatPreviewMarkdown(260)
            : "适合粘贴多行代码、日志或附加本地文档与图片进行提问。";

        return new Details
        {
            Title = $"{cfg.DisplayName} · {cfg.DefaultModel}",
            HeroImage = IconCatalog.GetModelIcon(cfg, cfg.DefaultModel),
            Body = body,
            Size = ContentSize.Small,
            Metadata =
            [
                new DetailsElement
                {
                    Key = "当前模式",
                    Data = new DetailsTags { Tags = [.. tags] },
                },
                new DetailsElement
                {
                    Key = "已选附件",
                    Data = new DetailsLink { Text = _pendingAttachments.Count > 0 ? $"{_pendingAttachments.Count} 个附件" : "无" },
                },
            ],
        };
    }

    private CommandResult OnCardAction(string action, string prompt, bool attachClipboard)
    {
        lock (_lock)
        {
            _draftPrompt = prompt;
            _attachClipboardDefault = attachClipboard;
        }

        return action switch
        {
            "pickImages" => PickAttachmentsAndRefresh(imagesOnly: true),
            "pickFiles" => PickAttachmentsAndRefresh(imagesOnly: false),
            "toggleMode" => ToggleInputModeAndKeepOpen(),
            "clearAttachments" => ClearAttachmentsWithToast(),
            _ => ExecuteAsk(prompt, attachClipboard),
        };
    }

    private CommandResult ExecuteAsk(string prompt, bool attachClipboard)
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
            foreach (var img in clip.GetAllImageAttachments())
            {
                attachments.Add(img);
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

        var session = _services.TaskManager.CreateQuickSessionAndSend(
            finalPrompt,
            attachments: attachments.Count > 0 ? attachments : null);

        string? pageTitle;
        RefreshOutcome outcome;
        lock (_lock)
        {
            _draftPrompt = string.Empty;
            _pendingAttachments.Clear();
            _activeSessionId = session.Id;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
            _contentItems = [_markdownContent, _followUpForm];
            _services.TaskManager.MarkSessionViewing(session.Id);
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            pageTitle = Title;
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true, dispatchScroll: false);
        try
        {
            RaiseItemsChanged();
        }
        catch (COMException)
        {
        }

        _services.AutoScrollService.NotifyStreamStartedOrOpened(session.Id, pageTitle);
        return CommandResult.KeepOpen();
    }

    private CommandResult PickAttachmentsAndRefresh(bool imagesOnly)
    {
        var result = NativeFilePicker.PickAttachmentsDetailed(imagesOnly);
        if (!result.HasAnyOutcome)
        {
            return CommandResult.KeepOpen();
        }

        if (result.Attachments.Count > 0)
        {
            lock (_lock)
            {
                foreach (var item in result.Attachments)
                {
                    _pendingAttachments.Add(item);
                }

                _askForm = CreateAskForm();
                Details = BuildFormDetailsLocked();
                Commands = BuildFormModeCommands();
            }

            RaiseItemsChanged();
        }

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = FormatPickToastMessage(result, imagesOnly),
            Result = CommandResult.KeepOpen(),
        });
    }

    private static string FormatPickToastMessage(AttachmentPickResult result, bool imagesOnly)
    {
        if (result.Attachments.Count > 0 && result.Errors.Count == 0)
        {
            return $"已添加 {result.Attachments.Count} 个{(imagesOnly ? "图片" : "附件")}：{string.Join("、", result.Attachments.Select(p => p.FileName))}";
        }

        if (result.Attachments.Count > 0)
        {
            return $"已添加 {result.Attachments.Count} 个附件，跳过 {result.Errors.Count} 个：{result.Errors[0]}";
        }

        return result.Errors.Count == 1
            ? result.Errors[0]
            : $"已跳过 {result.Errors.Count} 个受限文件：{result.Errors[0]}";
    }

    private void ClearAttachments()
    {
        lock (_lock)
        {
            _pendingAttachments.Clear();
            _askForm = CreateAskForm();
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        RaiseItemsChanged();
    }

    private CommandResult ClearAttachmentsWithToast()
    {
        ClearAttachments();
        return CommandResult.ShowToast(new ToastArgs
        {
            Message = "已清空已选附件（提问草稿已保留）",
            Result = CommandResult.KeepOpen(),
        });
    }

    private void ToggleInputMode()
    {
        lock (_lock)
        {
            _singleLineEnterMode = !_singleLineEnterMode;
            _askForm = CreateAskForm();
            Details = BuildFormDetailsLocked();
            Commands = BuildFormModeCommands();
        }

        RaiseItemsChanged();
    }

    private CommandResult ToggleInputModeAndKeepOpen()
    {
        ToggleInputMode();
        return CommandResult.KeepOpen();
    }

    private void ToggleReasoningExpanded()
    {
        RefreshOutcome outcome;
        lock (_lock)
        {
            var current = _collapseReasoningOverride ?? _services.SettingsManager.GetSnapshot().CollapseReasoningWhenDone;
            _collapseReasoningOverride = !current;
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
        }

        ApplyRefreshOutcome(outcome);
    }

    private void OnFollowUpSubmitted()
    {
        string? sessionId;
        string? pageTitle;
        RefreshOutcome outcome;
        lock (_lock)
        {
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            _followUpForm = new InlineFollowUpForm(_services, () => _activeSessionId, OnFollowUpSubmitted);
            _contentItems = [_markdownContent, _followUpForm];
            outcome = RefreshActiveSessionLocked(rebuildCommands: true);
            sessionId = _activeSessionId;
            pageTitle = Title;
        }

        ApplyRefreshOutcome(outcome, suppressItemsChanged: true, dispatchScroll: false);
        try
        {
            RaiseItemsChanged();
        }
        catch (COMException)
        {
        }

        _services.AutoScrollService.NotifyStreamStartedOrOpened(sessionId, pageTitle);
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        RefreshOutcome outcome = default;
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

            outcome = RefreshActiveSessionLocked(rebuildCommands: !info.IsContentDelta);
        }

        ApplyRefreshOutcome(outcome);
    }

    private void OnDiagramRendered()
    {
        RefreshOutcome outcome = default;
        lock (_lock)
        {
            if (!_disposed && _activeSessionId is not null)
            {
                outcome = RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }

        ApplyRefreshOutcome(outcome);
    }

    private void OnRemoteImageUpdated()
    {
        RefreshOutcome outcome = default;
        lock (_lock)
        {
            if (!_disposed && _activeSessionId is not null)
            {
                outcome = RefreshActiveSessionLocked(rebuildCommands: false);
            }
        }

        ApplyRefreshOutcome(outcome);
    }

    private void ApplyRefreshOutcome(RefreshOutcome outcome, bool suppressItemsChanged = false, bool dispatchScroll = true)
    {
        try
        {
            if (outcome.UpdateDetails)
            {
                Details = outcome.NextDetails;
            }

            if (outcome.UpdateCommands)
            {
                Commands = outcome.NextCommands ?? [];
            }

            if (!suppressItemsChanged && outcome.StructureChanged)
            {
                RaiseItemsChanged(outcome.ItemCount);
            }
        }
        catch (COMException)
        {
        }

        if (dispatchScroll)
        {
            _services.AutoScrollService.Dispatch(outcome.ScrollNotice);
        }
    }

    private RefreshOutcome RefreshActiveSessionLocked(bool rebuildCommands)
    {
        if (_activeSessionId is null)
        {
            return default;
        }

        var session = _services.Repository.GetSession(_activeSessionId);
        if (session is null)
        {
            var deletedId = _activeSessionId;
            _activeSessionId = null;
            _isStreamingLayoutActive = false;
            _lastStaticMarkdown = string.Empty;
            _lastRenderedImages = [];
            _lastCmdImagesSignature = string.Empty;
            _lastScrollTrackedStatus = (SessionRunStatus)(-1);
            _lastScrollTrackedMessageId = -1;
            Title = "多行与附件提问";
            IsLoading = false;
            return new RefreshOutcome(
                new StreamScrollNotice(StreamScrollEventKind.ClearSession, deletedId),
                StructureChanged: false,
                ItemCount: 0,
                UpdateDetails: true,
                NextDetails: BuildFormDetailsLocked(),
                UpdateCommands: true,
                NextCommands: BuildFormModeCommands());
        }

        var global = _services.SettingsManager.GetSnapshot();
        var live = _services.TaskManager.GetLiveSnapshot(_activeSessionId);
        var effectiveStatus = live?.Status ?? session.Status;
        var collapseReasoning = _collapseReasoningOverride ?? global.CollapseReasoningWhenDone;

        var recentMessages = _services.Repository.GetRecentMessagesForDisplay(_activeSessionId, global.MaxRenderedTurns);
        var contextMessages = _services.Repository.GetMessagesForContext(_activeSessionId, session.ContextBoundaryId, global.MaxContextTurns);
        var providerCfg = _services.Repository.GetProviderConfig(session.ProviderId);
        var modelCtxWindow = _services.ModelCatalog.ResolveModel(providerCfg, session.Model, global).ContextWindowTokens.Value;
        var stats = ContextWindowBuilder.ComputeStats(session, contextMessages, global, modelCtxWindow);
        var hasReasoning = !string.IsNullOrWhiteSpace(live?.CurrentReasoning) ||
                           recentMessages.Any(m => !string.IsNullOrWhiteSpace(m.ReasoningContent));

        Title = session.Title;
        Icon = IconCatalog.GetStatusOrModelIcon(effectiveStatus, session.ProviderId, session.Model);
        AccentColor = IconCatalog.GetPageAccentColor(effectiveStatus, session.ProviderId, session.Model);
        IsLoading = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;

        var formatOptions = new ConversationFormatOptions(
            CollapseCompletedReasoning: collapseReasoning,
            IncludeInlineHeader: false,
            IncludeInlineStreamingStatus: false,
            ShowMermaidSourceWhenRendered: false);

        var fullMarkdown = MarkdownConversationFormatter.FormatConversation(
            session,
            recentMessages,
            live,
            stats,
            global.MaxRenderedTurns,
            code => _services.MermaidRenderer.GetOrQueueRender(code, global),
            formatOptions,
            _services.DataUriImageCache.MaterializeDataUri,
            _services.RemoteImageCache.ResolveOrQueue);

        var structureChanged = UpdateRenderedContentLocked(
            fullMarkdown,
            isStreaming: effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming);

        var updateDetailsAndCommands = false;
        Details? nextDetails = null;
        IContextItem[]? nextCommands = null;
        var imagesSignature = RichContentBuilder.BuildImagesStateSignature(_lastRenderedImages);

        if (rebuildCommands ||
            _lastCmdStatus != effectiveStatus ||
            _lastCmdTurns != session.TurnCount ||
            _lastCmdHasReasoning != hasReasoning ||
            _lastCmdReasoningCollapsed != collapseReasoning ||
            !string.Equals(_lastCmdImagesSignature, imagesSignature, StringComparison.Ordinal))
        {
            _lastCmdStatus = effectiveStatus;
            _lastCmdTurns = session.TurnCount;
            _lastCmdHasReasoning = hasReasoning;
            _lastCmdReasoningCollapsed = collapseReasoning;
            _lastCmdImagesSignature = imagesSignature;

            var statusTag = IconCatalog.CreateStatusTag(effectiveStatus, live);
            var tags = new List<ITag>();
            if (statusTag is not null)
            {
                tags.Add(statusTag);
            }

            tags.Add(IconCatalog.CreateModelTag(session.ProviderId, session.Model));
            updateDetailsAndCommands = true;
            nextDetails = new Details
            {
                Title = session.Title,
                HeroImage = IconCatalog.GetModelIcon(session.ProviderId, session.Model),
                Body = $"上下文携带 **{stats.ActiveTurns}/{stats.MaxTurns} 轮**（约 ~{stats.EstimatedTokens} tokens）。",
                Size = ContentSize.Small,
                Metadata =
                [
                    new DetailsElement
                    {
                        Key = "状态与模型",
                        Data = new DetailsTags { Tags = [.. tags] },
                    },
                ],
            };

            var resetCommand = new AnonymousCommand(ResetToAskForm)
            {
                Name = "发起新的多行/附件提问",
                Icon = IconCatalog.QuickAsk,
                Result = CommandResult.KeepOpen(),
            };

            nextCommands = SessionCommandBuilder.BuildSessionCommands(
                _services,
                session,
                effectiveStatus,
                () =>
                {
                    RefreshOutcome res;
                    lock (_lock)
                    {
                        res = RefreshActiveSessionLocked(rebuildCommands: true);
                    }

                    ApplyRefreshOutcome(res);
                },
                onDeleted: ResetToAskForm,
                newQuickAskCommand: resetCommand,
                hasReasoningContent: hasReasoning,
                isReasoningCollapsed: collapseReasoning,
                onToggleReasoning: ToggleReasoningExpanded,
                renderedImages: _lastRenderedImages);
        }

        var isViewingThis = string.Equals(_services.TaskManager.CurrentlyViewingSessionId, _activeSessionId, StringComparison.Ordinal);
        var wasStreaming = _lastScrollTrackedStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var isNowStreaming = effectiveStatus is SessionRunStatus.Pending or SessionRunStatus.Streaming;
        var activeMessageId = live?.ActiveMessageId ?? -1;
        var scrollNotice = default(StreamScrollNotice);

        if (isViewingThis)
        {
            if (isNowStreaming)
            {
                var isNewTurnOrStream = !wasStreaming ||
                                        (activeMessageId > 0 && activeMessageId != _lastScrollTrackedMessageId);
                scrollNotice = new StreamScrollNotice(
                    isNewTurnOrStream ? StreamScrollEventKind.StartedOrOpened : StreamScrollEventKind.ContentUpdated,
                    session.Id,
                    session.Title);
            }
            else if (wasStreaming)
            {
                scrollNotice = new StreamScrollNotice(
                    StreamScrollEventKind.Completed,
                    session.Id,
                    session.Title,
                    LayoutRebuilt: structureChanged);
            }
        }

        _lastScrollTrackedStatus = effectiveStatus;
        _lastScrollTrackedMessageId = activeMessageId;
        return new RefreshOutcome(
            scrollNotice,
            structureChanged,
            _contentItems.Length,
            updateDetailsAndCommands,
            nextDetails,
            updateDetailsAndCommands,
            nextCommands);
    }

    private readonly record struct RefreshOutcome(
        StreamScrollNotice ScrollNotice,
        bool StructureChanged,
        int ItemCount,
        bool UpdateDetails,
        Details? NextDetails,
        bool UpdateCommands,
        IContextItem[]? NextCommands);

    private bool UpdateRenderedContentLocked(string fullMarkdown, bool isStreaming)
    {
        if (isStreaming)
        {
            _markdownContent.Body = fullMarkdown;
            if (!_isStreamingLayoutActive)
            {
                _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
                    fullMarkdown,
                    localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);
                _isStreamingLayoutActive = true;
                _lastStaticMarkdown = string.Empty;
                var alreadySimple = _contentItems.Length == 2 &&
                                    ReferenceEquals(_contentItems[0], _markdownContent) &&
                                    ReferenceEquals(_contentItems[1], _followUpForm);
                if (!alreadySimple)
                {
                    _contentItems = [_markdownContent, _followUpForm];
                    return true;
                }
            }

            return false;
        }

        if (!_isStreamingLayoutActive && string.Equals(_lastStaticMarkdown, fullMarkdown, StringComparison.Ordinal))
        {
            return false;
        }

        _lastStaticMarkdown = fullMarkdown;
        _lastRenderedImages = MarkdownImageProcessor.ExtractAllImages(
            fullMarkdown,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);
        var segments = MarkdownConversationFormatter.SplitIntoRichSegments(
            fullMarkdown,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);
        var hasRichCards = segments.Any(static s => s.Kind != MarkdownSegmentKind.Markdown || s.IsCodeBlock);

        if (!hasRichCards)
        {
            _markdownContent.Body = fullMarkdown;
            var alreadySimple = _contentItems.Length == 2 &&
                                ReferenceEquals(_contentItems[0], _markdownContent) &&
                                ReferenceEquals(_contentItems[1], _followUpForm);
            _isStreamingLayoutActive = false;
            if (alreadySimple)
            {
                return false;
            }

            _contentItems = [_markdownContent, _followUpForm];
            return true;
        }

        var builtItems = RichContentBuilder.BuildMarkdownWithHighlightedCode(_services, fullMarkdown);
        builtItems.Add(_followUpForm);
        _contentItems = [.. builtItems];
        _isStreamingLayoutActive = false;
        return true;
    }

    private IContextItem[] BuildFormModeCommands()
    {
        var list = new List<IContextItem>
        {
            new CommandContextItem(new DynamicResultCommand("上传文件", IconCatalog.AttachFile, () => PickAttachmentsAndRefresh(imagesOnly: false)))
            {
                Title = "上传文件",
                Subtitle = "附加本地代码、文档、CSV 或图片（建议点卡片内按钮以自动保留未提交草稿）",
                RequestedShortcut = KeyboardShortcuts.AttachFile,
            },
            new CommandContextItem(new DynamicResultCommand("选择图片", IconCatalog.AttachImage, () => PickAttachmentsAndRefresh(imagesOnly: true)))
            {
                Title = "选择图片",
                Subtitle = "附加多模态图片输入（建议点卡片内按钮以自动保留未提交草稿）",
                RequestedShortcut = KeyboardShortcuts.AttachImage,
            },
            new CommandContextItem(new SwitchModelPage(_services, sessionId: null, filterProviderId: null, onSwitched: () =>
            {
                lock (_lock)
                {
                    var global = _services.SettingsManager.GetSnapshot();
                    AccentColor = IconCatalog.GetProviderAccentColor(global.DefaultProviderId);
                    _askForm = CreateAskForm();
                    Details = BuildFormDetailsLocked();
                }

                RaiseItemsChanged();
            }))
            {
                Title = "切换默认模型",
                Icon = IconCatalog.SwitchModel,
                RequestedShortcut = KeyboardShortcuts.SwitchModel,
            },
            new CommandContextItem(new AnonymousCommand(ToggleInputMode)
            {
                Name = _singleLineEnterMode ? "切换为多行输入" : "切换为单行输入",
                Icon = IconCatalog.Edit,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = _singleLineEnterMode ? "切换为多行输入" : "切换为单行输入",
                Subtitle = "点击卡片内「切换模式」按钮可同时保留未提交草稿",
                RequestedShortcut = KeyboardShortcuts.ToggleMultilineForm,
            },
            new CommandContextItem(new ProviderConfigListPage(_services))
            {
                Title = "配置 AI 服务商与 API",
                Icon = IconCatalog.ProviderConfig,
                RequestedShortcut = KeyboardShortcuts.OpenProviderConfig,
            },
        };

        if (_pendingAttachments.Count > 0)
        {
            list.Add(new CommandContextItem(new AnonymousCommand(ClearAttachments)
            {
                Name = "清空附件",
                Icon = IconCatalog.Delete,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = $"清空已选附件 ({_pendingAttachments.Count})",
                Subtitle = "点击卡片内「清空附件」按钮可同时保留未提交草稿",
                IsCritical = true,
            });
        }

        return [.. list];
    }

    private sealed partial class DynamicResultCommand : InvokableCommand
    {
        private readonly Func<ICommandResult> _handler;

        public DynamicResultCommand(string name, IconInfo icon, Func<ICommandResult> handler)
        {
            Name = name;
            Icon = icon;
            _handler = handler;
        }

        public override ICommandResult Invoke() => _handler();
    }

    private sealed partial class QuickAskCardForm : FormContent
    {
        private readonly Func<string, string, bool, ICommandResult> _onAction;

        public QuickAskCardForm(
            ProviderConfig currentProvider,
            string draftPrompt,
            bool singleLineEnterMode,
            bool attachClipboardDefault,
            IReadOnlyList<ChatAttachment> attachments,
            Func<string, string, bool, ICommandResult> onAction)
        {
            _onAction = onAction;

            var clipboardInfo = ClipboardInspectionService.InspectCachedMetadata();
            var clipboardTitle = $"附带剪贴板（{clipboardInfo.FormatSummary()}）";
            var placeholder = singleLineEnterMode
                ? "输入问题…"
                : "输入多行问题或粘贴代码片段…";
            var modelCaption = $"{currentProvider.GetShortDisplayTag()} · {currentProvider.DefaultModel}";
            var attachmentBlockJson = BuildAttachmentsBlockJson(attachments);
            var toggleModeTitle = singleLineEnterMode ? "切换多行模式" : "切换单行模式";

            var actions = new List<string>(5)
            {
                """
                {
                    "type": "Action.Submit",
                    "title": "立即提问",
                    "style": "positive",
                    "data": { "action": "submit" }
                }
                """,
                """
                {
                    "type": "Action.Submit",
                    "title": "添加图片",
                    "data": { "action": "pickImages" }
                }
                """,
                """
                {
                    "type": "Action.Submit",
                    "title": "添加文件",
                    "data": { "action": "pickFiles" }
                }
                """,
                $$"""
                {
                    "type": "Action.Submit",
                    "title": "{{AdaptiveCardHelpers.EscapeJsonString(toggleModeTitle)}}",
                    "data": { "action": "toggleMode" }
                }
                """,
            };

            if (attachments.Count > 0)
            {
                actions.Add("""
                    {
                        "type": "Action.Submit",
                        "title": "清空附件",
                        "style": "destructive",
                        "data": { "action": "clearAttachments" }
                    }
                    """);
            }

            // Place Input.Text as the very first focusable control in the Adaptive Card.
            TemplateJson = $$"""
                {
                    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
                    "type": "AdaptiveCard",
                    "version": "1.6",
                    "body": [
                        {
                            "type": "Input.Text",
                            "id": "prompt",
                            "label": "{{AdaptiveCardHelpers.EscapeJsonString($"提问内容（{modelCaption}）")}}",
                            "placeholder": "{{AdaptiveCardHelpers.EscapeJsonString(placeholder)}}",
                            "value": "{{AdaptiveCardHelpers.EscapeJsonString(draftPrompt)}}",
                            "isMultiline": {{(singleLineEnterMode ? "false" : "true")}}
                        }{{attachmentBlockJson}},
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
                        {{string.Join(",\n", actions)}}
                    ]
                }
                """;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            JsonObject? inputObj = null;
            if (!string.IsNullOrWhiteSpace(inputs))
            {
                try
                {
                    inputObj = JsonNode.Parse(inputs)?.AsObject();
                }
                catch
                {
                }
            }

            var action = "submit";
            if (!string.IsNullOrWhiteSpace(data))
            {
                try
                {
                    var dataObj = JsonNode.Parse(data)?.AsObject();
                    var parsedAction = dataObj?["action"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(parsedAction))
                    {
                        action = parsedAction;
                    }
                }
                catch
                {
                }
            }

            if (string.Equals(action, "submit", StringComparison.Ordinal) &&
                inputObj?["action"]?.ToString() is { Length: > 0 } fallbackAction)
            {
                action = fallbackAction;
            }

            var prompt = inputObj?["prompt"]?.ToString() ?? string.Empty;
            var attachClipboard = string.Equals(inputObj?["attachClipboard"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
            return _onAction(action, prompt, attachClipboard);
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
                facts.Add($$"""{ "title": "{{kind}}", "value": "{{AdaptiveCardHelpers.EscapeJsonString($"{att.FileName} ({kb} KB)")}}" }""");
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
