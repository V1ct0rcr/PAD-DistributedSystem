using System.Collections.Concurrent;

namespace ApiGateway.Services;

public enum CircuitMode { Closed, Open, HalfOpen }

public sealed class CircuitState
{
    public readonly object Gate=new();
    public int Failures;
    public DateTimeOffset? OpenUntil;
    public CircuitMode Mode=CircuitMode.Closed;
    public bool HalfOpenProbeInProgress;
}

public sealed class CircuitBreakerRegistry
{
    private readonly ConcurrentDictionary<string,CircuitState> _states=new();
    private readonly int _threshold;
    private readonly TimeSpan _openDuration;

    public CircuitBreakerRegistry(int threshold=3,int openSeconds=10)
    {
        _threshold=threshold;
        _openDuration=TimeSpan.FromSeconds(openSeconds);
    }

    public bool CanExecute(string backend)
    {
        var s=_states.GetOrAdd(backend,_=>new CircuitState());
        lock(s.Gate)
        {
            if(s.Mode==CircuitMode.Closed) return true;

            if(s.Mode==CircuitMode.Open)
            {
                if(s.OpenUntil>DateTimeOffset.UtcNow) return false;
                s.Mode=CircuitMode.HalfOpen;
                s.HalfOpenProbeInProgress=false;
            }

            if(s.HalfOpenProbeInProgress) return false;
            s.HalfOpenProbeInProgress=true;
            return true;
        }
    }

    public void Success(string backend)
    {
        var s=_states.GetOrAdd(backend,_=>new CircuitState());
        lock(s.Gate)
        {
            s.Failures=0;
            s.OpenUntil=null;
            s.Mode=CircuitMode.Closed;
            s.HalfOpenProbeInProgress=false;
        }
    }

    public void Failure(string backend)
    {
        var s=_states.GetOrAdd(backend,_=>new CircuitState());
        lock(s.Gate)
        {
            if(s.Mode==CircuitMode.HalfOpen)
            {
                Open(s);
                return;
            }

            s.Failures++;
            if(s.Failures>=_threshold) Open(s);
        }
    }

    private void Open(CircuitState s)
    {
        s.Mode=CircuitMode.Open;
        s.OpenUntil=DateTimeOffset.UtcNow.Add(_openDuration);
        s.HalfOpenProbeInProgress=false;
    }

    public object Snapshot()=>_states.ToDictionary(x=>x.Key,x=>new
    {
        x.Value.Failures,
        x.Value.OpenUntil,
        State=x.Value.Mode.ToString(),
        x.Value.HalfOpenProbeInProgress
    });
}
