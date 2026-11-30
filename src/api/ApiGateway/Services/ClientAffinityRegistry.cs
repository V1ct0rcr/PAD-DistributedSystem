using System.Collections.Concurrent;
namespace ApiGateway.Services;
public sealed class ClientAffinityRegistry
{
    private readonly ConcurrentDictionary<string,string> _routes = new();
    public string GetOrAssign(string clientId, Func<string> choose) => _routes.GetOrAdd(clientId, _ => choose());
    public IReadOnlyDictionary<string,string> Snapshot() => _routes;
}
