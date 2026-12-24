using System;
using System.Collections.Generic;
using System.Threading;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Pages;

namespace ExtensionQuickAsk.Services;

/// <summary>
/// Bounded LRU registry of <see cref="ChatSessionPage"/> instances.
/// Never evicts actively streaming/pending sessions or the currently viewed session;
/// disposes evicted pages cleanly outside the lock so all event subscriptions are unbound.
/// </summary>
internal sealed partial class SessionPageRegistry : IDisposable
{
    public const int DefaultMaxInactivePages = 32;

    private readonly AppServices _services;
    private readonly int _maxInactivePages;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, LinkedListNode<RegistryEntry>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<RegistryEntry> _lruList = new();
    private bool _disposed;

    public SessionPageRegistry(AppServices services, int maxInactivePages = DefaultMaxInactivePages)
    {
        _services = services;
        _maxInactivePages = Math.Max(4, maxInactivePages);
        _services.TaskManager.SessionUpdated += OnSessionUpdated;
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _map.Count;
            }
        }
    }

    public ChatSessionPage GetOrCreate(string sessionId)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(sessionId, out var existingNode))
            {
                MoveToFrontLocked(existingNode);
                return existingNode.Value.Page;
            }
        }

        // Construct outside _lock to avoid lock-order inversions during initial view refresh
        var created = new ChatSessionPage(_services, sessionId);
        List<ChatSessionPage>? toDispose = null;
        ChatSessionPage winner;

        lock (_lock)
        {
            if (_disposed)
            {
                toDispose = [created];
                winner = created;
            }
            else if (_map.TryGetValue(sessionId, out var racedNode))
            {
                MoveToFrontLocked(racedNode);
                winner = racedNode.Value.Page;
                toDispose = [created];
            }
            else
            {
                var node = _lruList.AddFirst(new RegistryEntry(sessionId, created));
                _map[sessionId] = node;
                winner = created;
                toDispose = CollectEvictionsLocked();
            }
        }

        DisposePages(toDispose);
        return winner;
    }

    public void RegisterOrReplace(string sessionId, ChatSessionPage page)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        List<ChatSessionPage>? toDispose = null;
        lock (_lock)
        {
            if (_disposed)
            {
                toDispose = [page];
            }
            else if (_map.TryGetValue(sessionId, out var existingNode))
            {
                var oldPage = existingNode.Value.Page;
                if (!ReferenceEquals(oldPage, page))
                {
                    existingNode.Value = new RegistryEntry(sessionId, page);
                    toDispose = [oldPage];
                }

                MoveToFrontLocked(existingNode);
                AppendEvictionsLocked(ref toDispose);
            }
            else
            {
                var node = _lruList.AddFirst(new RegistryEntry(sessionId, page));
                _map[sessionId] = node;
                toDispose = CollectEvictionsLocked();
            }
        }

        DisposePages(toDispose);
    }

    public void Remove(string sessionId)
    {
        ChatSessionPage? removed = null;
        lock (_lock)
        {
            if (_map.Remove(sessionId, out var node))
            {
                _lruList.Remove(node);
                removed = node.Value.Page;
            }
        }

        removed?.Dispose();
    }

    public void RefreshAllForLanguageChange()
    {
        List<ChatSessionPage> pages;
        lock (_lock)
        {
            if (_disposed || _map.Count == 0)
            {
                return;
            }

            pages = new List<ChatSessionPage>(_map.Count);
            foreach (var entry in _lruList)
            {
                pages.Add(entry.Page);
            }
        }

        for (var i = 0; i < pages.Count; i++)
        {
            try
            {
                pages[i].RefreshForLanguageChange();
            }
            catch
            {
                // Keep refreshing remaining cached pages even if one fails
            }
        }
    }

    public void RefreshAllForRenderSettingsChange()
    {
        List<ChatSessionPage> pages;
        lock (_lock)
        {
            if (_disposed || _map.Count == 0)
            {
                return;
            }

            pages = new List<ChatSessionPage>(_map.Count);
            foreach (var entry in _lruList)
            {
                pages.Add(entry.Page);
            }
        }

        for (var i = 0; i < pages.Count; i++)
        {
            try
            {
                pages[i].RefreshForRenderSettingsChange();
            }
            catch
            {
                // Keep refreshing remaining cached pages even if one fails
            }
        }
    }

    public void ClearAll()
    {
        List<ChatSessionPage> pages;
        lock (_lock)
        {
            if (_map.Count == 0)
            {
                return;
            }

            pages = new List<ChatSessionPage>(_map.Count);
            foreach (var entry in _lruList)
            {
                pages.Add(entry.Page);
            }

            _map.Clear();
            _lruList.Clear();
        }

        DisposePages(pages);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _services.TaskManager.SessionUpdated -= OnSessionUpdated;
        ClearAll();
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (info.IsContentDelta)
        {
            return;
        }

        List<ChatSessionPage>? toDispose;
        lock (_lock)
        {
            if (_disposed || _map.Count <= _maxInactivePages)
            {
                return;
            }

            toDispose = CollectEvictionsLocked();
        }

        DisposePages(toDispose);
    }

    private void MoveToFrontLocked(LinkedListNode<RegistryEntry> node)
    {
        if (!ReferenceEquals(_lruList.First, node))
        {
            _lruList.Remove(node);
            _lruList.AddFirst(node);
        }
    }

    private void AppendEvictionsLocked(ref List<ChatSessionPage>? target)
    {
        var evicted = CollectEvictionsLocked();
        if (evicted is null)
        {
            return;
        }

        if (target is null)
        {
            target = evicted;
        }
        else
        {
            target.AddRange(evicted);
        }
    }

    private List<ChatSessionPage>? CollectEvictionsLocked()
    {
        if (_map.Count <= _maxInactivePages)
        {
            return null;
        }

        // Count inactive (evictable) pages while strictly protecting active/streaming and currently viewed sessions
        var inactiveCount = 0;
        for (var node = _lruList.First; node is not null; node = node.Next)
        {
            if (!IsProtectedSession(node.Value.SessionId))
            {
                inactiveCount++;
            }
        }

        if (inactiveCount <= _maxInactivePages)
        {
            return null;
        }

        var toEvict = new List<ChatSessionPage>(inactiveCount - _maxInactivePages);
        var current = _lruList.Last;
        while (current is not null && inactiveCount > _maxInactivePages)
        {
            var prev = current.Previous;
            var entry = current.Value;
            if (!IsProtectedSession(entry.SessionId))
            {
                _lruList.Remove(current);
                _map.Remove(entry.SessionId);
                toEvict.Add(entry.Page);
                inactiveCount--;
            }

            current = prev;
        }

        return toEvict.Count > 0 ? toEvict : null;
    }

    private bool IsProtectedSession(string sessionId) =>
        _services.TaskManager.IsSessionRunning(sessionId) ||
        string.Equals(_services.TaskManager.CurrentlyViewingSessionId, sessionId, StringComparison.Ordinal);

    private static void DisposePages(List<ChatSessionPage>? pages)
    {
        if (pages is null)
        {
            return;
        }

        for (var i = 0; i < pages.Count; i++)
        {
            try
            {
                pages[i].Dispose();
            }
            catch
            {
            }
        }
    }

    private readonly record struct RegistryEntry(string SessionId, ChatSessionPage Page);
}
