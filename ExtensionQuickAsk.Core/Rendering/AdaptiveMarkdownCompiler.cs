using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Rendering.CodeBlocks;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using Markdig;
using Markdig.Extensions.CustomContainers;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Mathematics;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ExtensionQuickAsk.Core.Rendering;

public enum CompiledSegmentKind
{
    AdaptiveProseCard = 0,
    CodeBlock = 1,
    FallbackMarkdown = 2,
    MathBlock = 3,
    CodeGroup = 4,
}

public sealed record CompiledMarkdownSegment(
    CompiledSegmentKind Kind,
    string? TemplateJson = null,
    string? DataJson = null,
    string? RawContent = null,
    string? Language = null,
    int LineCount = 0,
    int ElementCount = 0,
    string? FallbackReason = null,
    IReadOnlyDictionary<string, string>? NestedCodeBlocks = null,
    string? FullInfoString = null,
    IReadOnlyList<CodeGroupTabItem>? CodeGroupTabs = null);

public sealed record ChatGptAdaptiveStyle(
    int MaxNestingDepth = 4,
    int MaxTableColumns = 8,
    int MaxElementsPerCard = 180,
    int MaxApproxCardBytes = 56_000,
    bool EnableInlineCitationPills = false,
    bool UseFluentNestedCodePalette = true)
{
    public static ChatGptAdaptiveStyle Default { get; } = new();

    public static readonly string[] BulletGlyphs = ["•", "◦", "▪", "‣"];
}

public sealed record AssistantHeaderInfo(
    string ModelLabel,
    string? BrandIconUri = null,
    string? MetricsText = null);

public sealed record AdaptiveCompileResult(
    IReadOnlyList<CompiledMarkdownSegment> Segments,
    int AdaptiveCardCount,
    int FallbackBlockCount,
    int TotalElements,
    IReadOnlyList<SafeLinkDiagnostic> LinkDiagnostics);

