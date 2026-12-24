namespace ExtensionQuickAsk.Core.Charts;

/// <summary>
/// Bounded-concurrency (default 2 workers), LIFO-prioritized off-screen rendering queue (Spec §11.3 #16).
/// Ensures the most recent message's diagrams/formulas render first while honoring session cancellation.
/// </summary>
public sealed class DiagramRenderScheduler : IDisposable
{
    private readonly int _maxConcurrency;
    private readonly Lock _lock = new();
    private readonly LinkedList<WorkItem> _stack = new();
    private int _runningCount;
    private bool _disposed;

    public DiagramRenderScheduler(int maxConcurrency = 2)
    {
        _maxConcurrency = Math.Clamp(maxConcurrency, 1, 8);
    }

    public int PendingCount
    {
        get
        {
            lock (_lock)
            {
                return _stack.Count;
            }
        }
    }

    public Task<T> EnqueueAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var item = new WorkItem(
            async ct =>
            {
                try
                {
                    var result = await work(ct).ConfigureAwait(false);
                    tcs.TrySetResult(result);
                }
                catch (OperationCanceledException oce)
                {
                    tcs.TrySetCanceled(oce.CancellationToken.IsCancellationRequested ? oce.CancellationToken : ct);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            },
            () => tcs.TrySetCanceled(cancellationToken),
            cancellationToken);

        LinkedListNode<WorkItem>? node = null;
        lock (_lock)
        {
            if (_disposed)
            {
                return Task.FromCanceled<T>(new CancellationToken(canceled: true));
            }

            // LIFO: latest submitted job gets pushed to front so newest message renders first
            node = _stack.AddFirst(item);
            TryPumpLocked();
        }

        if (cancellationToken.CanBeCanceled && node is not null)
        {
            item.Registration = cancellationToken.Register(() => CancelQueuedNode(node));
        }

        return tcs.Task;
    }

    public void Dispose()
    {
        List<WorkItem> cancelled;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            cancelled = [.. _stack];
            _stack.Clear();
        }

        foreach (var item in cancelled)
        {
            item.Registration.Dispose();
            item.CancelCallback();
        }
    }

    private void CancelQueuedNode(LinkedListNode<WorkItem> node)
    {
        WorkItem? cancelled = null;
        lock (_lock)
        {
            if (node.List == _stack)
            {
                _stack.Remove(node);
                cancelled = node.Value;
            }
        }

        if (cancelled is not null)
        {
            cancelled.Registration.Dispose();
            cancelled.CancelCallback();
        }
    }

    private void TryPumpLocked()
    {
        while (!_disposed && _runningCount < _maxConcurrency && _stack.First is not null)
        {
            var node = _stack.First;
            _stack.RemoveFirst();
            var item = node.Value;
            item.Registration.Dispose();

            if (item.Token.IsCancellationRequested)
            {
                item.CancelCallback();
                continue;
            }

            _runningCount++;
            _ = Task.Run(() => ExecuteItemAsync(item));
        }
    }

    private async Task ExecuteItemAsync(WorkItem item)
    {
        try
        {
            await item.Execute(item.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                _runningCount--;
                TryPumpLocked();
            }
        }
    }

    private sealed class WorkItem(
        Func<CancellationToken, Task> execute,
        Action cancelCallback,
        CancellationToken token)
    {
        public Func<CancellationToken, Task> Execute { get; } = execute;

        public Action CancelCallback { get; } = cancelCallback;

        public CancellationToken Token { get; } = token;

        public CancellationTokenRegistration Registration { get; set; }
    }
}
