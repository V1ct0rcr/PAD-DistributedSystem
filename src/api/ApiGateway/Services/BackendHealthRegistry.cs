using System.Collections.Concurrent;

namespace ApiGateway.Services;

public sealed class BackendHealthRegistry
{
    private readonly ConcurrentDictionary<string,bool> _health=new();

    public BackendHealthRegistry(IEnumerable<string> backends)
    {
        foreach(var backend in backends) _health[backend]=true;
    }

    public bool IsHealthy(string backend) => !_health.TryGetValue(backend,out var healthy) || healthy;
    public void Set(string backend,bool healthy) => _health[backend]=healthy;
    public IReadOnlyDictionary<string,bool> Snapshot() => _health;
}
