using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class QueryIntentAndFallbackRankingTests
{
    private enum SimulatedCmdPalRankTier
    {
        None = 0,
        FallbackFloor = 1,
        Fuzzy = 2,
        AcronymWordBoundary = 3,
        Prefix = 4,
        ExactTitle = 5,
    }

    [Theory]
    [InlineData("帮我查一下redis的最新命令")]
    [InlineData("请问什么是 SQLite WAL 模式")]
    [InlineData("如何配置 nginx 反向代理")]
    [InlineData("怎么解决 C# 空引用异常")]
    [InlineData("为什么 docker 容器退出码 137")]
    [InlineData("写一个正则表达式匹配中国手机号")]
    [InlineData("翻译 Hello Fluent Design to Chinese")]
    [InlineData("总结一下敏捷开发的核心原则")]
    [InlineData("redis的最新命令有哪些")]
    [InlineData("C# struct 和 class 有什么区别")]
    [InlineData("SQLite 锁表怎么办")]
    [InlineData("这个功能支持多线程吗")]
    [InlineData("明天去北京出差需要准备什么东西呢")]
    [InlineData("帮我查一下 redis 7.4 最新支持哪些数据结构和常用命令，以及和 6.2 版本相比有哪些重大变化")]
    [InlineData("git 怎么撤销最近一次 commit")]
    [InlineData("C:\\Windows\\System32 是什么文件夹")]
    [InlineData("https://github.com 帮我总结这个网站")]
    [InlineData("how to reverse a list in python")]
    [InlineData("what is raft consensus algorithm")]
    [InlineData("why does docker container exit with 137?")]
    [InlineData("explain async await in C#")]
    [InlineData("summarize the CAP theorem")]
    [InlineData("translate this paragraph to Japanese")]
    [InlineData("can you help me optimize this SQL query")]
    [InlineData("redis vs memcached")]
    [InlineData("difference between tcp and udp")]
    [InlineData("best way to cache redis keys in dotnet")]
    [InlineData("NullReferenceException in ChatSessionPage")]
    [InlineData("HTTP 429 too many requests")]
    [InlineData("CS8602 dereference of a possibly null reference")]
    [InlineData("foo?")]
    [InlineData("redis？")]
    public void Classify_NaturalAiQuestions_ReturnsHighIntent(string query)
    {
        var parsed = QuickPromptParser.Parse(query);
        var result = QueryIntentClassifier.Classify(query, parsed);
        Assert.Equal(QueryIntentLevel.High, result.Level);
    }

    [Theory]
    [InlineData("? 什么是幂等性")]
    [InlineData("?redis最新命令")]
    [InlineData("？中文问号直接提问")]
    [InlineData("? https://github.com/microsoft/PowerToys")]
    [InlineData("ai 介绍一下 Redis Streams")]
    [InlineData("ask explain ipconfig /all")]
    [InlineData("/web .NET 10 新特性")]
    [InlineData("/search redis 8")]
    [InlineData("/tr Hello World")]
    [InlineData("tr Hello World")]
    [InlineData("/clip")]
    [InlineData("clip 总结剪贴板")]
    [InlineData("@ds 解释一下快排")]
    [InlineData("@claude /fix NullReferenceException")]
    [InlineData("/mem 我习惯用 .NET 10")]
    [InlineData("/mem")]
    [InlineData("/todo 明天 14:00 开会 !高")]
    [InlineData("/todo")]
    [InlineData("/tr")]
    [InlineData("@ds")]
    public void Classify_ExplicitAiDirectives_ReturnsExplicitIntent(string query)
    {
        var parsed = QuickPromptParser.Parse(query);
        var result = QueryIntentClassifier.Classify(query, parsed);
        Assert.Equal(QueryIntentLevel.Explicit, result.Level);
    }

    [Theory]
    [InlineData("redis 命令")]
    [InlineData("docker compose")]
    [InlineData("react hooks")]
    [InlineData("nginx 配置")]
    [InlineData("async await")]
    [InlineData("数据库索引")]
    [InlineData("分布式事务")]
    [InlineData("ai")]
    [InlineData("ask")]
    public void Classify_AmbiguousLookupsAndBarePassThrough_ReturnsMediumIntent(string query)
    {
        var parsed = QuickPromptParser.Parse(query);
        var result = QueryIntentClassifier.Classify(query, parsed);
        Assert.Equal(QueryIntentLevel.Medium, result.Level);
    }

    [Theory]
    [InlineData("w")]
    [InlineData("wt")]
    [InlineData("vs")]
    [InlineData("qq")]
    [InlineData("cmd")]
    [InlineData("notepad")]
    [InlineData("notepad++")]
    [InlineData("chrome")]
    [InlineData("vscode")]
    [InlineData("spotify")]
    [InlineData("redis")]
    [InlineData("微信")]
    [InlineData("设置")]
    [InlineData("计算器")]
    [InlineData("记事本")]
    [InlineData("任务管理器")]
    [InlineData("资源管理器")]
    [InlineData("display settings")]
    [InlineData("task manager")]
    [InlineData("control panel")]
    [InlineData("C:\\Windows\\System32")]
    [InlineData("D:/project/quick-ask")]
    [InlineData("\\\\fileserver\\shared")]
    [InlineData("%APPDATA%\\QuickAsk")]
    [InlineData("~/Desktop")]
    [InlineData("./build.ps1")]
    [InlineData("/etc/hosts")]
    [InlineData("ExtensionQuickAsk.sln")]
    [InlineData("https://github.com/microsoft/PowerToys")]
    [InlineData("ms-settings:display")]
    [InlineData("localhost:3000")]
    [InlineData("127.0.0.1:8080")]
    [InlineData("192.168.1.1")]
    [InlineData("github.com")]
    [InlineData("1+1")]
    [InlineData("(128 * 4) / 3 + 5")]
    [InlineData("2^16")]
    [InlineData("0xFF00")]
    [InlineData("#ff5500")]
    [InlineData("123456")]
    [InlineData("ipconfig /flushdns")]
    [InlineData("ping 8.8.8.8")]
    [InlineData("git status")]
    [InlineData("git checkout -b feat/intent-ranking")]
    [InlineData("docker ps -a")]
    [InlineData("winget install redis")]
    [InlineData("dotnet test --filter QuickAsk")]
    [InlineData("npm install lodash")]
    [InlineData("kubectl get pods -A")]
    [InlineData("ssh root@10.0.0.1")]
    public void Classify_NonAiSystemAppPathUrlMathAndCli_ReturnsLowIntent(string query)
    {
        var parsed = QuickPromptParser.Parse(query);
        var result = QueryIntentClassifier.Classify(query, parsed);
        Assert.Equal(QueryIntentLevel.Low, result.Level);
    }

    [Fact]
    public void SimulatedCmdPalMainListRanker_ScreenshotQuery_QuickAskBeatsWinGetRunAndWebSearch()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        const string query = "帮我查一下redis的最新命令";

        var parsed = QuickPromptParser.Parse(query);
        var pres = FallbackPresentationFormatter.FormatChat(
            query,
            parsed,
            providerShort: "DeepSeek",
            model: "deepseek-flash",
            webHint: string.Empty,
            rankingMode: FallbackRankingMode.Smart,
            nonAiBehavior: NonAiFallbackBehavior.DemoteToBottom);

        Assert.False(pres.ShouldHide);
        Assert.Equal(FallbackRankTargetTier.Prefix, pres.TargetTier);
        Assert.StartsWith(query, pres.Title, StringComparison.Ordinal);

        var quickAskTier = SimulateCmdPalClassifyTier(query, pres.Title, pres.Subtitle, isFallback: true);
        var winGetTier = SimulateCmdPalClassifyTier(query, $"在 WinGet 中搜索“{query}”", "在 WinGet 中打开包结果", isFallback: true);
        var runTier = SimulateCmdPalClassifyTier(query, "运行命令", query, isFallback: true);
        var webTier = SimulateCmdPalClassifyTier(query, "在 Microsoft Edge 中搜索 Web", $"搜索 {query}", isFallback: true);

        Assert.Equal(SimulatedCmdPalRankTier.Prefix, quickAskTier);
        Assert.Equal(SimulatedCmdPalRankTier.AcronymWordBoundary, winGetTier);
        Assert.Equal(SimulatedCmdPalRankTier.Fuzzy, runTier);
        Assert.Equal(SimulatedCmdPalRankTier.Fuzzy, webTier);

        Assert.True(quickAskTier > winGetTier);
        Assert.True(quickAskTier > runTier);
        Assert.True(quickAskTier > webTier);
    }

    [Fact]
    public void SimulatedCmdPalMainListRanker_LongQuestion_DoesNotTruncateOrDropTier()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        const string longQuery = "帮我查一下 redis 7.4 最新支持哪些数据结构和常用命令，以及和 6.2 版本相比有哪些重大变化和迁移注意事项";

        var parsed = QuickPromptParser.Parse(longQuery);
        var pres = FallbackPresentationFormatter.FormatChat(
            longQuery,
            parsed,
            "DeepSeek",
            "deepseek-chat",
            string.Empty,
            FallbackRankingMode.Smart,
            NonAiFallbackBehavior.DemoteToBottom);

        Assert.Equal(FallbackRankTargetTier.Prefix, pres.TargetTier);
        var tier = SimulateCmdPalClassifyTier(longQuery, pres.Title, pres.Subtitle, isFallback: true);
        Assert.Equal(SimulatedCmdPalRankTier.Prefix, tier);
    }

    [Fact]
    public void SimulatedCmdPalMainListRanker_AmbiguousLookup_StaysBelowExactAndPrefixApps()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        const string query = "docker compose";

        var parsed = QuickPromptParser.Parse(query);
        var pres = FallbackPresentationFormatter.FormatChat(
            query,
            parsed,
            "DeepSeek",
            "deepseek-flash",
            string.Empty,
            FallbackRankingMode.Smart,
            NonAiFallbackBehavior.DemoteToBottom);

        Assert.Equal(FallbackRankTargetTier.AcronymWordBoundary, pres.TargetTier);
        var quickAskTier = SimulateCmdPalClassifyTier(query, pres.Title, pres.Subtitle, isFallback: true);
        var prefixAppTier = SimulateCmdPalClassifyTier(query, "Docker Compose Studio", "Application", isFallback: false);
        var exactAppTier = SimulateCmdPalClassifyTier(query, "Docker Compose", "Application", isFallback: false);

        Assert.Equal(SimulatedCmdPalRankTier.AcronymWordBoundary, quickAskTier);
        Assert.True(prefixAppTier > quickAskTier);
        Assert.True(exactAppTier > quickAskTier);
    }

    [Theory]
    [InlineData("notepad")]
    [InlineData("微信")]
    [InlineData("ipconfig /flushdns")]
    [InlineData("C:\\Windows\\System32")]
    [InlineData("https://github.com")]
    [InlineData("128*4+5")]
    public void SimulatedCmdPalMainListRanker_NonAiQuery_DropsToFallbackFloorOrHides(string query)
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var parsed = QuickPromptParser.Parse(query);

        // DemoteToBottom -> FallbackFloor (Tier 1), below Apps, WinGet, Run, and WebSearch
        var demoted = FallbackPresentationFormatter.FormatChat(
            query,
            parsed,
            "DeepSeek",
            "deepseek-flash",
            string.Empty,
            FallbackRankingMode.Smart,
            NonAiFallbackBehavior.DemoteToBottom);

        Assert.False(demoted.ShouldHide);
        Assert.Equal(FallbackRankTargetTier.FallbackFloor, demoted.TargetTier);
        Assert.DoesNotContain(query, demoted.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(query, demoted.Subtitle, StringComparison.OrdinalIgnoreCase);

        var demotedTier = SimulateCmdPalClassifyTier(query, demoted.Title, demoted.Subtitle, isFallback: true);
        Assert.Equal(SimulatedCmdPalRankTier.FallbackFloor, demotedTier);

        // Hide -> ShouldHide == true with empty Title
        var hidden = FallbackPresentationFormatter.FormatChat(
            query,
            parsed,
            "DeepSeek",
            "deepseek-flash",
            string.Empty,
            FallbackRankingMode.Smart,
            NonAiFallbackBehavior.Hide);

        Assert.True(hidden.ShouldHide);
        Assert.Equal(string.Empty, hidden.Title);
    }

    [Fact]
    public void FormatActionTitle_SlashMemoryAndTodo_PromoteToPrefixInSmartMode_AndPreserveClassic()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);

        var todoTitleSmart = FallbackPresentationFormatter.FormatActionTitle(
            "/todo 明天 14:00 评审代码",
            QuickActionKind.AddTodo,
            "明天 14:00 评审代码",
            FallbackRankingMode.Smart);
        Assert.Equal(
            SimulatedCmdPalRankTier.Prefix,
            SimulateCmdPalClassifyTier("/todo 明天 14:00 评审代码", todoTitleSmart, string.Empty, isFallback: true));

        var memTitleSmart = FallbackPresentationFormatter.FormatActionTitle(
            "/mem 偏好中文回答",
            QuickActionKind.Remember,
            "偏好中文回答",
            FallbackRankingMode.Smart);
        Assert.Equal(
            SimulatedCmdPalRankTier.Prefix,
            SimulateCmdPalClassifyTier("/mem 偏好中文回答", memTitleSmart, string.Empty, isFallback: true));

        var todoTitleClassic = FallbackPresentationFormatter.FormatActionTitle(
            "/todo 明天 14:00 评审代码",
            QuickActionKind.AddTodo,
            "明天 14:00 评审代码",
            FallbackRankingMode.Classic);
        Assert.StartsWith("新建待办：", todoTitleClassic, StringComparison.Ordinal);
    }

    [Fact]
    public void RankingModes_AlwaysPrioritizeAndClassic_OverrideIntentDeterministically()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);
        const string nonAiQuery = "notepad";
        var parsed = QuickPromptParser.Parse(nonAiQuery);

        var alwaysTop = FallbackPresentationFormatter.FormatChat(
            nonAiQuery,
            parsed,
            "OpenAI",
            "gpt-4.1",
            string.Empty,
            FallbackRankingMode.AlwaysPrioritize,
            NonAiFallbackBehavior.Hide);
        Assert.False(alwaysTop.ShouldHide);
        Assert.Equal(FallbackRankTargetTier.Prefix, alwaysTop.TargetTier);
        Assert.Equal(
            SimulatedCmdPalRankTier.Prefix,
            SimulateCmdPalClassifyTier(nonAiQuery, alwaysTop.Title, alwaysTop.Subtitle, isFallback: true));
        Assert.Contains("Ask AI", alwaysTop.Title, StringComparison.Ordinal);

        const string aiQuery = "how to optimize sqlite";
        var parsedAi = QuickPromptParser.Parse(aiQuery);
        var classic = FallbackPresentationFormatter.FormatChat(
            aiQuery,
            parsedAi,
            "OpenAI",
            "gpt-4.1",
            string.Empty,
            FallbackRankingMode.Classic,
            NonAiFallbackBehavior.DemoteToBottom);
        Assert.Equal(FallbackRankTargetTier.AcronymWordBoundary, classic.TargetTier);
        Assert.Equal($"Ask AI: {aiQuery}", classic.Title);
        Assert.Equal(
            SimulatedCmdPalRankTier.AcronymWordBoundary,
            SimulateCmdPalClassifyTier(aiQuery, classic.Title, classic.Subtitle, isFallback: true));
    }

    [Fact]
    public void EnglishLocalization_HasZeroCjkAcrossAllFallbackPresentationTiers()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.EnUs);
        var samples = new[]
        {
            "how to fix memory leak",
            "docker compose",
            "notepad",
            "/web dotnet 10",
        };

        foreach (var q in samples)
        {
            var parsed = QuickPromptParser.Parse(q);
            var pres = FallbackPresentationFormatter.FormatChat(
                q,
                parsed,
                "OpenAI",
                "gpt-4.1",
                parsed.ForceWebSearch ? " · Web: Bing" : string.Empty,
                FallbackRankingMode.Smart,
                NonAiFallbackBehavior.DemoteToBottom);

            Assert.DoesNotMatch(@"[\u4e00-\u9fff]", pres.Title);
            Assert.DoesNotMatch(@"[\u4e00-\u9fff]", pres.Subtitle);
        }

        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", FallbackPresentationFormatter.FormatActionTitle("/todo buy milk", QuickActionKind.AddTodo, "buy milk", FallbackRankingMode.Smart));
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", FallbackPresentationFormatter.FormatActionTitle("/mem prefer concise answers", QuickActionKind.Remember, "prefer concise answers", FallbackRankingMode.Smart));
    }

    /// <summary>
    /// Faithfully mirrors PowerToys Command Palette's <c>MainListRanker.ClassifyTier</c> and
    /// <c>MatchesWordBoundaryOrAcronym</c> (PowerToys v0.103 / main) so tests mathematically verify
    /// the exact CmdPal tier earned by every formatted Title + Subtitle.
    /// </summary>
    private static SimulatedCmdPalRankTier SimulateCmdPalClassifyTier(
        string query,
        string title,
        string subtitle,
        bool isFallback)
    {
        var q = query.AsSpan().Trim();
        if (q.IsEmpty || string.IsNullOrEmpty(title))
        {
            return isFallback ? SimulatedCmdPalRankTier.FallbackFloor : SimulatedCmdPalRankTier.None;
        }

        var matchedLexically = IsFuzzySubsequence(q, title) || IsFuzzySubsequence(q, subtitle);
        var titleSpan = title.AsSpan();

        SimulatedCmdPalRankTier lexicalTier;
        if (titleSpan.Equals(q, StringComparison.OrdinalIgnoreCase))
        {
            lexicalTier = SimulatedCmdPalRankTier.ExactTitle;
        }
        else if (titleSpan.StartsWith(q, StringComparison.OrdinalIgnoreCase))
        {
            lexicalTier = SimulatedCmdPalRankTier.Prefix;
        }
        else if (MatchesWordBoundaryOrAcronym(title, q))
        {
            lexicalTier = SimulatedCmdPalRankTier.AcronymWordBoundary;
        }
        else
        {
            lexicalTier = matchedLexically ? SimulatedCmdPalRankTier.Fuzzy : SimulatedCmdPalRankTier.None;
        }

        if (isFallback)
        {
            return lexicalTier == SimulatedCmdPalRankTier.None
                ? SimulatedCmdPalRankTier.FallbackFloor
                : lexicalTier;
        }

        return lexicalTier;
    }

    private static bool MatchesWordBoundaryOrAcronym(string title, ReadOnlySpan<char> query)
    {
        Span<char> initials = title.Length <= 128 ? stackalloc char[128] : new char[title.Length];
        var initialsLen = 0;

        for (var i = 0; i < title.Length; i++)
        {
            if (IsWordStart(title, i))
            {
                if (title.AsSpan(i).StartsWith(query, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                initials[initialsLen++] = title[i];
            }
        }

        return query.Length >= 2 &&
               initialsLen >= query.Length &&
               initials[..initialsLen].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsWordStart(string s, int i)
    {
        if (i == 0)
        {
            return char.IsLetterOrDigit(s[i]);
        }

        var prev = s[i - 1];
        var cur = s[i];
        if (!char.IsLetterOrDigit(prev) && char.IsLetterOrDigit(cur))
        {
            return true;
        }

        return char.IsUpper(cur) && (char.IsLower(prev) || char.IsDigit(prev));
    }

    private static bool IsFuzzySubsequence(ReadOnlySpan<char> query, string target)
    {
        if (string.IsNullOrEmpty(target))
        {
            return false;
        }

        var qi = 0;
        for (var ti = 0; ti < target.Length && qi < query.Length; ti++)
        {
            if (char.IsWhiteSpace(query[qi]))
            {
                qi++;
                ti--;
                continue;
            }

            if (char.ToUpperInvariant(query[qi]) == char.ToUpperInvariant(target[ti]))
            {
                qi++;
            }
        }

        while (qi < query.Length && char.IsWhiteSpace(query[qi]))
        {
            qi++;
        }

        return qi == query.Length;
    }
}
