using System;
using System.Collections.Generic;
using System.Linq;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Localization;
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
        Name = UiStrings.CodePickerName;
        Title = UiStrings.CodePickerTitle(IconCatalog.FormatShortTitle(contextTitle, 16), _blocks.Count);
        Icon = IconCatalog.CodeBlock;
        PlaceholderText = UiStrings.CodePickerPlaceholder;
        ShowDetails = true;
        AccentColor = IconCatalog.StreamingColor;

        EmptyContent = new CommandItem(new AnonymousCommand(null)
        {
            Name = UiStrings.CommonBack,
            Result = CommandResult.GoBack(),
        })
        {
            Title = UiStrings.CodePickerEmptyTitle,
            Subtitle = UiStrings.CodePickerEmptySub,
            Icon = IconCatalog.CodeBlock,
        };
    }

    public override void UpdateSearchText(string oldSearch, string newSearch) => RaiseItemsChanged();

    public override IListItem[] GetItems()
    {
        _services.TaskManager.MarkSessionDismissed();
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
            var linesTag = new Tag(UiStrings.CommonLineCount(captured.LineCount));
            var fencedPreview = $"```{captured.Language}\n{captured.Code}\n```";

            items.Add(new ListItem(copyCmd)
            {
                Section = UiStrings.CodePickerSection(_blocks.Count),
                Title = $"#{captured.Index} · {displayLang}",
                Subtitle = string.IsNullOrWhiteSpace(captured.PreviewLine)
                    ? $"{UiStrings.CommonLineCount(captured.LineCount)} · {UiStrings.CommonCharCount(captured.Code.Length)}"
                    : captured.PreviewLine,
                Icon = IconCatalog.CodeBlock,
                Tags = [langTag, linesTag],
                Details = new Details
                {
                    Title = UiStrings.CodePickerDetailsTitle(captured.Index, displayLang),
                    Body = fencedPreview,
                    Size = ContentSize.Large,
                    Metadata =
                    [
                        new DetailsElement
                        {
                            Key = UiStrings.CodePickerInfoKey,
                            Data = new DetailsTags { Tags = [langTag, linesTag, new Tag(UiStrings.CommonCharCount(captured.Code.Length))] },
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
            Name = UiStrings.CodePickerCmdName(block.Index);
            Icon = IconCatalog.Copy;
        }

        public override ICommandResult Invoke() =>
            SessionCommandBuilder.CopyTextWithSettingsFeedback(
                _services,
                _block.Code,
                UiStrings.CodePickerCopiedToast(_block.Index, _block.Language, _block.LineCount));
    }
}
