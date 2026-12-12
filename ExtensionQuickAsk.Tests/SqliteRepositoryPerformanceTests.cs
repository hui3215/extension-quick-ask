using System.Diagnostics;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Storage;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class SqliteRepositoryPerformanceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;

    public SqliteRepositoryPerformanceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_test_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void LargeSession_600Messages_FastRecentLoad_CursorPagination_AndChineseEnglishSearch()
    {
        var session = _repo.CreateSession(new ChatSession
        {
            Title = "性能压测长会话",
            ProviderId = AiProviderMetadata.DeepSeekId,
            Model = "deepseek-chat",
        });

        // Insert 300 turns = 600 messages
        const int totalTurns = 300;
        var baseTime = DateTimeOffset.UtcNow.AddHours(-10).ToUnixTimeMilliseconds();
        for (var turn = 1; turn <= totalTurns; turn++)
        {
            var userContent = turn == 42
                ? "请解释 C# 中的快速排序算法与时间复杂度"
                : turn == 188
                    ? "How does SQLite FTS5 trigram indexing accelerate queries?"
                    : $"第 {turn} 轮测试提问内容，用于模拟超长对话历史记录。";

            var assistantContent = $"第 {turn} 轮 AI 回复：针对您的第 {turn} 个问题给出详细解答。";

            _repo.AddMessage(new ChatMessage
            {
                SessionId = session.Id,
                TurnIndex = turn,
                Role = ChatMessageRole.User,
                Content = userContent,
                CreatedAtUtc = baseTime + (turn * 2000),
                UpdatedAtUtc = baseTime + (turn * 2000),
            });

            _repo.AddMessage(new ChatMessage
            {
                SessionId = session.Id,
                TurnIndex = turn,
                Role = ChatMessageRole.Assistant,
                Content = assistantContent,
                ProviderId = session.ProviderId,
                Model = session.Model,
                CreatedAtUtc = baseTime + (turn * 2000) + 500,
                UpdatedAtUtc = baseTime + (turn * 2000) + 500,
            });
        }

        // 1. Verify default recent view loads only 8 turns quickly
        var swRecent = Stopwatch.StartNew();
        var recent = _repo.GetRecentMessagesForDisplay(session.Id, maxTurns: 8);
        swRecent.Stop();
        Assert.Equal(16, recent.Count); // 8 user + 8 assistant
        Assert.Equal(totalTurns - 7, recent[0].TurnIndex);
        Assert.Equal(totalTurns, recent[^1].TurnIndex);
        Assert.True(swRecent.ElapsedMilliseconds < 250, $"Recent load took too long: {swRecent.ElapsedMilliseconds}ms");

        // 2. Verify cursor pagination traverses all 300 turns (20/page) with zero gaps or duplicates
        var seenTurns = new List<int>();
        int? cursor = null;
        var pageCount = 0;
        while (true)
        {
            var page = _repo.GetSessionTurnsPage(session.Id, cursor, pageSize: 20);
            pageCount++;
            seenTurns.AddRange(page.Turns.Select(t => t.TurnIndex));
            if (!page.HasMore)
            {
                break;
            }

            cursor = page.Turns[^1].TurnIndex;
        }

        Assert.Equal(15, pageCount);
        Assert.Equal(totalTurns, seenTurns.Count);
        Assert.Equal(totalTurns, seenTurns.Distinct().Count());
        Assert.Equal(300, seenTurns[0]);
        Assert.Equal(1, seenTurns[^1]);

        // 3. Verify 2-char Chinese search (LIKE fallback) & 3+ char Chinese/English search (FTS5 trigram)
        var zhShort = _repo.GetSessionTurnsPage(session.Id, null, 20, "排序");
        Assert.Single(zhShort.Turns);
        Assert.Equal(42, zhShort.Turns[0].TurnIndex);

        var zhLong = _repo.GetSessionTurnsPage(session.Id, null, 20, "快速排序算法");
        Assert.Single(zhLong.Turns);
        Assert.Equal(42, zhLong.Turns[0].TurnIndex);

        var enSearch = _repo.GetSessionTurnsPage(session.Id, null, 20, "trigram");
        Assert.Single(enSearch.Turns);
        Assert.Equal(188, enSearch.Turns[0].TurnIndex);

        // 4. Verify cross-session search hits message body
        var matchedSessions = _repo.QuerySessions("trigram");
        Assert.Single(matchedSessions);
        Assert.Equal(session.Id, matchedSessions[0].Id);
    }

    [Fact]
    public void GetLatestTurnsBySessionIds_BatchQuery_ReturnsAccurateLatestTurnQuickly()
    {
        var sessionIds = new List<string>(40);
        for (var i = 0; i < 40; i++)
        {
            var s = _repo.CreateSession(new ChatSession
            {
                Title = $"批量会话 {i}",
                ProviderId = AiProviderMetadata.OpenAiId,
                Model = "gpt-4.1-mini",
            });
            sessionIds.Add(s.Id);

            for (var turn = 1; turn <= 3; turn++)
            {
                _repo.AddMessage(new ChatMessage
                {
                    SessionId = s.Id,
                    TurnIndex = turn,
                    Role = ChatMessageRole.User,
                    Content = $"会话 {i} 第 {turn} 轮提问",
                });
                _repo.AddMessage(new ChatMessage
                {
                    SessionId = s.Id,
                    TurnIndex = turn,
                    Role = ChatMessageRole.Assistant,
                    Content = $"会话 {i} 第 {turn} 轮回答",
                });
            }
        }

        var sw = Stopwatch.StartNew();
        var latestMap = _repo.GetLatestTurnsBySessionIds(sessionIds);
        sw.Stop();

        Assert.Equal(40, latestMap.Count);
        Assert.True(sw.ElapsedMilliseconds < 200, $"Batch query took too long: {sw.ElapsedMilliseconds}ms");
        for (var i = 0; i < 40; i++)
        {
            var turn = latestMap[sessionIds[i]];
            Assert.Equal(3, turn.TurnIndex);
            Assert.Equal($"会话 {i} 第 3 轮提问", turn.UserMessage?.Content);
            Assert.Equal($"会话 {i} 第 3 轮回答", turn.AssistantMessage?.Content);
        }
    }

    [Fact]
    public void CustomProviders_AndPromptTemplates_CrudAndResetPersistProperly()
    {
        // 1. Custom provider CRUD
        var orPreset = ProviderConfig.CustomPresets.First(p => p.PresetId == "openrouter");
        var customProvider = ProviderConfig.CreateFromCustomPreset(orPreset);
        customProvider.CustomHeaders["X-Custom-Org"] = "acme";
        _repo.SaveProviderConfig(customProvider);

        var loadedProvider = _repo.GetProviderConfig(customProvider.ProviderId);
        Assert.True(loadedProvider.IsCustom);
        Assert.Equal(ProviderProtocols.OpenAi, loadedProvider.Protocol);
        Assert.Equal("or", loadedProvider.Alias);
        Assert.Equal("acme", loadedProvider.CustomHeaders["X-Custom-Org"]);
        Assert.Contains(_repo.GetAllProviderConfigs(), p => p.ProviderId == customProvider.ProviderId);

        Assert.False(_repo.DeleteCustomProvider(AiProviderMetadata.OpenAiId)); // built-in cannot be deleted
        Assert.True(_repo.DeleteCustomProvider(customProvider.ProviderId));
        Assert.DoesNotContain(_repo.GetAllProviderConfigs(), p => p.ProviderId == customProvider.ProviderId);

        // 2. Prompt templates CRUD + reset
        var initialTemplates = _repo.GetAllPromptTemplates();
        Assert.True(initialTemplates.Count >= 6);

        var customTmpl = new PromptTemplate
        {
            Command = "sql",
            Title = "SQL 优化",
            Subtitle = "分析索引与执行计划",
            SystemPrompt = "你是数据库专家，请优化以下 SQL。",
            DefaultProviderId = AiProviderMetadata.DeepSeekId,
            DefaultModel = "deepseek-chat",
            AttachClipboard = false,
            SortOrder = 200,
        };
        _repo.SavePromptTemplate(customTmpl);

        var reloaded = _repo.GetAllPromptTemplates().Single(t => t.Id == customTmpl.Id);
        Assert.Equal("/sql", reloaded.Command);
        Assert.Equal(AiProviderMetadata.DeepSeekId, reloaded.DefaultProviderId);
        Assert.Equal("deepseek-chat", reloaded.DefaultModel);

        // Edit a built-in template, then verify reset restores defaults without deleting custom template
        var builtInTr = _repo.GetAllPromptTemplates().Single(t => t.Id == "builtin.tr");
        builtInTr.Title = "已修改的翻译标题";
        _repo.SavePromptTemplate(builtInTr);
        Assert.Equal("已修改的翻译标题", _repo.GetAllPromptTemplates().Single(t => t.Id == "builtin.tr").Title);

        _repo.ResetBuiltInPromptTemplates();
        Assert.NotEqual("已修改的翻译标题", _repo.GetAllPromptTemplates().Single(t => t.Id == "builtin.tr").Title);
        Assert.Contains(_repo.GetAllPromptTemplates(), t => t.Id == customTmpl.Id);

        Assert.False(_repo.DeletePromptTemplate("builtin.tr"));
        Assert.True(_repo.DeletePromptTemplate(customTmpl.Id));
        Assert.DoesNotContain(_repo.GetAllPromptTemplates(), t => t.Id == customTmpl.Id);
    }

    public void Dispose()
    {
        _repo.Dispose();
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }

            if (File.Exists(_dbPath + "-wal"))
            {
                File.Delete(_dbPath + "-wal");
            }

            if (File.Exists(_dbPath + "-shm"))
            {
                File.Delete(_dbPath + "-shm");
            }
        }
        catch
        {
        }
    }
}
