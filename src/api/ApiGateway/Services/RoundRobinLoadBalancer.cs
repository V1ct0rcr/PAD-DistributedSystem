namespace ApiGateway.Services;

public sealed class RoundRobinLoadBalancer
{
    private readonly string[] _servers;
    private int _counter = -1;
    public RoundRobinLoadBalancer(IEnumerable<string> servers) => _servers = servers.ToArray();
    public IReadOnlyList<string> Servers => _servers;
    public string Next()
    {
        if (_servers.Length == 0) throw new InvalidOperationException("No backends configured.");
        var i = (uint)Interlocked.Increment(ref _counter) % (uint)_servers.Length;
        return _servers[i];
    }
}
