using System;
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
        Name = $"查看第 {turnIndex} 轮完整回答";
        Title = $"第 {turnIndex} 轮完整对话";
        Icon = IconCatalog.History;

        // Do not subscribe to MermaidRenderer in constructor: SessionHistoryPage constructs many
        // TurnDetailPage items upfront, so eager subscription would leak every loaded row.
    }

    public override IContent[] GetContent()
    {
        var session = _services.Repository.GetSession(_sessionId);
        var turn = _services.Repository.GetTurn(_sessionId, _turnIndex);
        if (session is null || turn is null)
        {
            Commands = [];
            Details = null;
            return [new MarkdownContent("该历史轮次已不存在。")];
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
        var hasReasoning = !string.IsNullOrWhiteSpace(turn.AssistantMessage?.ReasoningContent);
        var commands = new List<IContextItem>();

        if (!string.IsNullOrWhiteSpace(assistantText))
        {
            commands.Add(new CommandContextItem(new CopyTurnTextCommand(_services, assistantText, $"已复制第 {_turnIndex} 轮完整回复"))
            {
                Title = "复制本轮完整回复",
                Icon = IconCatalog.Copy,
                RequestedShortcut = KeyboardShortcuts.CopyFullReply,
            });

            var blocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(assistantText);
            if (blocks.Count > 0)
            {
                commands.Add(new CommandContextItem(new CopyTurnTextCommand(_services, blocks[^1].Code, $"已复制第 {_turnIndex} 轮代码块"))
                {
                    Title = "复制本轮最后一个代码块",
                    Icon = IconCatalog.CodeBlock,
                    RequestedShortcut = KeyboardShortcuts.CopyLastCodeBlock,
                });

                if (blocks.Count >= 2)
                {
                    commands.Add(new CommandContextItem(new CodeBlockPickerPage(_services, assistantText, $"第 {_turnIndex} 轮"))
                    {
                        Title = $"选择本轮代码块复制（共 {blocks.Count} 段）",
                        Icon = IconCatalog.CodeBlock,
                        RequestedShortcut = KeyboardShortcuts.PickCodeBlock,
                    });
                }
            }
        }

        if (_renderedImages.Count > 0)
        {
            commands.Add(new CommandContextItem(new ImageGalleryPickerPage(_services, _renderedImages, $"第 {_turnIndex} 轮"))
            {
                Title = $"查看与操作本轮图片（共 {_renderedImages.Count} 张）",
                Subtitle = "大图预览、系统看图器打开、复制图片到剪贴板或定位缓存目录",
                Icon = IconCatalog.AttachImage,
                RequestedShortcut = KeyboardShortcuts.PickImage,
            });
        }

        if (hasReasoning)
        {
            var label = _collapseReasoning ? "展开本轮思考过程" : "收起本轮思考过程";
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
            commands.Add(new CommandContextItem(new CopyTurnTextCommand(_services, userText, $"已复制第 {_turnIndex} 轮提问内容"))
            {
                Title = "复制本轮提问",
                Icon = IconCatalog.Copy,
            });
        }

        commands.Add(new CommandContextItem(_services.PageRegistry.GetOrCreate(_sessionId))
        {
            Title = "回到该会话最新对话",
            Icon = IconCatalog.Sessions,
        });

        Commands = [.. commands];

        var providerId = turn.AssistantMessage?.ProviderId ?? session.ProviderId;
        var model = turn.AssistantMessage?.Model ?? session.Model;
        var tags = new List<ITag>
        {
            new Tag($"第 {_turnIndex} 轮"),
            IconCatalog.CreateModelTag(providerId, model),
        };
        if (hasReasoning)
        {
            tags.Add(new Tag("含思考")
            {
                Icon = IconCatalog.ReasoningCapability,
                Foreground = IconCatalog.PinnedColor,
                Background = IconCatalog.PinnedBackground,
            });
        }

        Details = new Details
        {
            Title = session.Title,
            HeroImage = IconCatalog.GetModelIcon(providerId, model),
            Body = $"第 **{_turnIndex}** 轮历史问答精读。按 `Ctrl+Shift+C` 复制回复，`Ctrl+Shift+K` 复制代码块。",
            Size = ContentSize.Small,
            Metadata =
            [
                new DetailsElement
                {
                    Key = "轮次与模型",
                    Data = new DetailsTags { Tags = [.. tags] },
                },
                new DetailsElement
                {
                    Key = "时间",
                    Data = new DetailsLink { Text = MarkdownConversationFormatter.FormatAbsoluteTime(turn.CreatedAtUtc) },
                },
            ],
        };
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
        _contentItems = [.. RichContentBuilder.BuildMarkdownWithHighlightedCode(_services, markdown)];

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
            Name = "复制内容";
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() =>
            SessionCommandBuilder.CopyTextWithSettingsFeedback(_services, _text, _message);
    }
}
