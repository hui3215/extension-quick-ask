using System;
using System.Collections.Concurrent;
using ExtensionQuickAsk.Pages;

namespace ExtensionQuickAsk.Services;

internal sealed partial class SessionPageRegistry : IDisposable
{
    private readonly AppServices _services;
    private readonly ConcurrentDictionary<string, ChatSessionPage> _pages = new(StringComparer.Ordinal);

    public SessionPageRegistry(AppServices services)
    {
        _services = services;
    }

    public ChatSessionPage GetOrCreate(string sessionId) =>
        _pages.GetOrAdd(sessionId, id => new ChatSessionPage(_services, id));

    public void RegisterOrReplace(string sessionId, ChatSessionPage page)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        _pages.AddOrUpdate(
            sessionId,
            page,
            (_, existing) =>
            {
                if (!ReferenceEquals(existing, page))
                {
                    existing.Dispose();
                }

                return page;
            });
    }

    public void Remove(string sessionId)
    {
        if (_pages.TryRemove(sessionId, out var page))
        {
            page.Dispose();
        }
    }

    public void ClearAll()
    {
        foreach (var key in _pages.Keys)
        {
            Remove(key);
        }
    }

    public void Dispose() => ClearAll();
}
