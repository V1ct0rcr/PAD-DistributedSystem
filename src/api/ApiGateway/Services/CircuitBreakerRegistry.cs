using System.Collections.Concurrent;
namespace ApiGateway.Services;
public sealed class CircuitState
{
    public int Failures;
    public DateTimeOffset? OpenUntil;
}
public sealed class CircuitBreakerRegistry
{
    private readonly ConcurrentDictionary<string,CircuitState> _states = new();
    private readonly int _threshold;
    private readonly TimeSpan _openDuration;
    public CircuitBreakerRegistry(int threshold = 3, int openSeconds = 10) { _threshold=threshold; _openDuration=TimeSpan.FromSeconds(openSeconds); }
    public bool CanExecute(string backend)
    {
        var s=_states.GetOrAdd(backend,_=>new CircuitState());
        if (s.OpenUntil is null) return true;
        if (s.OpenUntil <= DateTimeOffset.UtcNow) { s.OpenUntil=null; s.Failures=0; return true; }
        return false;
    }
    public void Success(string backend) { var s=_states.GetOrAdd(backend,_=>new CircuitState()); s.Failures=0; s.OpenUntil=null; }
    public void Failure(string backend)
    {
        var s=_states.GetOrAdd(backend,_=>new CircuitState());
        var n=Interlocked.Increment(ref s.Failures);
        if (n >= _threshold) s.OpenUntil=DateTimeOffset.UtcNow.Add(_openDuration);
    }
    public object Snapshot() => _states.ToDictionary(x=>x.Key,x=>new { x.Value.Failures, x.Value.OpenUntil });
}
