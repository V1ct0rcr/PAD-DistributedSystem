using System.Collections.Concurrent;
namespace ApiGateway.Services;
public sealed class LatencyMetrics
{
    private readonly ConcurrentQueue<double> _samples = new();
    private const int MaxSamples=10000;
    public void Record(TimeSpan elapsed) { _samples.Enqueue(elapsed.TotalMilliseconds); while(_samples.Count>MaxSamples) _samples.TryDequeue(out _); }
    public object Snapshot()
    {
        var a=_samples.ToArray(); Array.Sort(a);
        double P(double p) => a.Length==0 ? 0 : a[(int)Math.Clamp(Math.Ceiling(p*a.Length)-1,0,a.Length-1)];
        return new { count=a.Length, p50Ms=Math.Round(P(.50),2), p95Ms=Math.Round(P(.95),2), p99Ms=Math.Round(P(.99),2) };
    }
}
