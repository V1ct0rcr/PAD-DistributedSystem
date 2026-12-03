using System.Collections.Concurrent;

namespace ApiGateway.Services;

public sealed record AffinityEntry(string Backend,DateTimeOffset LastSeen);

public sealed class ClientAffinityRegistry
{
    private readonly ConcurrentDictionary<string,AffinityEntry> _routes=new();
    private readonly int _maxEntries;
    private readonly TimeSpan _ttl;

    public ClientAffinityRegistry(int maxEntries=1000,int ttlMinutes=30)
    {
        _maxEntries=maxEntries;
        _ttl=TimeSpan.FromMinutes(ttlMinutes);
    }

    public string GetOrAssign(string clientId,Func<string> choose)
    {
        CleanupIfNeeded();
        var now=DateTimeOffset.UtcNow;
        var entry=_routes.AddOrUpdate(
            clientId,
            _=>new AffinityEntry(choose(),now),
            (_,old)=>old.LastSeen+_ttl<now ? new AffinityEntry(choose(),now) : old with{LastSeen=now});
        return entry.Backend;
    }

    public IReadOnlyDictionary<string,string> Snapshot() =>
        _routes.ToDictionary(x=>x.Key,x=>x.Value.Backend);

    private void CleanupIfNeeded()
    {
        if(_routes.Count<_maxEntries) return;
        var now=DateTimeOffset.UtcNow;
        foreach(var item in _routes.Where(x=>x.Value.LastSeen+_ttl<now).ToArray())
            _routes.TryRemove(item.Key,out _);

        if(_routes.Count<_maxEntries) return;
        foreach(var item in _routes.OrderBy(x=>x.Value.LastSeen).Take(Math.Max(1,_maxEntries/10)).ToArray())
            _routes.TryRemove(item.Key,out _);
    }
}
