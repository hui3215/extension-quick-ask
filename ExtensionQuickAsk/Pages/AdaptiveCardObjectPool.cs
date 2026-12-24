using System;
using System.Collections.Generic;
using Microsoft.CommandPalette.Extensions;

namespace ExtensionQuickAsk.Pages;

/// <summary>
/// Bounded LRU pool of rendered <see cref="IContent"/> card instances keyed by
/// content hash + theme + feature flags signature (Spec §11.1 #1).
/// Preserves exact object references for unchanged blocks across page refreshes to minimize
/// CmdPal redraw flicker and scroll resets.
/// </summary>
internal sealed class AdaptiveCardObjectPool
{
    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<PoolEntry>> _map = new(StringComparer.Ordinal);
    private readonly LinkedList<PoolEntry> _lru = new();

    public AdaptiveCardObjectPool(int capacity = 128)
    {
        _capacity = Math.Max(16, capacity);
    }

    public int Count => _map.Count;

    public IContent GetOrAdd(string key, Func<IContent> factory)
    {
        if (_map.TryGetValue(key, out var existing))
        {
            if (!ReferenceEquals(_lru.First, existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
            }

            return existing.Value.Content;
        }

        var created = factory();
        var node = _lru.AddFirst(new PoolEntry(key, created));
        _map[key] = node;

        while (_map.Count > _capacity && _lru.Last is not null)
        {
            var victim = _lru.Last;
            _lru.RemoveLast();
            _map.Remove(victim.Value.Key);
        }

        return created;
    }

    public void Clear()
    {
        _map.Clear();
        _lru.Clear();
    }

    private readonly record struct PoolEntry(string Key, IContent Content);
}
