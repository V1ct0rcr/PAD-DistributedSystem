using System.Collections.Concurrent;
namespace ApiGateway.Services;
public sealed record CachedResponse(string Body, string ContentType, DateTimeOffset ExpiresAt, string ServedBy);
public sealed class ProxyCache
{
    private readonly ConcurrentDictionary<string,CachedResponse> _items = new();
    public bool TryGet(string key, out CachedResponse? value)
    {
        if (_items.TryGetValue(key, out var item) && item.ExpiresAt > DateTimeOffset.UtcNow) { value=item; return true; }
        _items.TryRemove(key, out _); value=null; return false;
    }
    public void Set(string key, CachedResponse response) => _items[key]=response;
    public void Clear() => _items.Clear();
    public int Count => _items.Count;
}
