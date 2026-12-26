using System;
using System.Collections.Generic;
using System.Threading;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Pages;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace ExtensionQuickAsk.Services;

/// <summary>
/// Bounded LRU registry of actively opened <see cref="ChatSessionPage"/> instances.
/// Never evicts actively streaming/pending sessions or the currently viewed session.
/// Evicted/replaced pages are deactivated (unsubscribed + render caches released) outside the lock
/// so lingering list/Dock handles transparently reactivate if clicked later; permanent disposal
/// occurs only when the registry itself is disposed at shutdown.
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

    /// <summary>
    /// Returns an already-active page without disturbing LRU order or triggering evictions, or
    /// creates a zero-subscription, zero-DB lazy <see cref="ChatSessionPage"/> handle that only
    /// activates and enters the LRU cache when opened via <see cref="ChatSessionPage.GetContent"/>.
    /// </summary>
    public ChatSessionPage GetLazyOrExisting(
        string sessionId,
        string? initialTitle = null,
        IconInfo? initialIcon = null)
    {
        lock (_lock)
        {
            if (!_disposed && _map.TryGetValue(sessionId, out var existingNode))
            {
                return existingNode.Value.Page;
            }
        }

        return ChatSessionPage.CreateLazy(_services, sessionId, initialTitle, initialIcon);
    }

    public ChatSessionPage? TryGet(string sessionId)
    {
        lock (_lock)
        {
            if (!_disposed && _map.TryGetValue(sessionId, out var existingNode))
            {
                return existingNode.Value.Page;
            }

            return null;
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
        var created = new ChatSessionPage(_services, sessionId, activateImmediately: true);
        List<ChatSessionPage>? toDeactivate = null;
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
                toDeactivate = [created];
            }
            else
            {
                var node = _lruList.AddFirst(new RegistryEntry(sessionId, created));
                _map[sessionId] = node;
                winner = created;
                toDeactivate = CollectEvictionsLocked();
            }
        }

        DeactivatePages(toDeactivate);
        DisposePages(toDispose);
        return winner;
    }

    public void RegisterOrReplace(string sessionId, ChatSessionPage page)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        List<ChatSessionPage>? toDeactivate = null;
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
                    toDeactivate = [oldPage];
                }

                MoveToFrontLocked(existingNode);
                AppendEvictionsLocked(ref toDeactivate);
            }
            else
            {
                var node = _lruList.AddFirst(new RegistryEntry(sessionId, page));
                _map[sessionId] = node;
                toDeactivate = CollectEvictionsLocked();
            }
        }

        DeactivatePages(toDeactivate);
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

        removed?.Deactivate();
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
        var pages = DrainAllLocked();
        DeactivatePages(pages);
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
        var pages = DrainAllLocked();
        DisposePages(pages);
    }

    private List<ChatSessionPage>? DrainAllLocked()
    {
        lock (_lock)
        {
            if (_map.Count == 0)
            {
                return null;
            }

            var pages = new List<ChatSessionPage>(_map.Count);
            foreach (var entry in _lruList)
            {
                pages.Add(entry.Page);
            }

            _map.Clear();
            _lruList.Clear();
            return pages;
        }
    }

    private void OnSessionUpdated(SessionUpdateInfo info)
    {
        if (info.IsContentDelta)
        {
            return;
        }

        List<ChatSessionPage>? toDeactivate;
        lock (_lock)
        {
            if (_disposed || _map.Count <= _maxInactivePages)
            {
                return;
            }

            toDeactivate = CollectEvictionsLocked();
        }

        DeactivatePages(toDeactivate);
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

    private static void DeactivatePages(List<ChatSessionPage>? pages)
    {
        if (pages is null)
        {
            return;
        }

        for (var i = 0; i < pages.Count; i++)
        {
            try
            {
                pages[i].Deactivate();
            }
            catch
            {
            }
        }
    }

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
