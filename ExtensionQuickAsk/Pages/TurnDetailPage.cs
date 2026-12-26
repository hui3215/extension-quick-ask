using System;
using System.Collections.Generic;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class TurnDetailPage : ContentPage
{
    private readonly AppServices _services;
    private readonly string _sessionId;
    private readonly int _turnIndex;
    private IContent[] _contentItems = [];
    private IReadOnlyList<ExtractedMarkdownImage> _renderedImages = [];
    private bool _collapseReasoning;
    private bool _hasPendingMermaidRender;
    private bool _hasPendingRemoteImage;

    public TurnDetailPage(AppServices services, string sessionId, int turnIndex)
    {
        _services = services;
        _sessionId = sessionId;
        _turnIndex = turnIndex;

        Id = $"quickask.turn.{sessionId}.{turnIndex}";
        Name = UiStrings.TurnDetailName(turnIndex);
        Title = UiStrings.TurnDetailTitle(turnIndex);
        Icon = IconCatalog.History;

        // Do not subscribe to MermaidRenderer in constructor: SessionHistoryPage constructs many
        // TurnDetailPage items upfront, so eager subscription would leak every loaded row.
    }

    public override IContent[] GetContent()
    {
        _services.TaskManager.MarkSessionDismissed();
        var session = _services.Repository.GetSession(_sessionId);
        var turn = _services.Repository.GetTurn(_sessionId, _turnIndex);
        if (session is null || turn is null)
        {
            Commands = [];
            Details = null;
            return [new MarkdownContent(UiStrings.TurnDetailMissingMd)];
        }

        AccentColor = IconCatalog.GetProviderAccentColor(turn.AssistantMessage?.ProviderId ?? session.ProviderId);
        RefreshBody(registerWeakMermaidRefresh: true, raiseItemsChanged: false);
        BuildCommandsAndDetails(session, turn);
        return _contentItems;
    }

    private void BuildCommandsAndDetails(Core.Models.ChatSession session, Core.Models.ChatTurn turn)
    {
        var assistantText = turn.AssistantMessage?.Content ?? string.Empty;
        var userText = turn.UserMessage?.Content ?? string.Empty;
        var hasReasoning = !string.IsNullOrWhiteSpace(turn.AssistantMessage?.ReasoningContent) ||
                           !string.IsNullOrWhiteSpace(turn.AssistantMessage?.ExecutionTraceJson);
        var commands = new List<IContextItem>();

        if (!string.IsNullOrWhiteSpace(assistantText))
        {
            commands.Add(new CommandContextItem(new CopyTurnTextCommand(_services, assistantText, UiStrings.HistoryCopyTurnReplyToast(_turnIndex)))
            {
                Title = UiStrings.TurnDetailCopyFullReply,
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            var blocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(assistantText);
            if (blocks.Count > 0)
            {
                commands.Add(new CommandContextItem(new CopyTurnTextCommand(_services, blocks[^1].Code, UiStrings.HistoryCopyTurnCodeToast(_turnIndex)))
                {
                    Title = UiStrings.TurnDetailCopyLastCode,
                    Icon = IconCatalog.CodeBlock,
                    RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
                });

                if (blocks.Count >= 2)
                {
                    commands.Add(new CommandContextItem(new CodeBlockPickerPage(_services, assistantText, UiStrings.CommonTurnNumber(_turnIndex)))
                    {
                        Title = UiStrings.TurnDetailPickCode(blocks.Count),
                        Icon = IconCatalog.CodeBlock,
                        RequestedShortcut = KeyboardShortcuts.PickCodeBlock,
                    });
                }
            }
        }

        if (_renderedImages.Count > 0)
        {
            commands.Add(new CommandContextItem(new ImageGalleryPickerPage(_services, _renderedImages, UiStrings.CommonTurnNumber(_turnIndex)))
            {
                Title = UiStrings.TurnDetailPickImages(_renderedImages.Count),
                Subtitle = UiStrings.CmdPickImagesSub,
                Icon = IconCatalog.AttachImage,
                RequestedShortcut = KeyboardShortcuts.PickImage,
            });
        }

        if (hasReasoning)
        {
            var label = _collapseReasoning ? UiStrings.TurnDetailExpandReasoning : UiStrings.TurnDetailCollapseReasoning;
            commands.Add(new CommandContextItem(new AnonymousCommand(() =>
            {
                _collapseReasoning = !_collapseReasoning;
                var s = _services.Repository.GetSession(_sessionId);
                var t = _services.Repository.GetTurn(_sessionId, _turnIndex);
                if (s is not null && t is not null)
                {
                    RefreshBody(registerWeakMermaidRefresh: false);
                    BuildCommandsAndDetails(s, t);
                }
            })
            {
                Name = label,
                Icon = IconCatalog.ReasoningCapability,
                Result = CommandResult.KeepOpen(),
            })
            {
                Title = label,
                RequestedShortcut = KeyboardShortcuts.ToggleReasoning,
            });
        }

        if (!string.IsNullOrWhiteSpace(userText))
        {
            commands.Add(new CommandContextItem(new CopyTurnTextCommand(_services, userText, UiStrings.TurnDetailCopiedPromptToast(_turnIndex)))
            {
                Title = UiStrings.TurnDetailCopyPrompt,
                Icon = IconCatalog.Copy,
            });
        }

        commands.Add(new CommandContextItem(_services.PageRegistry.GetLazyOrExisting(_sessionId, session.Title, IconCatalog.Sessions))
        {
            Title = UiStrings.TurnDetailBackToLatest,
            Icon = IconCatalog.Sessions,
        });

        Commands = [.. commands];
        Details = null;
    }

    private void RefreshBody(bool registerWeakMermaidRefresh, bool raiseItemsChanged = true)
    {
        var session = _services.Repository.GetSession(_sessionId);
        var turn = _services.Repository.GetTurn(_sessionId, _turnIndex);
        if (session is null || turn is null)
        {
            return;
        }

        var global = _services.SettingsManager.GetSnapshot();
        var sawRendering = false;
        var sawRemoteLoading = false;
        var markdown = MarkdownConversationFormatter.FormatTurnDetail(
            session,
            turn,
            code =>
            {
                var entry = _services.MermaidRenderer.GetOrQueueRender(code, global);
                if (entry.State == MermaidRenderState.Rendering)
                {
                    sawRendering = true;
                }

                return entry;
            },
            collapseCompletedReasoning: _collapseReasoning,
            dataUriImageResolver: _services.DataUriImageCache.MaterializeDataUri,
            remoteImageResolver: req =>
            {
                var res = _services.RemoteImageCache.ResolveOrQueue(req);
                if (res.State is RemoteImageLoadState.Loading or RemoteImageLoadState.Failed)
                {
                    sawRemoteLoading = true;
                }

                return res;
            });

        var prevImagesSignature = RichContentBuilder.BuildImagesStateSignature(_renderedImages);
        _renderedImages = MarkdownImageProcessor.ExtractAllImages(
            markdown,
            turnIndex: _turnIndex,
            localPathMetadataLookup: _services.TryLookupRemoteImageMetadata);

        var turnMessages = new List<Core.Models.ChatMessage>(2);
        if (turn.UserMessage is not null)
        {
            turnMessages.Add(turn.UserMessage);
        }

        if (turn.AssistantMessage is not null)
        {
            turnMessages.Add(turn.AssistantMessage);
        }

        if (turnMessages.Count > 0)
        {
            var formatOpts = new ConversationFormatOptions(
                CollapseCompletedReasoning: _collapseReasoning,
                IncludeInlineHeader: false,
                IncludeInlineStreamingStatus: false,
                ShowMermaidSourceWhenRendered: false);
            var metaBanner = Core.Localization.CoreStrings.MdTurnDetailHeading(session.Title.Replace("*", "\\*", StringComparison.Ordinal).Replace("`", "\\`", StringComparison.Ordinal), turn.TurnIndex) +
                             Core.Localization.CoreStrings.MdTurnDetailTimePrefix +
                             MarkdownConversationFormatter.FormatAbsoluteTime(turn.CreatedAtUtc) +
                             "\n\n---\n\n";
            _contentItems =
            [
                .. RichContentBuilder.BuildStructuredMessages(
                    _services,
                    session,
                    turnMessages,
                    global,
                    formatOpts,
                    code => _services.MermaidRenderer.GetOrQueueRender(code, global),
                    _services.DataUriImageCache.MaterializeDataUri,
                    req => _services.RemoteImageCache.ResolveOrQueue(req),
                    cardPool: null,
                    reasoningExpandedOverrides: null,
                    onReasoningToggled: null,
                    prefixBannerMarkdown: metaBanner),
            ];
        }
        else
        {
            _contentItems = [.. RichContentBuilder.BuildMarkdownWithHighlightedCode(_services, markdown)];
        }

        var nextImagesSignature = RichContentBuilder.BuildImagesStateSignature(_renderedImages);
        if (raiseItemsChanged && !string.Equals(prevImagesSignature, nextImagesSignature, StringComparison.Ordinal))
        {
            BuildCommandsAndDetails(session, turn);
        }

        if (registerWeakMermaidRefresh && sawRendering && !_hasPendingMermaidRender)
        {
            _hasPendingMermaidRender = true;
            AttachWeakMermaidRefresh(_services.MermaidRenderer, new WeakReference<TurnDetailPage>(this));
        }
        else if (!sawRendering)
        {
            _hasPendingMermaidRender = false;
        }

        if (registerWeakMermaidRefresh && sawRemoteLoading && !_hasPendingRemoteImage)
        {
            _hasPendingRemoteImage = true;
            AttachWeakRemoteImageRefresh(_services.RemoteImageCache, new WeakReference<TurnDetailPage>(this));
        }
        else if (!sawRemoteLoading)
        {
            _hasPendingRemoteImage = false;
        }

        if (raiseItemsChanged)
        {
            RaiseItemsChanged(_contentItems.Length);
        }
    }

    private static void AttachWeakMermaidRefresh(MermaidDiagramRenderer renderer, WeakReference<TurnDetailPage> weakPage)
    {
        Action? handler = null;
        handler = () =>
        {
            if (!weakPage.TryGetTarget(out var page))
            {
                renderer.DiagramRendered -= handler;
                return;
            }

            page.RefreshBody(registerWeakMermaidRefresh: false);
            if (!page._hasPendingMermaidRender)
            {
                renderer.DiagramRendered -= handler;
            }
        };

        renderer.DiagramRendered += handler;
    }

    private static void AttachWeakRemoteImageRefresh(RemoteImageCacheService cache, WeakReference<TurnDetailPage> weakPage)
    {
        Action? handler = null;
        handler = () =>
        {
            if (!weakPage.TryGetTarget(out var page))
            {
                cache.ImageUpdated -= handler;
                return;
            }

            page.RefreshBody(registerWeakMermaidRefresh: false);
            if (!page._hasPendingRemoteImage)
            {
                cache.ImageUpdated -= handler;
            }
        };

        cache.ImageUpdated += handler;
    }

    private sealed partial class CopyTurnTextCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly string _text;
        private readonly string _message;

        public CopyTurnTextCommand(AppServices services, string text, string message)
        {
            _services = services;
            _text = text;
            _message = message;
            Name = UiStrings.CommonCopyContent;
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() =>
            SessionCommandBuilder.CopyTextWithSettingsFeedback(_services, _text, _message);
    }
}
