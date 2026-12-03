using System.Collections.Concurrent;

namespace ApiGateway.Services;

public sealed record CachedResponse(
    string Body,
    string ContentType,
    DateTimeOffset ExpiresAt,
    string ServedBy,
    string? ETag=null,
    string? LastModified=null,
    long Generation=0);

public sealed class ProxyCache
{
    private readonly ConcurrentDictionary<string,CachedResponse> _items=new();
    private readonly int _maxEntries;
    private long _generation;

    public ProxyCache(int maxEntries=500) => _maxEntries=maxEntries;

    public long CaptureGeneration()=>Interlocked.Read(ref _generation);

    public bool TryGet(string key,out CachedResponse? value)
    {
        if(_items.TryGetValue(key,out var item)&&item.ExpiresAt>DateTimeOffset.UtcNow)
        {
            value=item;
            return true;
        }
        _items.TryRemove(key,out _);
        value=null;
        return false;
    }

    public void Set(string key,CachedResponse response) => SetIfGeneration(key,response,CaptureGeneration());

    public bool SetIfGeneration(string key,CachedResponse response,long generation)
    {
        if(generation!=CaptureGeneration()) return false;
        if(_items.Count>=_maxEntries)
        {
            foreach(var old in _items.OrderBy(x=>x.Value.ExpiresAt).Take(Math.Max(1,_maxEntries/10)).ToArray())
                _items.TryRemove(old.Key,out _);
        }

        _items[key]=response with{Generation=generation};
        return generation==CaptureGeneration();
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _items.Clear();
    }

    public int Count=>_items.Count;
}