/// <summary>
/// Compiles Markdig AST blocks into ChatGPT-layout Adaptive Card 1.5 payloads (Spec §3.1, §3.2, §11.1 #5/#6, §11.2 #8/#10).
/// All user text is emitted inside <c>RichTextBlock</c>/<c>TextRun</c> bound via <c>${tN}</c> in <c>DataJson</c>
/// so Command Palette never double-parses Markdown or evaluates AdaptiveCards template expressions.
/// </summary>
public static class AdaptiveMarkdownCompiler
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseAutoLinks()
        .UseEmphasisExtras()
        .UseMathematics()
        .UseFootnotes()
        .UseCustomContainers()
        .Build();

    public static AdaptiveCompileResult Compile(
        string? markdown,
        ChatGptAdaptiveStyle? style = null,
        IReadOnlyList<CitationSource>? citationSources = null,
        AssistantHeaderInfo? leadingHeader = null)
    {
        var st = style ?? ChatGptAdaptiveStyle.Default;
        if (string.IsNullOrWhiteSpace(markdown))
        {
            if (leadingHeader is not null)
            {
                var headerSeg = BuildStandaloneAssistantHeaderCard(leadingHeader);
                return new AdaptiveCompileResult([headerSeg], 1, 0, headerSeg.ElementCount, []);
            }

            return new AdaptiveCompileResult([], 0, 0, 0, []);
        }

        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var document = Markdown.Parse(normalized, Pipeline);
        var segments = new List<CompiledMarkdownSegment>();
        var linkDiagnostics = new List<SafeLinkDiagnostic>();

        using var builder = new ProseCardBatchBuilder(st, citationSources, linkDiagnostics);
        var fallbackCount = 0;
        var adaptiveCount = 0;
        var totalElements = 0;

        if (leadingHeader is not null)
        {
            builder.AppendAssistantHeader(leadingHeader);
        }

        void FlushProseCard()
        {
            var flushed = builder.TryFlush();
            if (flushed is not null)
            {
                segments.Add(flushed);
                adaptiveCount++;
                totalElements += flushed.ElementCount;
            }
        }

        foreach (var block in document)
        {
            // Check MathBlock BEFORE FencedCodeBlock because Markdig's MathBlock inherits from FencedCodeBlock
            if (block is MathBlock mathBlock)
            {
                FlushProseCard();
                segments.Add(new CompiledMarkdownSegment(
                    CompiledSegmentKind.MathBlock,
                    RawContent: ExtractBlockLines(mathBlock),
                    FallbackReason: "math_block"));
                continue;
            }

            if (block is CustomContainer container && IsCodeGroupContainer(container))
            {
                var tabs = ExtractCodeGroupTabs(container);
                if (tabs.Count > 0)
                {
                    FlushProseCard();
                    segments.Add(new CompiledMarkdownSegment(
                        CompiledSegmentKind.CodeGroup,
                        RawContent: ExtractSourceSlice(normalized, container),
                        CodeGroupTabs: tabs));
                    continue;
                }
            }

            if (block is FencedCodeBlock fenced)
            {
                var fullInfo = CombineFenceInfo(fenced.Info, fenced.Arguments);
                var fenceInfo = VitePressCodeParser.ParseFenceInfo(fullInfo);
                var rawCode = ExtractBlockLines(fenced);
                if (string.Equals(fenceInfo.NormalizedLanguage, "mermaid", StringComparison.OrdinalIgnoreCase))
                {
                    FlushProseCard();
                    segments.Add(new CompiledMarkdownSegment(
                        CompiledSegmentKind.FallbackMarkdown,
                        RawContent: ExtractSourceSlice(normalized, block),
                        FallbackReason: "mermaid_block"));
                    continue;
                }

                FlushProseCard();
                var lineCount = string.IsNullOrEmpty(rawCode) ? 0 : rawCode.Count(static c => c == '\n') + 1;
                segments.Add(new CompiledMarkdownSegment(
                    CompiledSegmentKind.CodeBlock,
                    RawContent: rawCode,
                    Language: fenceInfo.NormalizedLanguage,
                    LineCount: lineCount,
                    FullInfoString: fullInfo));
                continue;
            }

            if (ContainsImageInline(block))
            {
                // Preserve image blocks (and their cmdpal query hints & ImageActionBars) on MarkdownContent
                FlushProseCard();
                var slice = SafeLinkPolicy.SanitizeMarkdownLinks(ExtractSourceSlice(normalized, block)).SanitizedMarkdown;
                segments.Add(new CompiledMarkdownSegment(
                    CompiledSegmentKind.FallbackMarkdown,
                    RawContent: slice,
                    FallbackReason: "contains_image"));
                continue;
            }

            if (ShouldFallbackTopLevelBlock(block, st, out var reason))
            {
                FlushProseCard();
                var slice = SafeLinkPolicy.SanitizeMarkdownLinks(ExtractSourceSlice(normalized, block)).SanitizedMarkdown;
                segments.Add(new CompiledMarkdownSegment(
                    CompiledSegmentKind.FallbackMarkdown,
                    RawContent: slice,
                    FallbackReason: reason));
                fallbackCount++;
                continue;
            }

            // Respect card size & element budgets (Spec §11.1 #5)
            if (builder.ShouldSplitBeforeNextBlock())
            {
                FlushProseCard();
            }

            if (!builder.TryAppendTopLevelBlock(block))
            {
                FlushProseCard();
                var slice = SafeLinkPolicy.SanitizeMarkdownLinks(ExtractSourceSlice(normalized, block)).SanitizedMarkdown;
                segments.Add(new CompiledMarkdownSegment(
                    CompiledSegmentKind.FallbackMarkdown,
                    RawContent: slice,
                    FallbackReason: "unsupported_block"));
                fallbackCount++;
            }
        }

        FlushProseCard();
        return new AdaptiveCompileResult(segments, adaptiveCount, fallbackCount, totalElements, linkDiagnostics);
    }

    public static CompiledMarkdownSegment BuildStandaloneAssistantHeaderCard(AssistantHeaderInfo header)
    {
        ArgumentNullException.ThrowIfNull(header);
        using var builder = new ProseCardBatchBuilder(ChatGptAdaptiveStyle.Default, citations: null, linkDiagnostics: []);
        builder.AppendAssistantHeader(header);
        return builder.TryFlush()!;
    }

    private static bool ShouldFallbackTopLevelBlock(Block block, ChatGptAdaptiveStyle style, out string reason)
    {
        if (block is Table table)
        {
            var colCount = GetTableColumnCount(table);
            if (colCount == 0 || colCount > style.MaxTableColumns)
            {
                reason = colCount > style.MaxTableColumns ? "table_exceeds_max_columns" : "empty_table";
                return true;
            }
        }

        if (ComputeNestingDepth(block) > style.MaxNestingDepth)
        {
            reason = "nesting_exceeds_max_depth";
            return true;
        }

        if (block is HtmlBlock or LinkReferenceDefinitionGroup)
        {
            reason = block is LinkReferenceDefinitionGroup ? "link_ref_group" : "raw_html_block";
            return true;
        }

        reason = string.Empty;
        return false;
    }

    private static int GetTableColumnCount(Table table)
    {
        var maxCols = table.ColumnDefinitions.Count;
        foreach (var child in table)
        {
            if (child is TableRow row && row.Count > maxCols)
            {
                maxCols = row.Count;
            }
        }

        // Markdig appends one trailing sentinel ColumnDefinition; prefer actual row cell count when available
        var maxRowCells = 0;
        foreach (var child in table)
        {
            if (child is TableRow row && row.Count > maxRowCells)
            {
                maxRowCells = row.Count;
            }
        }

        return maxRowCells > 0 ? maxRowCells : maxCols;
    }

    private static int ComputeNestingDepth(Block block, int current = 0)
    {
        if (block is not ContainerBlock container)
        {
            return current;
        }

        var nextLevel = block is ListBlock or QuoteBlock ? current + 1 : current;
        var deepest = nextLevel;
        foreach (var child in container)
        {
            var d = ComputeNestingDepth(child, nextLevel);
            if (d > deepest)
            {
                deepest = d;
            }
        }

        return deepest;
    }

    private static bool ContainsImageInline(Block block)
    {
        if (block is LeafBlock leaf && leaf.Inline is not null)
        {
            foreach (var inline in leaf.Inline.Descendants<LinkInline>())
            {
                if (inline.IsImage)
                {
                    return true;
                }
            }
        }

        if (block is ContainerBlock container)
        {
            foreach (var child in container)
            {
                if (ContainsImageInline(child))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string ExtractBlockLines(LeafBlock leaf)
    {
        var lines = leaf.Lines;
        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            sb.Append(lines.Lines[i].Slice.ToString());
        }

        return sb.ToString();
    }

    private static bool IsCodeGroupContainer(CustomContainer container)
    {
        var info = container.Info?.Trim() ?? string.Empty;
        var args = container.Arguments?.Trim() ?? string.Empty;
        return string.Equals(info, "code-group", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(args, "code-group", StringComparison.OrdinalIgnoreCase);
    }

    private static List<CodeGroupTabItem> ExtractCodeGroupTabs(CustomContainer container)
    {
        var tabs = new List<CodeGroupTabItem>();
        foreach (var child in container)
        {
            if (child is FencedCodeBlock fenced)
            {
                var fullInfo = CombineFenceInfo(fenced.Info, fenced.Arguments);
                var rawBody = ExtractBlockLines(fenced);
                tabs.Add(VitePressCodeParser.ParseCodeGroupTab(rawBody, fullInfo, tabs.Count));
            }
        }

        return tabs;
    }

    private static string CombineFenceInfo(string? info, string? arguments)
    {
        var a = info?.Trim() ?? string.Empty;
        var b = arguments?.Trim() ?? string.Empty;
        if (a.Length == 0)
        {
            return b;
        }

        if (b.Length == 0)
        {
            return a;
        }

        return $"{a} {b}";
    }

    private static string ExtractSourceSlice(string source, MarkdownObject obj)
    {
        var start = Math.Clamp(obj.Span.Start, 0, source.Length);
        var end = Math.Clamp(obj.Span.End + 1, start, source.Length);
        return source[start..end];
    }

    private sealed class ProseCardBatchBuilder : IDisposable
    {
        private readonly ChatGptAdaptiveStyle _style;
        private readonly IReadOnlyList<CitationSource>? _citations;
        private readonly List<SafeLinkDiagnostic> _linkDiagnostics;
        private readonly List<string> _dataValues = [];
        private readonly Dictionary<string, string> _nestedCodeBlocks = new(StringComparer.Ordinal);

        private ArrayBufferWriter<byte>? _templateBuffer;
        private Utf8JsonWriter? _writer;
        private int _elementCount;
        private int _approxDataChars;
        private int _nestedCodeCounter;
        private bool _hasContent;

        public ProseCardBatchBuilder(
            ChatGptAdaptiveStyle style,
            IReadOnlyList<CitationSource>? citations,
            List<SafeLinkDiagnostic> linkDiagnostics)
        {
            _style = style;
            _citations = citations;
            _linkDiagnostics = linkDiagnostics;
        }

        public bool ShouldSplitBeforeNextBlock() =>
            _hasContent &&
            (_elementCount >= _style.MaxElementsPerCard ||
             (_templateBuffer?.WrittenCount ?? 0) + _approxDataChars >= _style.MaxApproxCardBytes);

        public void AppendAssistantHeader(AssistantHeaderInfo header)
        {
            EnsureStarted();
            var tw = _writer!;
            var isFirst = !_hasContent;

            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", isFirst ? "none" : "medium");
            tw.WriteStartArray("columns");

            if (!string.IsNullOrWhiteSpace(header.BrandIconUri))
            {
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "auto");
                tw.WriteString("verticalContentAlignment", "center");
                tw.WriteStartArray("items");
                tw.WriteStartObject();
                tw.WriteString("type", "Image");
                tw.WriteString("url", header.BrandIconUri);
                tw.WriteString("width", "20px");
                tw.WriteString("height", "20px");
                tw.WriteString("altText", string.Empty);
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();
            }

            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            if (!string.IsNullOrWhiteSpace(header.BrandIconUri))
            {
                tw.WriteString("spacing", "small");
            }

            tw.WriteString("verticalContentAlignment", "center");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteString("spacing", "none");
            tw.WriteStartArray("inlines");
            WriteSimpleTextRun(tw, header.ModelLabel, new InlineStyleState(Bold: true, FontSize: "default"));
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            if (!string.IsNullOrWhiteSpace(header.MetricsText))
            {
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "auto");
                tw.WriteString("spacing", "small");
                tw.WriteString("verticalContentAlignment", "center");
                tw.WriteStartArray("items");
                tw.WriteStartObject();
                tw.WriteString("type", "RichTextBlock");
                tw.WriteString("horizontalAlignment", "right");
                tw.WriteString("spacing", "none");
                tw.WriteStartArray("inlines");
                WriteSimpleTextRun(
                    tw,
                    header.MetricsText!,
                    new InlineStyleState(Monospace: true, Subtle: true, FontSize: "small"));
                tw.WriteEndArray();
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();
            }

            tw.WriteEndArray();
            tw.WriteEndObject();

            _elementCount += 2 + (string.IsNullOrWhiteSpace(header.BrandIconUri) ? 0 : 1) + (string.IsNullOrWhiteSpace(header.MetricsText) ? 0 : 1);
            _hasContent = true;
        }

        public bool TryAppendTopLevelBlock(Block block)
        {
            EnsureStarted();
            var isFirstInCard = !_hasContent;
            var ok = TryWriteBlock(block, depth: 0, isFirstInContainer: isFirstInCard);
            if (ok)
            {
                _hasContent = true;
            }

            return ok;
        }

        public CompiledMarkdownSegment? TryFlush()
        {
            if (!_hasContent || _writer is null || _templateBuffer is null)
            {
                Reset();
                return null;
            }

            FluentCardBuilder.WriteCardEnd(_writer);
            _writer.Flush();
            var templateJson = Encoding.UTF8.GetString(_templateBuffer.WrittenSpan);

            var dataBuffer = new ArrayBufferWriter<byte>(Math.Max(256, _approxDataChars + (_dataValues.Count * 16)));
            using (var dw = new Utf8JsonWriter(dataBuffer, FluentCardBuilder.RelaxedWriterOptions))
            {
                dw.WriteStartObject();
                for (var i = 0; i < _dataValues.Count; i++)
                {
                    dw.WriteString(string.Create(CultureInfo.InvariantCulture, $"t{i}"), _dataValues[i]);
                }

                dw.WriteEndObject();
            }

            var dataJson = Encoding.UTF8.GetString(dataBuffer.WrittenSpan);
            var nestedCopy = _nestedCodeBlocks.Count > 0
                ? new Dictionary<string, string>(_nestedCodeBlocks, StringComparer.Ordinal)
                : null;
            var elements = _elementCount;

            Reset();

            return new CompiledMarkdownSegment(
                CompiledSegmentKind.AdaptiveProseCard,
                TemplateJson: templateJson,
                DataJson: dataJson,
                ElementCount: elements,
                NestedCodeBlocks: nestedCopy);
        }

        private void EnsureStarted()
        {
            if (_writer is not null)
            {
                return;
            }

            _templateBuffer = new ArrayBufferWriter<byte>(2048);
            _writer = new Utf8JsonWriter(_templateBuffer, FluentCardBuilder.RelaxedWriterOptions);
            FluentCardBuilder.WriteCardStart(_writer);
        }

        private void Reset()
        {
            _writer?.Dispose();
            _writer = null;
            _templateBuffer = null;
            _dataValues.Clear();
            _nestedCodeBlocks.Clear();
            _elementCount = 0;
            _approxDataChars = 0;
            _hasContent = false;
        }

        public void Dispose() => Reset();

        private string AddDataBinding(string value)
        {
            var idx = _dataValues.Count;
            _dataValues.Add(value);
            _approxDataChars += value.Length + 12;
            return string.Create(CultureInfo.InvariantCulture, $"${{t{idx}}}");
        }

        private bool TryWriteBlock(Block block, int depth, bool isFirstInContainer)
        {
            var tw = _writer!;
            switch (block)
            {
                case HeadingBlock heading:
                    WriteHeadingBlock(tw, heading, isFirstInContainer);
                    return true;

                case ParagraphBlock paragraph:
                    WriteParagraphBlock(tw, paragraph, isFirstInContainer);
                    return true;

                case ThematicBreakBlock:
                    WriteThematicBreak(tw);
                    return true;

                case ListBlock list:
                    WriteListBlock(tw, list, depth, isFirstInContainer);
                    return true;

                case QuoteBlock quote:
                    WriteQuoteBlock(tw, quote, depth, isFirstInContainer);
                    return true;

                case Table table:
                    WriteChatGptHorizontalTable(tw, table, isFirstInContainer);
                    return true;

                case FencedCodeBlock nestedFenced:
                    WriteNestedCodeBlock(tw, ExtractBlockLines(nestedFenced), CombineFenceInfo(nestedFenced.Info, nestedFenced.Arguments), isFirstInContainer);
                    return true;

                case CodeBlock nestedIndented:
                    WriteNestedCodeBlock(tw, ExtractBlockLines(nestedIndented), null, isFirstInContainer);
                    return true;

                default:
                    return false;
            }
        }

        private void WriteHeadingBlock(Utf8JsonWriter tw, HeadingBlock heading, bool isFirst)
        {
            var size = heading.Level switch
            {
                1 => "extraLarge",
                2 => "large",
                3 => "medium",
                _ => "default",
            };
            var spacing = isFirst ? "none" : (heading.Level <= 2 ? "medium" : "small");

            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteString("spacing", spacing);
            tw.WriteStartArray("inlines");
            WriteInlines(tw, heading.Inline, new InlineStyleState(Bold: true, FontSize: size));
            tw.WriteEndArray();
            tw.WriteEndObject();
            _elementCount++;
        }

        private void WriteParagraphBlock(Utf8JsonWriter tw, ParagraphBlock paragraph, bool isFirst)
        {
            if (paragraph.Inline is null)
            {
                return;
            }

            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteString("spacing", isFirst ? "none" : "small");
            tw.WriteStartArray("inlines");
            WriteInlines(tw, paragraph.Inline, InlineStyleState.Default);
            tw.WriteEndArray();
            tw.WriteEndObject();
            _elementCount++;
        }

        private void WriteThematicBreak(Utf8JsonWriter tw)
        {
            // Adaptive Cards WinUI drops separator on empty items[] Containers; give a subtle 1-space RichTextBlock
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteBoolean("separator", true);
            tw.WriteString("spacing", "medium");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", " ");
            tw.WriteString("size", "small");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            _elementCount++;
        }

        private void WriteListBlock(Utf8JsonWriter tw, ListBlock list, int depth, bool isFirst)
        {
            var startNum = 1;
            if (list.IsOrdered && !string.IsNullOrWhiteSpace(list.OrderedStart) &&
                int.TryParse(list.OrderedStart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedStart))
            {
                startNum = parsedStart;
            }

            var itemIndex = 0;
            foreach (var child in list)
            {
                if (child is not ListItemBlock item)
                {
                    continue;
                }

                var isTask = TryDetectTaskListPrefix(item, out var isChecked);
                string marker;
                if (isTask)
                {
                    marker = isChecked ? "☑" : "☐";
                }
                else if (list.IsOrdered)
                {
                    marker = string.Create(CultureInfo.InvariantCulture, $"{startNum + itemIndex}.");
                }
                else
                {
                    var bulletIdx = Math.Min(depth, ChatGptAdaptiveStyle.BulletGlyphs.Length - 1);
                    marker = ChatGptAdaptiveStyle.BulletGlyphs[bulletIdx];
                }

                tw.WriteStartObject();
                tw.WriteString("type", "ColumnSet");
                tw.WriteString("spacing", itemIndex == 0 && isFirst ? "none" : (itemIndex == 0 ? "medium" : "small"));
                tw.WriteStartArray("columns");

                // Left column: fixed/auto hanging bullet or number
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", list.IsOrdered ? "28px" : "18px");
                tw.WriteStartArray("items");
                tw.WriteStartObject();
                tw.WriteString("type", "RichTextBlock");
                if (list.IsOrdered)
                {
                    tw.WriteString("horizontalAlignment", "right");
                }

                tw.WriteStartArray("inlines");
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", AddDataBinding(marker));
                tw.WriteBoolean("isSubtle", !isTask || !isChecked);
                if (isTask && isChecked)
                {
                    tw.WriteString("color", "accent");
                }

                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();
                tw.WriteEndArray();
                tw.WriteEndObject();

                // Right column: stretch content (supports recursive nested lists, paragraphs, quotes, code blocks)
                tw.WriteStartObject();
                tw.WriteString("type", "Column");
                tw.WriteString("width", "stretch");
                tw.WriteStartArray("items");

                var firstChild = true;
                foreach (var innerBlock in item)
                {
                    TryWriteBlock(innerBlock, depth + 1, isFirstInContainer: firstChild);
                    firstChild = false;
                }

                tw.WriteEndArray();
                tw.WriteEndObject();

                tw.WriteEndArray(); // columns
                tw.WriteEndObject(); // ColumnSet
                _elementCount += 3;
                itemIndex++;
            }
        }

        private void WriteQuoteBlock(Utf8JsonWriter tw, QuoteBlock quote, int depth, bool isFirst)
        {
            tw.WriteStartObject();
            tw.WriteString("type", "ColumnSet");
            tw.WriteString("spacing", isFirst ? "none" : "medium");
            tw.WriteStartArray("columns");

            // Left 4px vertical accent bar simulating ChatGPT/Fluent blockquote border
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "4px");
            tw.WriteString("style", "accent");
            tw.WriteStartArray("items");
            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteStartArray("inlines");
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", " ");
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();
            tw.WriteEndArray();
            tw.WriteEndObject();

            // Right content column
            tw.WriteStartObject();
            tw.WriteString("type", "Column");
            tw.WriteString("width", "stretch");
            tw.WriteStartArray("items");

            var firstChild = true;
            foreach (var inner in quote)
            {
                TryWriteBlock(inner, depth + 1, isFirstInContainer: firstChild);
                firstChild = false;
            }

            tw.WriteEndArray();
            tw.WriteEndObject();

            tw.WriteEndArray(); // columns
            tw.WriteEndObject(); // ColumnSet
            _elementCount += 3;
        }

        private void WriteChatGptHorizontalTable(Utf8JsonWriter tw, Table table, bool isFirst)
        {
            var rows = new List<TableRow>();
            var colCount = 0;
            foreach (var child in table)
            {
                if (child is TableRow r)
                {
                    rows.Add(r);
                    if (r.Count > colCount)
                    {
                        colCount = r.Count;
                    }
                }
            }

            if (rows.Count == 0 || colCount == 0)
            {
                return;
            }

            // Compute proportional column weights from observed text lengths (clamped to [1, 4])
            var maxLens = new int[colCount];
            foreach (var row in rows)
            {
                for (var c = 0; c < Math.Min(row.Count, colCount); c++)
                {
                    var len = EstimatePlainLength(row[c]);
                    if (len > maxLens[c])
                    {
                        maxLens[c] = len;
                    }
                }
            }

            var minLen = Math.Max(4, maxLens.Min());
            var weights = new string[colCount];
            for (var c = 0; c < colCount; c++)
            {
                var ratio = Math.Clamp((int)Math.Round((double)Math.Max(4, maxLens[c]) / minLen), 1, 4);
                weights[c] = ratio.ToString(CultureInfo.InvariantCulture);
            }

            FluentCardBuilder.WriteFluentContainerStart(
                tw,
                style: "default",
                roundedCorners: true,
                showBorder: true,
                spacing: isFirst ? "none" : "medium");

            for (var rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                var row = rows[rIdx];
                tw.WriteStartObject();
                tw.WriteString("type", "ColumnSet");
                if (rIdx > 0)
                {
                    tw.WriteBoolean("separator", true);
                }

                tw.WriteString("spacing", rIdx == 0 ? "none" : "small");
                tw.WriteStartArray("columns");

                for (var c = 0; c < colCount; c++)
                {
                    tw.WriteStartObject();
                    tw.WriteString("type", "Column");
                    tw.WriteString("width", weights[c]);
                    tw.WriteStartArray("items");

                    var align = c < table.ColumnDefinitions.Count
                        ? table.ColumnDefinitions[c].Alignment
                        : TableColumnAlign.Left;
                    var horizAlign = align switch
                    {
                        TableColumnAlign.Center => "center",
                        TableColumnAlign.Right => "right",
                        _ => "left",
                    };

                    tw.WriteStartObject();
                    tw.WriteString("type", "RichTextBlock");
                    if (horizAlign != "left")
                    {
                        tw.WriteString("horizontalAlignment", horizAlign);
                    }

                    tw.WriteStartArray("inlines");
                    if (c < row.Count && row[c] is TableCell cell)
                    {
                        var wroteAny = false;
                        foreach (var cellBlock in cell)
                        {
                            if (cellBlock is ParagraphBlock p && p.Inline is not null)
                            {
                                if (wroteAny)
                                {
                                    WriteSimpleTextRun(tw, "\n", InlineStyleState.Default);
                                }

                                WriteInlines(tw, p.Inline, new InlineStyleState(Bold: row.IsHeader));
                                wroteAny = true;
                            }
                        }

                        if (!wroteAny)
                        {
                            WriteSimpleTextRun(tw, " ", InlineStyleState.Default);
                        }
                    }
                    else
                    {
                        WriteSimpleTextRun(tw, " ", InlineStyleState.Default);
                    }

                    tw.WriteEndArray();
                    tw.WriteEndObject();
                    tw.WriteEndArray();
                    tw.WriteEndObject();
                    _elementCount++;
                }

                tw.WriteEndArray(); // columns
                tw.WriteEndObject(); // ColumnSet
                _elementCount++;
            }

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            _elementCount++;
        }

        private void WriteNestedCodeBlock(Utf8JsonWriter tw, string rawCode, string? fullInfo, bool isFirst)
        {
            var parsed = VitePressCodeParser.ParseCodeDocument(rawCode, fullInfo);
            var blockId = string.Create(CultureInfo.InvariantCulture, $"b{++_nestedCodeCounter}");
            _nestedCodeBlocks[blockId] = parsed.CleanCode;

            var highlighted = CodeSyntaxHighlighter.Highlight(parsed.CleanCode, parsed.Fence.NormalizedLanguage);
            var lineCount = parsed.LineCount;
            var langCaption = !string.IsNullOrWhiteSpace(parsed.Fence.Title)
                ? parsed.Fence.Title!
                : CoreStrings.CodeBlockLanguageOnly(highlighted.LanguageLabel, highlighted.IsAutoDetected);
            var linesCaption = CoreStrings.CodeBlockLineCountSuffix(lineCount);

            FluentCardBuilder.WriteFluentContainerStart(
                tw,
                style: "emphasis",
                roundedCorners: true,
                showBorder: true,
                spacing: isFirst ? "none" : "small");

            var extraData = new Dictionary<string, string>(StringComparer.Ordinal) { ["block"] = blockId };
            FluentCardBuilder.WriteFluentCaptionHeader(
                tw,
                primaryExpr: AddDataBinding(langCaption),
                secondaryExpr: AddDataBinding(linesCaption),
                writeActions: w => FluentCardBuilder.WriteSubmitAction(
                    w,
                    title: CoreStrings.CodeBlockCopyButton,
                    actionName: "copy_nested",
                    tooltip: CoreStrings.CodeBlockCopyTooltip,
                    extraData: extraData));

            tw.WriteStartObject();
            tw.WriteString("type", "RichTextBlock");
            tw.WriteBoolean("separator", true);
            tw.WriteString("spacing", "small");
            tw.WriteStartArray("inlines");

            foreach (var tok in highlighted.Tokens)
            {
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", AddDataBinding(tok.Text));
                tw.WriteString("fontType", "monospace");
                tw.WriteString("size", "default");
                WriteNestedTokenStyle(tw, tok.Kind);
                tw.WriteEndObject();
            }

            tw.WriteEndArray();
            tw.WriteEndObject();

            FluentCardBuilder.WriteFluentContainerEnd(tw);
            _elementCount += 4;
        }

        private static void WriteNestedTokenStyle(Utf8JsonWriter tw, CodeTokenKind kind)
        {
            switch (kind)
            {
                case CodeTokenKind.Keyword:
                    tw.WriteString("color", "accent");
                    break;
                case CodeTokenKind.BuiltIn:
                case CodeTokenKind.TypeName:
                    tw.WriteString("color", "accent");
                    tw.WriteBoolean("isSubtle", true);
                    break;
                case CodeTokenKind.StringLiteral:
                    tw.WriteString("color", "warning");
                    break;
                case CodeTokenKind.EscapeSequence:
                    tw.WriteString("color", "warning");
                    tw.WriteBoolean("isSubtle", true);
                    break;
                case CodeTokenKind.Number:
                    tw.WriteString("color", "good");
                    break;
                case CodeTokenKind.Attribute:
                    tw.WriteString("color", "attention");
                    break;
                case CodeTokenKind.Subst:
                    tw.WriteString("color", "attention");
                    tw.WriteBoolean("isSubtle", true);
                    break;
                case CodeTokenKind.Comment:
                    tw.WriteString("color", "good");
                    tw.WriteBoolean("isSubtle", true);
                    tw.WriteBoolean("italic", true);
                    break;
                case CodeTokenKind.DocTag:
                    tw.WriteString("color", "good");
                    tw.WriteBoolean("italic", true);
                    break;
                case CodeTokenKind.Addition:
                    tw.WriteString("color", "good");
                    tw.WriteString("weight", "bolder");
                    break;
                case CodeTokenKind.Deletion:
                    tw.WriteString("color", "attention");
                    tw.WriteString("weight", "bolder");
                    break;
            }
        }

        private void WriteInlines(Utf8JsonWriter tw, ContainerInline? container, InlineStyleState state)
        {
            if (container is null)
            {
                return;
            }

            var skipLeadingSpaceAfterTask = false;
            for (var current = container.FirstChild; current is not null; current = current.NextSibling)
            {
                switch (current)
                {
                    case TaskList:
                        // Already rendered in the left hanging column of ListBlock; trim immediate following space
                        skipLeadingSpaceAfterTask = true;
                        break;

                    case LiteralInline literal:
                        // Coalesce adjacent LiteralInline siblings (Markdig splits potential delimiter
                        // characters like '[' or escaped '\*' into separate LiteralInline nodes).
                        var coalesced = literal.Content.ToString();
                        while (current.NextSibling is LiteralInline nextLit)
                        {
                            coalesced += nextLit.Content.ToString();
                            current = nextLit;
                        }

                        if (skipLeadingSpaceAfterTask)
                        {
                            coalesced = coalesced.TrimStart(' ');
                            skipLeadingSpaceAfterTask = false;
                        }

                        if (_style.EnableInlineCitationPills && _citations is { Count: > 0 })
                        {
                            WriteLiteralWithCitations(tw, coalesced, state);
                        }
                        else
                        {
                            WriteSimpleTextRun(tw, coalesced, state);
                        }

                        break;

                    case CodeInline codeInline:
                        // Do NOT emit TextRun.highlight=true: Command Palette's HostConfig omits highlightColors,
                        // which falls back to AdaptiveCards' unreadable fluorescent yellow (#FFFFFF00).
                        WriteSimpleTextRun(tw, codeInline.Content, state with { Monospace = true, Color = "good" });
                        break;

                    case LineBreakInline lb:
                        WriteSimpleTextRun(tw, lb.IsHard ? "\n" : " ", state);
                        break;

                    case EmphasisInline emphasis:
                        var nextState = state;
                        if (emphasis.DelimiterChar == '~' && emphasis.DelimiterCount == 2)
                        {
                            nextState = nextState with { Strikethrough = true };
                        }
                        else if (emphasis.DelimiterCount >= 2)
                        {
                            nextState = nextState with { Bold = true };
                        }
                        else
                        {
                            nextState = nextState with { Italic = true };
                        }

                        WriteInlines(tw, emphasis, nextState);
                        break;

                    case LinkInline link:
                        WriteLinkInline(tw, link, state);
                        break;

                    case AutolinkInline autolink:
                        WriteValidatedLinkRun(tw, autolink.Url, autolink.Url, state);
                        break;

                    case MathInline mathInline:
                        var rawMath = mathInline.Content.ToString();
                        if (MarkdownNormalizer.TryConvertLatexToUnicode(rawMath, out var unicode))
                        {
                            WriteSimpleTextRun(tw, unicode, state);
                        }
                        else
                        {
                            WriteSimpleTextRun(tw, rawMath, state with { Monospace = true, Color = "good" });
                        }

                        break;

                    case HtmlInline htmlInline:
                        var tag = htmlInline.Tag;
                        if (tag.Equals("<br>", StringComparison.OrdinalIgnoreCase) ||
                            tag.Equals("<br/>", StringComparison.OrdinalIgnoreCase) ||
                            tag.Equals("<br />", StringComparison.OrdinalIgnoreCase))
                        {
                            WriteSimpleTextRun(tw, "\n", state);
                        }

                        break;

                    case FootnoteLink footnoteLink:
                        var fnIndex = footnoteLink.Index;
                        if (_style.EnableInlineCitationPills && _citations is { Count: > 0 } &&
                            fnIndex >= 1 && fnIndex <= _citations.Count)
                        {
                            WriteCitationPillRun(tw, _citations[fnIndex - 1]);
                        }
                        else
                        {
                            WriteSimpleTextRun(tw, string.Create(CultureInfo.InvariantCulture, $"[^{fnIndex}]"), state with { Subtle = true });
                        }

                        break;

                    case ContainerInline nested:
                        WriteInlines(tw, nested, state);
                        break;
                }
            }
        }

        private void WriteLiteralWithCitations(Utf8JsonWriter tw, string text, InlineStyleState state)
        {
            var parts = CitationSourceExtractor.SplitInlineCitations(text, _citations);
            foreach (var (literalText, citation) in parts)
            {
                if (!string.IsNullOrEmpty(literalText))
                {
                    WriteSimpleTextRun(tw, literalText, state);
                }
                else if (citation is not null)
                {
                    WriteCitationPillRun(tw, citation);
                }
            }
        }

        private void WriteCitationPillRun(Utf8JsonWriter tw, CitationSource citation)
        {
            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", AddDataBinding($"[{citation.Host}]"));
            tw.WriteString("size", "small");
            tw.WriteStartObject("selectAction");
            tw.WriteString("type", "Action.OpenUrl");
            tw.WriteString("title", $"{citation.Title} ({citation.Url})");
            tw.WriteString("url", citation.Url);
            tw.WriteEndObject();
            tw.WriteEndObject();
        }

        private void WriteLinkInline(Utf8JsonWriter tw, LinkInline link, InlineStyleState state)
        {
            var labelText = CollectPlainInlineText(link);
            if (string.IsNullOrEmpty(labelText))
            {
                labelText = link.Url ?? string.Empty;
            }

            WriteValidatedLinkRun(tw, labelText, link.Url ?? string.Empty, state);

            // Spec 12.4: if link URL matches a citation source, append inline domain pill
            if (_style.EnableInlineCitationPills && _citations is { Count: > 0 })
            {
                var matched = CitationSourceExtractor.FindByUrl(_citations, link.Url);
                if (matched is not null)
                {
                    WriteSimpleTextRun(tw, " ", state);
                    WriteCitationPillRun(tw, matched);
                }
            }
        }

        private void WriteValidatedLinkRun(Utf8JsonWriter tw, string label, string rawUrl, InlineStyleState state)
        {
            var validation = SafeLinkPolicy.ValidateLink(rawUrl);
            if (validation.Decision != SafeLinkDecision.Allowed)
            {
                _linkDiagnostics.Add(new SafeLinkDiagnostic(rawUrl, validation.Decision, validation.NormalizedUrl, validation.BlockReason));
            }

            if (validation.IsAllowed && !string.IsNullOrWhiteSpace(validation.NormalizedUrl))
            {
                tw.WriteStartObject();
                tw.WriteString("type", "TextRun");
                tw.WriteString("text", AddDataBinding(label));
                tw.WriteString("color", "accent");
                tw.WriteBoolean("underline", true);
                ApplyCommonRunStyle(tw, state with { Color = null });
                tw.WriteStartObject("selectAction");
                tw.WriteString("type", "Action.OpenUrl");
                tw.WriteString("title", label);
                tw.WriteString("url", validation.NormalizedUrl);
                tw.WriteEndObject();
                tw.WriteEndObject();
            }
            else
            {
                // Spec 12.2: rejected link renders as normal text + subtle raw address, NOT clickable
                WriteSimpleTextRun(tw, label, state);
                WriteSimpleTextRun(tw, $" ({rawUrl})", state with { Subtle = true });
            }
        }

        private void WriteSimpleTextRun(Utf8JsonWriter tw, string text, InlineStyleState state)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            tw.WriteStartObject();
            tw.WriteString("type", "TextRun");
            tw.WriteString("text", AddDataBinding(text));
            ApplyCommonRunStyle(tw, state);
            tw.WriteEndObject();
        }

        private static void ApplyCommonRunStyle(Utf8JsonWriter tw, InlineStyleState state)
        {
            if (state.Monospace)
            {
                tw.WriteString("fontType", "monospace");
            }

            if (!string.IsNullOrEmpty(state.FontSize))
            {
                tw.WriteString("size", state.FontSize);
            }

            if (state.Bold)
            {
                tw.WriteString("weight", "bolder");
            }

            if (state.Italic)
            {
                tw.WriteBoolean("italic", true);
            }

            if (state.Strikethrough)
            {
                tw.WriteBoolean("strikethrough", true);
            }

            if (!string.IsNullOrEmpty(state.Color))
            {
                tw.WriteString("color", state.Color);
            }

            if (state.Subtle)
            {
                tw.WriteBoolean("isSubtle", true);
            }
        }

        private static bool TryDetectTaskListPrefix(ListItemBlock item, out bool isChecked)
        {
            isChecked = false;
            if (item.Count > 0 && item[0] is ParagraphBlock p && p.Inline?.FirstChild is TaskList task)
            {
                isChecked = task.Checked;
                return true;
            }

            return false;
        }

        private static string CollectPlainInlineText(ContainerInline container)
        {
            var sb = new StringBuilder();
            foreach (var node in container.Descendants())
            {
                switch (node)
                {
                    case LiteralInline lit:
                        sb.Append(lit.Content.AsSpan());
                        break;
                    case CodeInline code:
                        sb.Append(code.Content);
                        break;
                    case LineBreakInline:
                        sb.Append(' ');
                        break;
                }
            }

            return sb.ToString();
        }

        private static int EstimatePlainLength(Block block)
        {
            var total = 0;
            if (block is LeafBlock leaf && leaf.Inline is not null)
            {
                total += CollectPlainInlineText(leaf.Inline).Length;
            }
            else if (block is ContainerBlock container)
            {
                foreach (var c in container)
                {
                    total += EstimatePlainLength(c);
                }
            }

            return total;
        }

        private readonly record struct InlineStyleState(
            bool Bold = false,
            bool Italic = false,
            bool Strikethrough = false,
            bool Monospace = false,
            string? Color = null,
            bool Subtle = false,
            string? FontSize = null)
        {
            public static InlineStyleState Default => default;
        }
    }
}
