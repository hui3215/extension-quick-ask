using System.Runtime.CompilerServices;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class MemorySystemTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public MemorySystemTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_mem_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void MemoryCrud_AndFts5ChineseEnglishSearch_SyncTriggersWork()
    {
        var saved = _repo.SaveMemory(new UserMemory
        {
            Title = "主力技术栈",
            Content = "使用 C# .NET 10 与 PowerToys Command Palette 开发桌面扩展。",
            Category = MemoryCategories.Project,
            Keywords = "csharp, dotnet, cmdpal",
            IsPinned = false,
            IsEnabled = true,
        });

        Assert.NotNull(_repo.GetMemory(saved.Id));
        Assert.Single(_repo.QueryMemories(searchQuery: "桌面扩展"));
        Assert.Single(_repo.QueryMemories(searchQuery: "Command Palette"));
        Assert.Single(_repo.QueryMemories(filterId: "cat:project"));

        // Update triggers sync FTS5
        saved.Content = "现已切换为 Rust 与 WebAssembly 引擎。";
        saved.Keywords = "rust, wasm";
        _repo.SaveMemory(saved);

        Assert.Empty(_repo.QueryMemories(searchQuery: "桌面扩展"));
        Assert.Single(_repo.QueryMemories(searchQuery: "WebAssembly"));

        // Delete triggers remove from FTS5
        Assert.True(_repo.DeleteMemory(saved.Id));
        Assert.Empty(_repo.QueryMemories(searchQuery: "WebAssembly"));
    }

    [Fact]
    public void MemoryRetrieval_RespectsPinnedPriority_Relevance_AndBudgetGuardrails()
    {
        var pinned = _repo.SaveMemory(new UserMemory
        {
            Title = "回复风格",
            Content = "回答务必结论先行，代码保持简洁。",
            Category = MemoryCategories.Preference,
            IsPinned = true,
            IsEnabled = true,
        });

        var relevant = _repo.SaveMemory(new UserMemory
        {
            Title = "数据库规范",
            Content = "本地项目统一使用 SQLite WAL 与 FTS5 trigram 索引。",
            Category = MemoryCategories.Project,
            Keywords = "sqlite, fts5, 数据库",
            IsPinned = false,
            IsEnabled = true,
        });

        _repo.SaveMemory(new UserMemory
        {
            Title = "无关烘焙笔记",
            Content = "法棍面团发酵温度 24 摄氏度。",
            Category = MemoryCategories.Fact,
            Keywords = "烘焙, 面包",
            IsPinned = false,
            IsEnabled = true,
        });

        _repo.SaveMemory(new UserMemory
        {
            Title = "已停用的 SQLite 规则",
            Content = "SQLite 禁用内存模式。",
            Category = MemoryCategories.Rule,
            Keywords = "sqlite",
            IsPinned = true,
            IsEnabled = false,
        });

        var settings = GlobalChatSettings.Default with
        {
            EnableLongTermMemory = true,
            MemoryMaxInjectItems = 8,
            MemoryMaxInjectChars = 1200,
        };

        var result = MemoryRetrievalService.RetrieveForQuery(_repo, "如何优化 SQLite FTS5 查询性能？", settings);
        Assert.Equal(2, result.SelectedMemories.Count);
        Assert.Equal(pinned.Id, result.SelectedMemories[0].Id);
        Assert.Equal(relevant.Id, result.SelectedMemories[1].Id);
        Assert.Contains("结论先行", result.FormattedPromptBlock!, StringComparison.Ordinal);
        Assert.Contains("trigram", result.FormattedPromptBlock!, StringComparison.Ordinal);
        Assert.DoesNotContain("烘焙", result.FormattedPromptBlock!, StringComparison.Ordinal);
        Assert.DoesNotContain("已停用", result.FormattedPromptBlock!, StringComparison.Ordinal);

        // Enforce strict item cap = 1 (pinned wins)
        var cappedItems = MemoryRetrievalService.RetrieveForQuery(
            _repo,
            "SQLite FTS5",
            settings with { MemoryMaxInjectItems = 1 });
        Assert.Single(cappedItems.SelectedMemories);
        Assert.Equal(pinned.Id, cappedItems.SelectedMemories[0].Id);

        // Enforce strict char cap = 200
        for (var i = 0; i < 6; i++)
        {
            _repo.SaveMemory(new UserMemory
            {
                Title = $"长置顶约束 {i}",
                Content = new string('约', 100),
                Category = MemoryCategories.Rule,
                IsPinned = true,
                IsEnabled = true,
            });
        }

        var cappedChars = MemoryRetrievalService.RetrieveForQuery(
            _repo,
            "任意问题",
            settings with { MemoryMaxInjectItems = 10, MemoryMaxInjectChars = 220 });
        Assert.NotNull(cappedChars.FormattedPromptBlock);
        Assert.True(cappedChars.TotalChars <= 220, $"Expected <= 220 chars, got {cappedChars.TotalChars}");
    }

    [Fact]
    public void ContextWindowBuilder_PlacesMemoryAfterBasePromptAndBeforeSummary_AndCountsTokens()
    {
        var session = new ChatSession
        {
            Model = "gpt-4.1-mini",
            SystemPrompt = "BASE_SYSTEM_PROMPT",
            UseMemory = true,
        };
        var messages = new List<ChatMessage>
        {
            new() { Id = 1, TurnIndex = 1, Role = ChatMessageRole.ContextSummary, Content = "PREVIOUS_SUMMARY" },
            new() { Id = 2, TurnIndex = 2, Role = ChatMessageRole.User, Content = "当前问题" },
        };

        var withoutMem = ContextWindowBuilder.BuildRequest(session, messages, GlobalChatSettings.Default);
        var memBlock = "【用户长期记忆】\n- [偏好] 回答精炼";
        var withMem = ContextWindowBuilder.BuildRequest(
            session,
            messages,
            GlobalChatSettings.Default,
            injectedMemoryBlock: memBlock,
            injectedMemoryCount: 1);

        var sys = withMem.Request.SystemPrompt!;
        var baseIdx = sys.IndexOf("BASE_SYSTEM_PROMPT", StringComparison.Ordinal);
        var memIdx = sys.IndexOf("【用户长期记忆】", StringComparison.Ordinal);
        var sumIdx = sys.IndexOf("PREVIOUS_SUMMARY", StringComparison.Ordinal);

        Assert.True(baseIdx >= 0 && memIdx > baseIdx && sumIdx > memIdx);
        Assert.Equal(1, withMem.Stats.InjectedMemoryCount);
        Assert.Equal(memBlock.Length, withMem.Stats.InjectedMemoryChars);
        Assert.True(withMem.Stats.EstimatedChars > withoutMem.Stats.EstimatedChars);
        Assert.True(withMem.Stats.EstimatedTokens >= withoutMem.Stats.EstimatedTokens);
    }

    [Fact]
    public void SessionUseMemoryFalse_AndGlobalToggleOff_IsolateMemoryInjection()
    {
        _repo.SaveMemory(new UserMemory
        {
            Title = "常驻偏好",
            Content = "永远用中文回复",
            Category = MemoryCategories.Preference,
            IsPinned = true,
            IsEnabled = true,
        });

        var session = _repo.CreateSession(new ChatSession { Title = "隔离测试", UseMemory = false });
        var msgs = new List<ChatMessage> { new() { Role = ChatMessageRole.User, Content = "你好" } };

        var isolated = MemoryRetrievalService.RetrieveForConversation(_repo, session, msgs, GlobalChatSettings.Default);
        Assert.Empty(isolated.SelectedMemories);
        Assert.Null(isolated.FormattedPromptBlock);

        _repo.SetSessionUseMemory(session.Id, true);
        var reenabledSession = _repo.GetSession(session.Id)!;
        Assert.True(reenabledSession.UseMemory);

        var globallyOff = MemoryRetrievalService.RetrieveForConversation(
            _repo,
            reenabledSession,
            msgs,
            GlobalChatSettings.Default with { EnableLongTermMemory = false });
        Assert.Empty(globallyOff.SelectedMemories);
    }

    [Fact]
    public async Task ChatTaskManager_RecordsMemoryHitCount_AndAiExtractDeduplicatesWithTokenLedger()
    {
        var pinned = _repo.SaveMemory(new UserMemory
        {
            Title = "代码语言",
            Content = "主力语言为 C#",
            Category = MemoryCategories.Project,
            IsPinned = true,
            IsEnabled = true,
        });

        var provider = new CapturingMemoryProvider(
            chatReply: "好的，我会用 C# 示范。",
            extractJsonReply: """
                ```json
                [
                  { "title": "代码语言", "content": "主力语言为 C#", "category": "project", "keywords": "csharp" },
                  { "title": "UI 规范", "content": "偏好 Microsoft Fluent 2 原生设计风格", "category": "preference", "keywords": "fluent, ui" }
                ]
                ```
                """);

        var factory = new AiProviderFactory([provider]);

        using var mgr = new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with { EnableLongTermMemory = true, StreamThrottleMs = 50 },
            () => true);

        var session = mgr.CreateQuickSessionAndSend("帮我写个示例");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);

        // Verify memory was injected into LLM system prompt & UseCount incremented
        Assert.Contains("主力语言为 C#", provider.CapturedRequests[0].SystemPrompt ?? string.Empty, StringComparison.Ordinal);
        var refreshedPinned = _repo.GetMemory(pinned.Id)!;
        Assert.Equal(1, refreshedPinned.UseCount);
        Assert.NotNull(refreshedPinned.LastUsedAtUtc);
        Assert.Equal(1, mgr.GetLastSessionMemoryHit(session.Id).Count);

        // Run AI extraction: 1 duplicate skipped, 1 new added, token usage recorded under memory_extract
        var (ok, _, added, skipped) = await mgr.ExtractMemoriesFromSessionAsync(session.Id);
        Assert.True(ok);
        Assert.Equal(1, added);
        Assert.Equal(1, skipped);

        var report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Contains(report.BySource, s => s.UsageSource == TokenUsageSources.MemoryExtract && s.Requests == 1);

        // Backup export & import roundtrip deduplicates cleanly
        var json = MemoryRetrievalService.SerializeBackupJson(_repo.QueryMemories());
        var parsed = MemoryRetrievalService.ParseBackupJson(json);
        Assert.Equal(2, parsed.Count);
        var (reAdded, reSkipped) = _repo.ImportMemories(parsed);
        Assert.Equal(0, reAdded);
        Assert.Equal(2, reSkipped);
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

    private sealed class CapturingMemoryProvider(string chatReply, string extractJsonReply) : IAiChatProvider
    {
        public List<AiChatRequest> CapturedRequests { get; } = [];

        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            CapturedRequests.Add(request);
            await Task.Delay(5, cancellationToken);
            var isExtract = request.SystemPrompt?.Contains("长期记忆提炼助手", StringComparison.Ordinal) == true ||
                            request.SystemPrompt?.Contains("long-term memory extraction", StringComparison.OrdinalIgnoreCase) == true;
            yield return new AiStreamChunk(AiChunkKind.Content, isExtract ? extractJsonReply : chatReply);
            yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 120, OutputTokens: 60);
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
