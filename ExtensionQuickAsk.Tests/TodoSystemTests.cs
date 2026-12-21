using System.Runtime.CompilerServices;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class TodoSystemTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public TodoSystemTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_todo_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void TodoQuickInputParser_ParsesPriorityCategoryDatesAndReminders()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.FromHours(8));

        var p1 = TodoQuickInputParser.Parse("修复登录接口超时 !高 #工作 @明天 14:00", fixedNow);
        Assert.Equal("修复登录接口超时", p1.Title);
        Assert.Equal(TodoPriority.High, p1.Priority);
        Assert.Equal("工作", p1.Category);
        Assert.NotNull(p1.DueAtUtc);
        Assert.Equal(p1.DueAtUtc, p1.RemindAtUtc);
        var due1 = DateTimeOffset.FromUnixTimeMilliseconds(p1.DueAtUtc!.Value).ToOffset(fixedNow.Offset);
        Assert.Equal(new DateTime(2026, 12, 14, 14, 0, 0), due1.DateTime);

        var p2 = TodoQuickInputParser.Parse("！紧急 处理线上告警 #运维 @today", fixedNow);
        Assert.Equal("处理线上告警", p2.Title);
        Assert.Equal(TodoPriority.Urgent, p2.Priority);
        Assert.Equal("运维", p2.Category);
        Assert.NotNull(p2.DueAtUtc);
        Assert.Null(p2.RemindAtUtc);

        var p3 = TodoQuickInputParser.Parse("学习 AOT 裁剪 !p3 #学习 @2026-12-25", fixedNow);
        Assert.Equal("学习 AOT 裁剪", p3.Title);
        Assert.Equal(TodoPriority.Low, p3.Priority);
        Assert.Equal("学习", p3.Category);
        var due3 = DateTimeOffset.FromUnixTimeMilliseconds(p3.DueAtUtc!.Value).ToOffset(fixedNow.Offset);
        Assert.Equal(new DateTime(2026, 12, 25), due3.Date);

        var p4 = TodoQuickInputParser.Parse("准备演示材料 !p1 @后天 10：30", fixedNow);
        Assert.Equal("准备演示材料", p4.Title);
        Assert.Equal(TodoPriority.High, p4.Priority);
        Assert.NotNull(p4.RemindAtUtc);
        var due4 = DateTimeOffset.FromUnixTimeMilliseconds(p4.RemindAtUtc!.Value).ToOffset(fixedNow.Offset);
        Assert.Equal(new DateTime(2026, 12, 15, 10, 30, 0), due4.DateTime);

        var p5 = TodoQuickInputParser.Parse("核对月度账单 @12-20", fixedNow);
        Assert.Equal("核对月度账单", p5.Title);
        Assert.Equal(TodoPriority.Medium, p5.Priority);
        var due5 = DateTimeOffset.FromUnixTimeMilliseconds(p5.DueAtUtc!.Value).ToOffset(fixedNow.Offset);
        Assert.Equal(new DateTime(2026, 12, 20), due5.Date);
    }

    [Fact]
    public void TodoCrud_Fts5Search_StatusTransitions_AndCleanupWork()
    {
        var saved = _repo.SaveTodo(new TodoItem
        {
            Title = "实现 Command Palette 待办模块",
            Notes = "补充 SQLite FTS5 搜索和到期提醒",
            Priority = TodoPriority.High,
            Category = "项目",
        });

        Assert.Single(_repo.QueryTodos(searchQuery: "待办模块", filterId: "open"));
        Assert.Single(_repo.QueryTodos(searchQuery: "Command Palette", filterId: "high"));

        _repo.SetTodoStatus(saved.Id, TodoStatus.InProgress);
        Assert.Single(_repo.QueryTodos(filterId: "in_progress"));

        _repo.SetTodoStatus(saved.Id, TodoStatus.Completed);
        Assert.Empty(_repo.QueryTodos(filterId: "open"));
        Assert.Single(_repo.QueryTodos(filterId: "completed"));
        Assert.NotNull(_repo.GetTodo(saved.Id)!.CompletedAtUtc);

        var removed = _repo.DeleteCompletedTodos();
        Assert.Equal(1, removed);
        Assert.Empty(_repo.QueryTodos(filterId: "all"));
    }

    [Fact]
    public void TodoExtractorService_ExtractsOnlyUncheckedMarkdownChecklists()
    {
        const string markdown = """
            建议按以下步骤推进：
            - [ ] 补全 TokenUsageRecords 索引 !高 #数据库
            - [x] 已完成的历史步骤（应忽略）
            * [ ] 编写 xUnit 单元测试
            1. [ ] 验证 Release AOT 编译零警告
            """;

        var extracted = TodoExtractorService.ExtractChecklistFromMarkdown(markdown, "sess1", 42);
        Assert.Equal(3, extracted.Count);
        Assert.Equal("补全 TokenUsageRecords 索引", extracted[0].Title);
        Assert.Equal(TodoPriority.High, extracted[0].Priority);
        Assert.Equal("数据库", extracted[0].Category);
        Assert.Equal("sess1", extracted[0].SourceSessionId);
        Assert.Equal(42, extracted[0].SourceMessageId);
        Assert.Equal("编写 xUnit 单元测试", extracted[1].Title);
        Assert.Equal("验证 Release AOT 编译零警告", extracted[2].Title);
    }

    [Fact]
    public async Task ChatTaskManager_ExtractTodos_PrefersLocalZeroToken_AndFallsBackToAiWithLedger()
    {
        var provider = new FakeTodoProvider(
            chatReplyWithChecklist: "清单如下：\n- [ ] 核对 DPAPI 加密逻辑\n- [ ] 清理未使用的订阅",
            chatReplyPlain: "接下来请先做性能压测，再更新 README 文档。",
            aiExtractJson: """
                [
                  { "title": "执行性能压测", "notes": "覆盖 2000 条消息查询", "priority": "high", "category": "测试", "due": "" },
                  { "title": "更新 README 文档", "notes": "", "priority": "medium", "category": "文档", "due": "" }
                ]
                """);

        var factory = new AiProviderFactory([provider]);

        using var mgr = new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with { StreamThrottleMs = 50 },
            () => true);

        // Session 1 has explicit - [ ] checklist -> zero-token local extraction (no extra LLM call)
        var s1 = mgr.CreateQuickSessionAndSend("CHECKLIST");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(s1.Id), 3000);
        var beforeCalls = provider.CallCount;

        var (ok1, _, added1, _, usedAi1) = await mgr.ExtractTodosFromSessionAsync(s1.Id, forceAi: false);
        Assert.True(ok1);
        Assert.False(usedAi1);
        Assert.Equal(2, added1);
        Assert.Equal(beforeCalls, provider.CallCount);

        // Session 2 has plain prose -> falls back to AI extraction & records todo_extract token usage
        var s2 = mgr.CreateQuickSessionAndSend("PLAIN");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(s2.Id), 3000);

        var (ok2, _, added2, _, usedAi2) = await mgr.ExtractTodosFromSessionAsync(s2.Id, forceAi: false);
        Assert.True(ok2);
        Assert.True(usedAi2);
        Assert.Equal(2, added2);

        var report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Contains(report.BySource, s => s.UsageSource == TokenUsageSources.TodoExtract && s.Requests == 1);
    }

    [Fact]
    public void DueReminderScan_FindsOnlyDueUnremindedOpenTodos_AndPreventsRepeats()
    {
        var nowUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var dueOpen = _repo.SaveTodo(new TodoItem
        {
            Title = "已到期任务",
            Status = TodoStatus.Pending,
            RemindAtUtc = nowUtc - 60_000,
        });
        _repo.SaveTodo(new TodoItem
        {
            Title = "未来任务",
            Status = TodoStatus.Pending,
            RemindAtUtc = nowUtc + 3_600_000,
        });
        _repo.SaveTodo(new TodoItem
        {
            Title = "已完成但过期的任务",
            Status = TodoStatus.Completed,
            RemindAtUtc = nowUtc - 60_000,
        });

        var dueList = _repo.GetDueUnremindedTodos(nowUtc);
        Assert.Single(dueList);
        Assert.Equal(dueOpen.Id, dueList[0].Id);

        _repo.MarkTodoReminded(dueOpen.Id);
        Assert.Empty(_repo.GetDueUnremindedTodos(nowUtc));
    }

    public void Dispose()
    {
        _repo.Dispose();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch
            {
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(predicate(), "Timed out waiting for async condition.");
    }

    private sealed class FakeTodoProvider(string chatReplyWithChecklist, string chatReplyPlain, string aiExtractJson) : IAiChatProvider
    {
        public int CallCount { get; private set; }

        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            CallCount++;
            await Task.Delay(5, cancellationToken);
            string text;
            if (request.SystemPrompt?.Contains("待办（Todo）提取助手", StringComparison.Ordinal) == true ||
                request.SystemPrompt?.Contains("Todo extraction assistant", StringComparison.OrdinalIgnoreCase) == true)
            {
                text = aiExtractJson;
            }
            else if (request.Messages.Any(m => m.Content.Contains("CHECKLIST", StringComparison.Ordinal)))
            {
                text = chatReplyWithChecklist;
            }
            else
            {
                text = chatReplyPlain;
            }

            yield return new AiStreamChunk(AiChunkKind.Content, text);
            yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 100, OutputTokens: 50);
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            CancellationToken cancellationToken,
            string? overrideModel = null) =>
            Task.FromResult(new ConnectionTestResult(true, "OK", 10, 200));

        public Task<ModelFetchResult> FetchModelsAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelFetchResult(true, [], "OK"));
    }
}
