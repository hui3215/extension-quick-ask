using System.Runtime.CompilerServices;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class ChatTaskManagerTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public ChatTaskManagerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_mgr_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public async Task BackgroundCompletion_WhenHostClosed_SetsCompletedUnread_AndFiresNotification()
    {
        var hostIsForeground = false;
        var fakeProvider = new FakeStreamingProvider(
            [new AiStreamChunk(AiChunkKind.Content, "后台完整回复内容")],
            delayPerChunkMs: 25);

        using var manager = CreateManager(fakeProvider, () => hostIsForeground);
        BackgroundNotificationInfo? notification = null;
        manager.BackgroundNotificationRequested += args => notification = args;

        var session = manager.CreateQuickSessionAndSend("请后台帮我总结一下");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var saved = _repo.GetSession(session.Id)!;
        Assert.Equal(SessionRunStatus.CompletedUnread, saved.Status);
        Assert.Equal(1, saved.UnreadCount);
        Assert.NotNull(notification);
        Assert.Equal(session.Id, notification!.SessionId);

        var dock = manager.GetDockSummary();
        Assert.Equal(1, dock.UnreadCount);
        Assert.Equal(session.Id, dock.PrimaryFocusSession?.Id);

        // Opening session automatically marks read
        manager.MarkSessionViewing(session.Id);
        var readSession = _repo.GetSession(session.Id)!;
        Assert.Equal(SessionRunStatus.Completed, readSession.Status);
        Assert.Equal(0, readSession.UnreadCount);
    }

    [Fact]
    public async Task StopAndContinue_PreservesPartialOutput_AndAppendsContinuation()
    {
        var firstChunkReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fakeProvider = new FakeStreamingProvider(
            [
                new AiStreamChunk(AiChunkKind.Content, "前半段内容，"),
                new AiStreamChunk(AiChunkKind.Content, "后半段补充完成。"),
            ],
            delayPerChunkMs: 80,
            onChunkYielded: idx =>
            {
                if (idx == 0)
                {
                    firstChunkReceived.TrySetResult();
                }
            });

        using var manager = CreateManager(fakeProvider, () => true);
        var session = manager.CreateSession();
        manager.MarkSessionViewing(session.Id);
        manager.StartPrompt(session.Id, "写一段示例");

        await firstChunkReceived.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(15);
        await manager.StopSessionAsync(session.Id);

        var pausedSession = _repo.GetSession(session.Id)!;
        Assert.Equal(SessionRunStatus.Paused, pausedSession.Status);

        var pausedMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Paused, pausedMsg.Status);
        Assert.Contains("前半段内容，", pausedMsg.Content, StringComparison.Ordinal);

        // Continue generation with a fast completion chunk
        fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "续写部分结束。")], delayMs: 5);
        Assert.True(manager.ContinueGeneration(session.Id));
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var resumedMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, resumedMsg.Status);
        Assert.Equal("前半段内容，续写部分结束。", resumedMsg.Content);
    }

    [Fact]
    public async Task ConcurrentSessions_RunIndependently_AndDeleteCancelsSafely()
    {
        var fakeProvider = new FakeStreamingProvider(
            [
                new AiStreamChunk(AiChunkKind.Content, "块1"),
                new AiStreamChunk(AiChunkKind.Content, "块2"),
                new AiStreamChunk(AiChunkKind.Content, "块3"),
            ],
            delayPerChunkMs: 50);

        using var manager = CreateManager(fakeProvider, () => false);
        var s1 = manager.CreateQuickSessionAndSend("并发任务 1");
        var s2 = manager.CreateQuickSessionAndSend("并发任务 2");

        await Task.Delay(30);
        Assert.True(manager.RunningTaskCount >= 1);

        // Delete s1 while running; s2 must still finish cleanly
        manager.DeleteSession(s1.Id);
        Assert.Null(_repo.GetSession(s1.Id));

        await WaitUntilAsync(() => !manager.IsSessionRunning(s2.Id), 3000);
        var s2Final = _repo.GetSession(s2.Id)!;
        Assert.Equal(SessionRunStatus.CompletedUnread, s2Final.Status);
        Assert.Equal("块1块2块3", _repo.GetLastMessage(s2.Id, ChatMessageRole.Assistant)!.Content);
    }

    [Fact]
    public void ContextResetDivider_AndCodeBlockExtraction_WorkCorrectly()
    {
        var fakeProvider = new FakeStreamingProvider([], 0);
        using var manager = CreateManager(fakeProvider, () => true);
        var session = manager.CreateSession();

        _repo.AddMessage(new ChatMessage { SessionId = session.Id, TurnIndex = 1, Role = ChatMessageRole.User, Content = "旧问题" });
        _repo.AddMessage(new ChatMessage { SessionId = session.Id, TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = "旧回答" });
        manager.InsertContextResetDivider(session.Id);
        _repo.AddMessage(new ChatMessage { SessionId = session.Id, TurnIndex = 2, Role = ChatMessageRole.User, Content = "新上下文问题" });

        var refreshed = _repo.GetSession(session.Id)!;
        var contextMsgs = _repo.GetMessagesForContext(session.Id, refreshed.ContextBoundaryId, 10);
        Assert.Single(contextMsgs);
        Assert.Equal("新上下文问题", contextMsgs[0].Content);

        // All local history is still preserved
        Assert.Equal(4, _repo.GetAllMessagesForExport(session.Id).Count);

        const string sampleMd = """
            第一段代码：
            ```csharp
            Console.WriteLine("first");
            ```
            第二段代码：
            ```python
            def quicksort(arr):
                return arr
            ```
            """;
        var lastCode = MarkdownConversationFormatter.ExtractLastCodeBlock(sampleMd);
        Assert.Equal("def quicksort(arr):\n    return arr", lastCode?.Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task Regenerate_ClearAll_AndExportMarkdown_WorkEndToEnd()
    {
        var fakeProvider = new FakeStreamingProvider([new AiStreamChunk(AiChunkKind.Content, "第一版答案")], delayPerChunkMs: 10);
        using var manager = CreateManager(fakeProvider, () => true);

        var session = manager.CreateSession(title: "导出与重生成测试");
        manager.MarkSessionViewing(session.Id);
        manager.StartPrompt(session.Id, "介绍一下 .NET 10");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);
        Assert.Equal("第一版答案", _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!.Content);

        // Regenerate last turn
        fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "第二版更详尽答案")], delayMs: 5);
        Assert.True(manager.RegenerateLastTurn(session.Id));
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);
        Assert.Equal("第二版更详尽答案", _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!.Content);

        // Export to local markdown file
        var tempExportDir = Path.Combine(Path.GetTempPath(), $"quickask_exp_{Guid.NewGuid():N}");
        try
        {
            var exporter = new SessionExportService(tempExportDir);
            var exportedPath = exporter.ExportToMarkdownFile(
                _repo.GetSession(session.Id)!,
                _repo.GetAllMessagesForExport(session.Id));
            Assert.True(File.Exists(exportedPath));
            var fileText = await File.ReadAllTextAsync(exportedPath);
            Assert.Contains("第二版更详尽答案", fileText, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempExportDir))
            {
                Directory.Delete(tempExportDir, recursive: true);
            }
        }

        // Clear all sessions while another task is running
        fakeProvider.SetNextChunks(
            [new AiStreamChunk(AiChunkKind.Content, "流1"), new AiStreamChunk(AiChunkKind.Content, "流2")],
            delayMs: 60);
        manager.CreateQuickSessionAndSend("待清空任务");
        await Task.Delay(20);

        manager.DeleteAllSessions();
        Assert.Equal(0, _repo.GetSessionCount());
        Assert.Equal(0, manager.RunningTaskCount);
    }

    [Fact]
    public async Task ShutdownAndFlush_SavesPartialStreamingContentAsPaused()
    {
        var firstChunk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fakeProvider = new FakeStreamingProvider(
            [
                new AiStreamChunk(AiChunkKind.Content, "退出前已生成片段"),
                new AiStreamChunk(AiChunkKind.Content, "未完成尾巴"),
            ],
            delayPerChunkMs: 120,
            onChunkYielded: i =>
            {
                if (i == 0)
                {
                    firstChunk.TrySetResult();
                }
            });

        using var manager = CreateManager(fakeProvider, () => false);
        var session = manager.CreateQuickSessionAndSend("进程退出落盘验证");
        await firstChunk.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(15);

        await manager.ShutdownAndFlushAsync(TimeSpan.FromSeconds(2));

        var savedSession = _repo.GetSession(session.Id)!;
        var savedMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(SessionRunStatus.Paused, savedSession.Status);
        Assert.Equal(MessageStatus.Paused, savedMsg.Status);
        Assert.Contains("退出前已生成片段", savedMsg.Content, StringComparison.Ordinal);
    }

    private ChatTaskManager CreateManager(IAiChatProvider provider, Func<bool> foregroundChecker)
    {
        var cfg = _repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
        cfg.EncryptedApiKey = _protector.Protect("sk-unit-test");
        _repo.SaveProviderConfig(cfg);

        var factory = new AiProviderFactory([provider]);
        return new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with { StreamThrottleMs = 50 },
            foregroundChecker);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(predicate(), "Condition was not met before timeout.");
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

    private sealed class FakeStreamingProvider : IAiChatProvider
    {
        private AiStreamChunk[] _chunks;
        private int _delayMs;
        private readonly Action<int>? _onChunkYielded;

        public FakeStreamingProvider(AiStreamChunk[] chunks, int delayPerChunkMs, Action<int>? onChunkYielded = null)
        {
            _chunks = chunks;
            _delayMs = delayPerChunkMs;
            _onChunkYielded = onChunkYielded;
        }

        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public void SetNextChunks(AiStreamChunk[] chunks, int delayMs)
        {
            _chunks = chunks;
            _delayMs = delayMs;
        }

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var i = 0; i < _chunks.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_delayMs > 0)
                {
                    await Task.Delay(_delayMs, cancellationToken);
                }

                yield return _chunks[i];
                _onChunkYielded?.Invoke(i);
            }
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
            Task.FromResult(new ModelFetchResult(true, [AiModelInfo.InferMetadata("gpt-4.1-mini")], "OK"));
    }
}
