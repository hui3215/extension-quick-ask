using System.Collections.Concurrent;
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
        manager.BackgroundNotificationRequested += args => Volatile.Write(ref notification, args);

        var session = manager.CreateQuickSessionAndSend("请后台帮我总结一下");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id) && Volatile.Read(ref notification) is not null, 3000);

        var saved = _repo.GetSession(session.Id)!;
        Assert.Equal(SessionRunStatus.CompletedUnread, saved.Status);
        Assert.Equal(1, saved.UnreadCount);
        var receivedNotification = Volatile.Read(ref notification);
        Assert.NotNull(receivedNotification);
        Assert.Equal(session.Id, receivedNotification!.SessionId);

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

    [Fact]
    public async Task EditLastTurnAndRegenerate_ReplacesTurnUpdatesTitleAndReusesPersistedImage()
    {
        var tempAttachDir = Path.Combine(Path.GetTempPath(), $"quickask_att_{Guid.NewGuid():N}");
        try
        {
            var attachmentStorage = new AttachmentStorageService(tempAttachDir);
            var capturedRequests = new List<AiChatRequest>();
            var fakeProvider = new FakeStreamingProvider(
                [new AiStreamChunk(AiChunkKind.Content, "首版回答")],
                delayPerChunkMs: 5,
                onRequestCaptured: req => capturedRequests.Add(req));

            using var manager = CreateManager(fakeProvider, () => true, attachmentStorage: attachmentStorage);
            var pngBase64 = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 });
            var img = new ChatAttachment("screen.png", "image/png", IsImage: true, Base64Data: pngBase64, SizeBytes: 8);

            var session = manager.CreateQuickSessionAndSend("第一版模糊提问", attachments: [img]);
            await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

            var originalUser = _repo.GetLastMessage(session.Id, ChatMessageRole.User)!;
            Assert.False(string.IsNullOrWhiteSpace(originalUser.AttachmentsJson));

            // Edit last turn without passing new attachments -> must reuse persisted image on disk
            fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "修正后的精准回答")], delayMs: 5);
            Assert.True(manager.EditLastTurnAndRegenerate(session.Id, "精确限定条件后的提问"));
            await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

            var updatedSession = _repo.GetSession(session.Id)!;
            var updatedUser = _repo.GetLastMessage(session.Id, ChatMessageRole.User)!;
            var updatedAssistant = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;

            Assert.Equal(1, updatedUser.TurnIndex);
            Assert.Equal(1, updatedAssistant.TurnIndex);
            Assert.Contains("精确限定条件后的提问", updatedUser.Content, StringComparison.Ordinal);
            Assert.Equal("修正后的精准回答", updatedAssistant.Content);
            Assert.Contains("精确限定条件后的提问", updatedSession.Title, StringComparison.Ordinal);

            // Second request must still include the persisted image attachment
            Assert.Equal(2, capturedRequests.Count);
            var secondUserMsg = capturedRequests[1].Messages.Last(m => m.Role == ChatMessageRole.User);
            Assert.NotNull(secondUserMsg.Attachments);
            Assert.Single(secondUserMsg.Attachments!);
            Assert.Equal("image/png", secondUserMsg.Attachments![0].MimeType);
            Assert.Equal(pngBase64, secondUserMsg.Attachments![0].Base64Data);
        }
        finally
        {
            if (Directory.Exists(tempAttachDir))
            {
                Directory.Delete(tempAttachDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CompressContextWithSummaryAsync_CreatesSummaryAndInjectsIntoSubsequentTurn()
    {
        var capturedRequests = new List<AiChatRequest>();
        var fakeProvider = new FakeStreamingProvider(
            [new AiStreamChunk(AiChunkKind.Content, "第一轮回答内容")],
            delayPerChunkMs: 5,
            onRequestCaptured: req => capturedRequests.Add(req));

        using var manager = CreateManager(fakeProvider, () => true);
        var session = manager.CreateQuickSessionAndSend("我们决定使用 .NET 10 与 SQLite WAL");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        // Compress history
        fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "核心结论：项目采用 .NET 10 + SQLite WAL 架构。")], delayMs: 5);
        var (ok, message) = await manager.CompressContextWithSummaryAsync(session.Id, CancellationToken.None);
        Assert.True(ok, message);

        var refreshed = _repo.GetSession(session.Id)!;
        Assert.True(refreshed.ContextBoundaryId > 0);

        // Next turn must inject the compressed summary into SystemPrompt and NOT resend old pre-boundary user turn
        fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "基于摘要的下一步建议")], delayMs: 5);
        manager.StartPrompt(session.Id, "接下来怎么设计索引？");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var nextReq = capturedRequests[^1];
        Assert.Contains("核心结论：项目采用 .NET 10 + SQLite WAL 架构。", nextReq.SystemPrompt ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(nextReq.Messages, m => m.Content.Contains("第一轮回答内容", StringComparison.Ordinal));
        Assert.Contains(nextReq.Messages, m => m.Content.Contains("接下来怎么设计索引？", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RealTokenUsage_PersistsToDatabase_AndComputesContextCapacityRatio()
    {
        var fakeProvider = new FakeStreamingProvider(
            [
                new AiStreamChunk(AiChunkKind.Content, "详细分析结果"),
                new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 85_000, OutputTokens: 1_200, CachedTokens: 10_000),
            ],
            delayPerChunkMs: 5);

        using var manager = CreateManager(fakeProvider, () => true);
        var session = manager.CreateQuickSessionAndSend("请分析整份架构文档");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var assistantMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(85_000, assistantMsg.InputTokens);
        Assert.Equal(1_200, assistantMsg.OutputTokens);
        Assert.Equal(10_000, assistantMsg.CachedTokens);

        var ctxMessages = _repo.GetMessagesForContext(session.Id, 0, 10);
        var stats = ContextWindowBuilder.ComputeStats(session, ctxMessages, GlobalChatSettings.Default, modelContextWindowTokens: 100_000);
        Assert.Equal(85_000, stats.RealLastInputTokens);
        Assert.Equal(1_200, stats.RealLastOutputTokens);
        Assert.Equal(10_000, stats.CachedTokens);
        Assert.True(stats.UsageRatio >= 0.85);
        Assert.True(stats.IsNearCapacity);
    }

    [Fact]
    public async Task NotificationMode_ErrorsOnlyAndMuted_FiltersBackgroundNotifications()
    {
        var notifications = new ConcurrentQueue<BackgroundNotificationInfo>();
        var currentSettings = GlobalChatSettings.Default with
        {
            StreamThrottleMs = 50,
            NotificationMode = DesktopNotificationMode.ErrorsOnly,
        };

        var fakeProvider = new FakeStreamingProvider([new AiStreamChunk(AiChunkKind.Content, "正常完成")], delayPerChunkMs: 5);
        using var manager = CreateManager(fakeProvider, () => false, settingsAccessor: () => currentSettings);
        manager.BackgroundNotificationRequested += n => notifications.Enqueue(n);

        // Normal completion suppressed under ErrorsOnly
        var s1 = manager.CreateQuickSessionAndSend("普通后台任务");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s1.Id), 3000);
        Assert.Empty(notifications);

        // Error triggers notification under ErrorsOnly
        fakeProvider.SetNextError(new AiProviderException("模拟 503 服务不可用"));
        var s2 = manager.CreateQuickSessionAndSend("异常后台任务");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s2.Id) && !notifications.IsEmpty, 3000);
        var errorNotification = Assert.Single(notifications);
        Assert.Equal(SessionRunStatus.Error, errorNotification.Status);

        // Muted suppresses even errors
        notifications.Clear();
        currentSettings = currentSettings with { NotificationMode = DesktopNotificationMode.Muted };
        fakeProvider.SetNextError(new AiProviderException("静音模式下异常"));
        var s3 = manager.CreateQuickSessionAndSend("静音异常任务");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s3.Id), 3000);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ContinueGeneration_AllowsResumingMidStreamErrorWithPartialContentOrReasoning_AndRejectsEmptyError()
    {
        // 1. Mid-stream error after emitting partial content -> ContinueGeneration must resume cleanly
        var fakeProvider = new FakeStreamingProvider(
            [new AiStreamChunk(AiChunkKind.Content, "已输出的前半段答案，")],
            delayPerChunkMs: 5,
            errorAfterChunks: new AiProviderException("模拟流式空闲超时"));

        using var manager = CreateManager(fakeProvider, () => true);
        var session = manager.CreateSession();
        manager.MarkSessionViewing(session.Id);
        manager.StartPrompt(session.Id, "写一段完整总结");
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var erroredMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Error, erroredMsg.Status);
        Assert.Equal("已输出的前半段答案，", erroredMsg.Content);
        Assert.False(string.IsNullOrWhiteSpace(erroredMsg.ErrorMessage));

        fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "这是续传补全的后半段。")], delayMs: 5);
        Assert.True(manager.ContinueGeneration(session.Id));
        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var resumedMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, resumedMsg.Status);
        Assert.Null(resumedMsg.ErrorMessage);
        Assert.Equal("已输出的前半段答案，这是续传补全的后半段。", resumedMsg.Content);

        // 2. Mid-stream error with only partial reasoning content -> ContinueGeneration allowed
        var s2 = manager.CreateSession();
        manager.MarkSessionViewing(s2.Id);
        fakeProvider.SetNextChunksWithTrailingError(
            [new AiStreamChunk(AiChunkKind.Reasoning, "初步思考链步骤1...")],
            new AiProviderException("思考阶段断流"),
            delayMs: 5);
        manager.StartPrompt(s2.Id, "推导一个结论");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s2.Id), 3000);

        var reasoningErrMsg = _repo.GetLastMessage(s2.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Error, reasoningErrMsg.Status);
        Assert.Equal(string.Empty, reasoningErrMsg.Content);
        Assert.Equal("初步思考链步骤1...", reasoningErrMsg.ReasoningContent);

        fakeProvider.SetNextChunks([new AiStreamChunk(AiChunkKind.Content, "最终推导结论。")], delayMs: 5);
        Assert.True(manager.ContinueGeneration(s2.Id));
        await WaitUntilAsync(() => !manager.IsSessionRunning(s2.Id), 3000);

        var resumedReasoningMsg = _repo.GetLastMessage(s2.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, resumedReasoningMsg.Status);
        Assert.Equal("最终推导结论。", resumedReasoningMsg.Content);
        Assert.Equal("初步思考链步骤1...", resumedReasoningMsg.ReasoningContent);

        // 3. Error before emitting any content or reasoning -> ContinueGeneration must return false
        var s3 = manager.CreateSession();
        fakeProvider.SetNextError(new AiProviderException("401 未授权"));
        manager.StartPrompt(s3.Id, "失败请求");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s3.Id), 3000);

        var emptyErrMsg = _repo.GetLastMessage(s3.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Error, emptyErrMsg.Status);
        Assert.False(manager.ContinueGeneration(s3.Id));
    }

    [Fact]
    public async Task ChatTaskManager_InjectsImageHintConditionally_NotOnPlainTextQueriesWithoutWebTools()
    {
        var capturedRequests = new List<AiChatRequest>();
        var fakeProvider = new FakeStreamingProvider(
            [new AiStreamChunk(AiChunkKind.Content, "ok")],
            delayPerChunkMs: 5,
            onRequestCaptured: req => capturedRequests.Add(req));

        var webEnabled = false;
        using var manager = CreateManager(
            fakeProvider,
            () => true,
            settingsAccessor: () => GlobalChatSettings.Default with
            {
                StreamThrottleMs = 50,
                EnableWebSearchToolsInChat = webEnabled,
                EnableTodoToolsInChat = false,
            });

        // 1. Plain English coding prompt without web search -> NO Images & Web Citations reference injected
        var s1 = manager.CreateSession(useWebSearch: false);
        manager.StartPrompt(s1.Id, "Explain quicksort complexity in Rust");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s1.Id), 3000);
        Assert.DoesNotContain("### Reference: Images & Web Citations", capturedRequests[^1].SystemPrompt ?? string.Empty, StringComparison.Ordinal);

        // 2. Image-intent prompt without web search -> Built-in Images & Web Citations reference IS injected
        manager.StartPrompt(s1.Id, "请用 SVG 画一张系统架构图");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s1.Id), 3000);
        Assert.Contains("### Reference: Images & Web Citations", capturedRequests[^1].SystemPrompt ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("data:image", capturedRequests[^1].SystemPrompt ?? string.Empty, StringComparison.Ordinal);

        // 3. Session with active web tools -> Built-in Images & Web Citations reference IS injected
        webEnabled = true;
        var s2 = manager.CreateSession(useWebSearch: true);
        manager.StartPrompt(s2.Id, "最新 .NET 10 发布说明");
        await WaitUntilAsync(() => !manager.IsSessionRunning(s2.Id), 3000);
        Assert.Contains("### Reference: Images & Web Citations", capturedRequests[^1].SystemPrompt ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Web Search Citations", capturedRequests[^1].SystemPrompt ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContinueGeneration_CanContinueSessionAndConcurrentCallsLaunchOnlySingleTask()
    {
        var providerInvocations = 0;
        var fakeProvider = new FakeStreamingProvider(
            [new AiStreamChunk(AiChunkKind.Content, "已输出片段")],
            delayPerChunkMs: 10,
            onRequestCaptured: _ => Interlocked.Increment(ref providerInvocations),
            errorAfterChunks: new AiProviderException("流式响应空闲超时"));

        using var manager = CreateManager(fakeProvider, () => true);

        // 1. Session ends in Error with partial content -> CanContinueSession must be true
        var partialErrSession = manager.CreateSession();
        manager.StartPrompt(partialErrSession.Id, "请生成长报告");
        await WaitUntilAsync(() => !manager.IsSessionRunning(partialErrSession.Id), 3000);
        Assert.True(manager.CanContinueSession(partialErrSession.Id));

        // 2. Session ends in Error with NO content/reasoning -> CanContinueSession must be false
        var emptyErrSession = manager.CreateSession();
        fakeProvider.SetNextError(new AiProviderException("401 未授权"));
        manager.StartPrompt(emptyErrSession.Id, "空失败");
        await WaitUntilAsync(() => !manager.IsSessionRunning(emptyErrSession.Id), 3000);
        Assert.False(manager.CanContinueSession(emptyErrSession.Id));

        // 3. Concurrent ContinueGeneration calls on partialErrSession must atomically launch EXACTLY ONE stream
        Interlocked.Exchange(ref providerInvocations, 0);
        fakeProvider.SetNextChunks(
            [
                new AiStreamChunk(AiChunkKind.Content, "·续写A"),
                new AiStreamChunk(AiChunkKind.Content, "·续写B"),
            ],
            delayMs: 80);

        using var startGate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() =>
            {
                startGate.Wait();
                return manager.ContinueGeneration(partialErrSession.Id);
            }))
            .ToArray();

        startGate.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(7, results.Count(r => !r));
        Assert.False(manager.CanContinueSession(partialErrSession.Id)); // False while running

        await WaitUntilAsync(() => !manager.IsSessionRunning(partialErrSession.Id), 4000);

        Assert.Equal(1, Volatile.Read(ref providerInvocations));
        Assert.False(manager.CanContinueSession(partialErrSession.Id)); // False once Complete
        var finalMsg = _repo.GetLastMessage(partialErrSession.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, finalMsg.Status);
        Assert.Equal("已输出片段·续写A·续写B", finalMsg.Content);
    }

    [Fact]
    public async Task MarkSessionDismissed_FiresSessionDismissedOnce_AndAllowsCompletionNotificationWhileHostForeground()
    {
        var fakeProvider = new FakeStreamingProvider(
            [new AiStreamChunk(AiChunkKind.Content, "后台生成完毕的回复内容")],
            delayPerChunkMs: 60);

        // Host window stays foreground (e.g., user backed out to CmdPal Home or another extension)
        using var manager = CreateManager(fakeProvider, foregroundChecker: () => true);
        var dismissedIds = new List<string?>();
        BackgroundNotificationInfo? notification = null;
        manager.SessionDismissed += id => dismissedIds.Add(id);
        manager.BackgroundNotificationRequested += info => Volatile.Write(ref notification, info);

        var session = manager.CreateSession(title: "切换回首页测试");
        manager.MarkSessionViewing(session.Id);
        Assert.Equal(session.Id, manager.CurrentlyViewingSessionId);

        // Dismissing a different session ID must NOT clear the active viewing session
        manager.MarkSessionDismissed("other-session-id");
        Assert.Equal(session.Id, manager.CurrentlyViewingSessionId);
        Assert.Empty(dismissedIds);

        manager.StartPrompt(session.Id, "异步生成一条长回复");

        // Auto-deactivation or navigation away dismisses the session while streaming
        manager.MarkSessionDismissed(session.Id);
        manager.MarkSessionDismissed(session.Id); // idempotent second call
        Assert.Null(manager.CurrentlyViewingSessionId);
        Assert.Single(dismissedIds);
        Assert.Equal(session.Id, dismissedIds[0]);

        await WaitUntilAsync(() => !manager.IsSessionRunning(session.Id), 3000);

        var completed = _repo.GetSession(session.Id)!;
        Assert.Equal(SessionRunStatus.CompletedUnread, completed.Status);
        Assert.Equal(1, completed.UnreadCount);
        var received = Volatile.Read(ref notification);
        Assert.NotNull(received);
        Assert.Equal(session.Id, received!.SessionId);
    }

    private ChatTaskManager CreateManager(
        IAiChatProvider provider,
        Func<bool> foregroundChecker,
        Func<GlobalChatSettings>? settingsAccessor = null,
        AttachmentStorageService? attachmentStorage = null)
    {
        var cfg = _repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
        cfg.EncryptedApiKey = _protector.Protect("sk-unit-test");
        _repo.SaveProviderConfig(cfg);

        var factory = new AiProviderFactory([provider]);
        return new ChatTaskManager(
            _repo,
            _protector,
            factory,
            settingsAccessor ?? (() => GlobalChatSettings.Default with { StreamThrottleMs = 50 }),
            foregroundChecker,
            attachmentStorage);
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
        private Exception? _nextError;
        private Exception? _errorAfterChunks;
        private readonly Action<int>? _onChunkYielded;
        private readonly Action<AiChatRequest>? _onRequestCaptured;

        public FakeStreamingProvider(
            AiStreamChunk[] chunks,
            int delayPerChunkMs,
            Action<int>? onChunkYielded = null,
            Action<AiChatRequest>? onRequestCaptured = null,
            Exception? errorAfterChunks = null)
        {
            _chunks = chunks;
            _delayMs = delayPerChunkMs;
            _onChunkYielded = onChunkYielded;
            _onRequestCaptured = onRequestCaptured;
            _errorAfterChunks = errorAfterChunks;
        }

        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public void SetNextChunks(AiStreamChunk[] chunks, int delayMs)
        {
            _nextError = null;
            _errorAfterChunks = null;
            _chunks = chunks;
            _delayMs = delayMs;
        }

        public void SetNextChunksWithTrailingError(AiStreamChunk[] chunks, Exception errorAfterChunks, int delayMs)
        {
            _nextError = null;
            _chunks = chunks;
            _errorAfterChunks = errorAfterChunks;
            _delayMs = delayMs;
        }

        public void SetNextError(Exception error)
        {
            _errorAfterChunks = null;
            _nextError = error;
        }

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            _onRequestCaptured?.Invoke(request);

            if (_nextError is not null)
            {
                var err = _nextError;
                _nextError = null;
                throw err;
            }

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

            if (_errorAfterChunks is not null)
            {
                var trailingErr = _errorAfterChunks;
                _errorAfterChunks = null;
                throw trailingErr;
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
