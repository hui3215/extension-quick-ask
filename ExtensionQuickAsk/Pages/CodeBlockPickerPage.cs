using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Services;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Pages;

internal sealed partial class CodeBlockPickerPage : DynamicListPage
{
    private readonly AppServices _services;
    private readonly IReadOnlyList<ExtractedCodeBlock> _blocks;

    public CodeBlockPickerPage(AppServices services, string markdownSource, string contextTitle)
    {
        _services = services;
        _blocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(markdownSource);

        Id = $"quickask.codepicker.{Guid.NewGuid():N}";
        Name = "选择代码块复制";
        Title = $"代码块列表 · {IconCatalog.FormatShortTitle(contextTitle, 16)}（共 {_blocks.Count} 段）";
        Icon = IconCatalog.CodeBlock;
        PlaceholderText = "按语言或代码关键词筛选，回车复制并回到原窗口…";
        ShowDetails = true;
        AccentColor = IconCatalog.StreamingColor;

        EmptyContent = new CommandItem(new AnonymousCommand(null)
        {
            Name = "返回",
            Result = CommandResult.GoBack(),
        })
        {
            Title = "未找到匹配的代码块",
            Subtitle = "清空筛选条件或按 Esc 返回对话",
            Icon = IconCatalog.CodeBlock,
        };
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        var query = SearchText?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(query)
            ? _blocks
            : _blocks.Where(b =>
                b.Language.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                CodeSyntaxHighlighter.FormatLanguageLabel(b.Language).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                b.Code.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        var items = new List<IListItem>(filtered.Count);
        foreach (var block in filtered)
        {
            var captured = block;
            var displayLang = CodeSyntaxHighlighter.FormatLanguageLabel(captured.Language);
            var copyCmd = new CopyCodeBlockCommand(_services, captured);

            var langTag = new Tag(displayLang)
            {
                Foreground = IconCatalog.StreamingColor,
                Background = IconCatalog.StreamingBackground,
            };
            var linesTag = new Tag($"{captured.LineCount} 行");
            var fencedPreview = $"```{captured.Language}\n{captured.Code}\n```";

            items.Add(new ListItem(copyCmd)
            {
                Section = $"共 {_blocks.Count} 段代码（按 Enter 立即复制）",
                Title = $"#{captured.Index} · {displayLang}",
                Subtitle = string.IsNullOrWhiteSpace(captured.PreviewLine)
                    ? $"{captured.LineCount} 行 · {captured.Code.Length} 字符"
                    : captured.PreviewLine,
                Icon = IconCatalog.CodeBlock,
                Tags = [langTag, linesTag],
                Details = new Details
                {
                    Title = $"代码块 #{captured.Index} · {displayLang}",
                    Body = fencedPreview,
                    Size = ContentSize.Large,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = "代码信息",
                            Data = new DetailsTags { Tags = [langTag, linesTag, new Tag($"{captured.Code.Length} 字符")] },
                        },
                    ],
                },
            });
        }

        return [.. items];
    }

    private sealed partial class CopyCodeBlockCommand : InvokableCommand
    {
        private readonly AppServices _services;
        private readonly ExtractedCodeBlock _block;

        public CopyCodeBlockCommand(AppServices services, ExtractedCodeBlock block)
        {
            _services = services;
            _block = block;
            Name = $"复制代码块 #{block.Index}";
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() =>
            SessionCommandBuilder.CopyTextWithSettingsFeedback(
                _services,
                _block.Code,
                $"已复制代码块 #{_block.Index}（{_block.Language} · {_block.LineCount} 行）");
    }
}
