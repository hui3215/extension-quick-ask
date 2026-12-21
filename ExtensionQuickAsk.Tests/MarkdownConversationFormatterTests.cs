using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class MarkdownConversationFormatterTests
{
    private static readonly ChatSession SampleSession = new()
    {
        Id = "s1",
        Title = "架构评审",
        ProviderId = AiProviderMetadata.DeepSeekId,
        Model = "deepseek-reasoner",
        TurnCount = 1,
        MessageCount = 2,
        Status = SessionRunStatus.Completed,
    };

    private static readonly ContextWindowStats SampleStats = new(1, 10, 2, 120, 60);

    [Fact]
    public void CleanCanvas_OmitsInlineHeader_AndCollapsesCompletedReasoning()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s1", TurnIndex = 1, Role = ChatMessageRole.User, Content = "解释红黑树" },
            new()
            {
                Id = 2,
                SessionId = "s1",
                TurnIndex = 1,
                Role = ChatMessageRole.Assistant,
                Model = "deepseek-reasoner",
                ReasoningContent = "先思考平衡二叉搜索树的旋转性质和黑高约束...",
                Content = "红黑树是一种自平衡二叉搜索树。",
                Status = MessageStatus.Complete,
                ElapsedMs = 2400,
            },
        };

        var md = MarkdownConversationFormatter.FormatConversation(
            SampleSession,
            messages,
            liveSnapshot: null,
            SampleStats,
            maxRenderedTurns: 8,
            options: ConversationFormatOptions.CleanCanvas);

        Assert.DoesNotContain("> **上下文**", md, StringComparison.Ordinal);
        Assert.Contains("已完成深度思考", md, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Shift+T", md, StringComparison.Ordinal);
        Assert.DoesNotContain("先思考平衡二叉搜索树的旋转性质", md, StringComparison.Ordinal);
        Assert.Contains("红黑树是一种自平衡二叉搜索树。", md, StringComparison.Ordinal);
    }

    [Fact]
    public void StreamingReasoningOnly_RemainsVisible_UntilContentArrives()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s1", TurnIndex = 1, Role = ChatMessageRole.User, Content = "推导公式" },
            new() { Id = 2, SessionId = "s1", TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = string.Empty, Status = MessageStatus.Streaming },
        };

        var thinkingOnlySnap = new ChatRuntimeSnapshot(
            "s1",
            2,
            SessionRunStatus.Streaming,
            CurrentContent: string.Empty,
            CurrentReasoning: "正在逐步推导步骤 1...",
            ErrorMessage: null,
            ElapsedMs: 1200);

        var thinkingMd = MarkdownConversationFormatter.FormatConversation(
            SampleSession,
            messages,
            thinkingOnlySnap,
            SampleStats,
            maxRenderedTurns: 8,
            options: ConversationFormatOptions.CleanCanvas);

        Assert.Contains("深度思考中", thinkingMd, StringComparison.Ordinal);
        Assert.Contains("正在逐步推导步骤 1...", thinkingMd, StringComparison.Ordinal);

        // Once content starts arriving, reasoning collapses cleanly so the answer stays in view
        var answeringSnap = thinkingOnlySnap with { CurrentContent = "最终结论为 O(n log n)。" };
        var answeringMd = MarkdownConversationFormatter.FormatConversation(
            SampleSession,
            messages,
            answeringSnap,
            SampleStats,
            maxRenderedTurns: 8,
            options: ConversationFormatOptions.CleanCanvas);

        Assert.Contains("已完成深度思考", answeringMd, StringComparison.Ordinal);
        Assert.DoesNotContain("正在逐步推导步骤 1...", answeringMd, StringComparison.Ordinal);
        Assert.Contains("最终结论为 O(n log n)。", answeringMd, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandedReasoningOption_RendersFullReasoningBody()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, SessionId = "s1", TurnIndex = 1, Role = ChatMessageRole.User, Content = "解释" },
            new()
            {
                Id = 2,
                SessionId = "s1",
                TurnIndex = 1,
                Role = ChatMessageRole.Assistant,
                ReasoningContent = "详细推理过程内容",
                Content = "简明答案",
                Status = MessageStatus.Complete,
            },
        };

        var opts = ConversationFormatOptions.CleanCanvas with { CollapseCompletedReasoning = false };
        var md = MarkdownConversationFormatter.FormatConversation(
            SampleSession,
            messages,
            liveSnapshot: null,
            SampleStats,
            maxRenderedTurns: 8,
            options: opts);

        Assert.Contains("详细推理过程内容", md, StringComparison.Ordinal);
        Assert.Contains("收起", md, StringComparison.Ordinal);
    }

    [Fact]
    public void MermaidReady_HidesDuplicateSourceBlockByDefault()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var raw = "流程如下：\n\n```mermaid\ngraph TD\nA --> B\n```";
        var fakePath = Path.Combine(Path.GetTempPath(), "diagram_test.png");
        var rendered = MarkdownConversationFormatter.TransformMermaidBlocks(
            raw,
            _ => new MermaidCacheEntry(MermaidRenderState.Ready, fakePath, null),
            showSourceWhenRendered: false);

        Assert.Contains("![Mermaid 图表]", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("```mermaid", rendered, StringComparison.Ordinal);
        Assert.Equal("graph TD\nA --> B", MarkdownConversationFormatter.ExtractLastCodeBlock(raw));
    }

    [Fact]
    public void SessionPreviewAndFollowUpContext_FormatLatestTurn()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var turn = new ChatTurn(
            TurnIndex: 2,
            UserMessage: new ChatMessage { Role = ChatMessageRole.User, Content = "什么是 Mica 材质？" },
            AssistantMessage: new ChatMessage { Role = ChatMessageRole.Assistant, Content = "Mica 是 Windows 11 的动态背景材质。" },
            CreatedAtUtc: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        var listPreview = MarkdownConversationFormatter.FormatSessionPreviewMarkdown(SampleSession, turn, null);
        Assert.Contains("什么是 Mica 材质？", listPreview, StringComparison.Ordinal);
        Assert.Contains("Mica 是 Windows 11 的动态背景材质。", listPreview, StringComparison.Ordinal);

        var followUpPreview = MarkdownConversationFormatter.FormatFollowUpContextPreview(SampleSession, turn, null);
        Assert.Contains("上一轮提问", followUpPreview, StringComparison.Ordinal);
        Assert.Contains("上一轮回答参考", followUpPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void ExtractAllCodeBlocks_ExtractsMultipleLanguagesLineCountsAndUnclosedBlock()
    {
        const string markdown = """
            步骤一：安装依赖
            ```bash
            dotnet add package Microsoft.Web.WebView2
            ```

            步骤二：核心实现
            ```csharp
            public sealed class Demo
            {
                public int Value => 42;
            }
            ```

            步骤三：未闭合的流式片段
            ```json
            {"status": "streaming"
            """;

        var blocks = MarkdownConversationFormatter.ExtractAllCodeBlocks(markdown);

        Assert.Equal(3, blocks.Count);
        Assert.Equal(1, blocks[0].Index);
        Assert.Equal("bash", blocks[0].Language);
        Assert.Equal(1, blocks[0].LineCount);
        Assert.Equal("dotnet add package Microsoft.Web.WebView2", blocks[0].PreviewLine);

        Assert.Equal(2, blocks[1].Index);
        Assert.Equal("csharp", blocks[1].Language);
        Assert.Equal(4, blocks[1].LineCount);
        Assert.Equal("public sealed class Demo", blocks[1].PreviewLine);

        Assert.Equal(3, blocks[2].Index);
        Assert.Equal("json", blocks[2].Language);
        Assert.Contains("\"status\": \"streaming\"", blocks[2].Code, StringComparison.Ordinal);

        Assert.Equal(blocks[2].Code, MarkdownConversationFormatter.ExtractLastCodeBlock(markdown));
    }

    [Fact]
    public void FormatConversation_RendersContextSummaryBannerAndRealTokenSpeed()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var messages = new List<ChatMessage>
        {
            new()
            {
                Id = 1,
                SessionId = "s1",
                TurnIndex = 1,
                Role = ChatMessageRole.ContextSummary,
                Content = "已确认采用 SQLite 存储与连接池复用。",
            },
            new()
            {
                Id = 2,
                SessionId = "s1",
                TurnIndex = 2,
                Role = ChatMessageRole.User,
                Content = "继续下一步",
            },
            new()
            {
                Id = 3,
                SessionId = "s1",
                TurnIndex = 2,
                Role = ChatMessageRole.Assistant,
                Model = "deepseek-reasoner",
                Content = "下一步建议补充端到端单测。",
                Status = MessageStatus.Complete,
                ElapsedMs = 2000,
                InputTokens = 1000,
                OutputTokens = 120,
            },
        };

        var md = MarkdownConversationFormatter.FormatConversation(
            SampleSession,
            messages,
            liveSnapshot: null,
            SampleStats,
            maxRenderedTurns: 8,
            options: ConversationFormatOptions.CleanCanvas);

        Assert.Contains("前情摘要", md, StringComparison.Ordinal);
        Assert.Contains("已确认采用 SQLite 存储与连接池复用。", md, StringComparison.Ordinal);
        Assert.Contains("120 tok", md, StringComparison.Ordinal);
        Assert.Contains("60 tok/s", md, StringComparison.Ordinal);
    }
}
