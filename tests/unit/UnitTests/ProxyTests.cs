using Xunit;
using ApiGateway.Services;

namespace UnitTests;

public sealed class ProxyTests
{
    [Fact]
    public void RoundRobinAlternates()
    {
        var lb=new RoundRobinLoadBalancer(["a","b"]);
        Assert.Equal("a",lb.Next());
        Assert.Equal("b",lb.Next());
        Assert.Equal("a",lb.Next());
    }

    [Fact]
    public void CacheExpires()
    {
        var c=new ProxyCache();
        c.Set("k",new CachedResponse("x","text/plain",DateTimeOffset.UtcNow.AddMilliseconds(-1),"a"));
        Assert.False(c.TryGet("k",out _));
    }

    [Fact]
    public void CacheGenerationPreventsSlowReadFromRepopulatingAfterWrite()
    {
        var c=new ProxyCache();
        var generation=c.CaptureGeneration();
        c.Clear();
        var inserted=c.SetIfGeneration(
            "k",
            new CachedResponse("stale","application/json",DateTimeOffset.UtcNow.AddSeconds(10),"a"),
            generation);
        Assert.False(inserted);
        Assert.False(c.TryGet("k",out _));
    }

    [Fact]
    public void AffinityKeepsBackend()
    {
        var a=new ClientAffinityRegistry();
        var calls=0;
        string Choose(){calls++;return "dw1";}
        Assert.Equal("dw1",a.GetOrAssign("c",Choose));
        Assert.Equal("dw1",a.GetOrAssign("c",Choose));
        Assert.Equal(1,calls);
    }

    [Fact]
    public void CircuitOpensAfterThreshold()
    {
        var c=new CircuitBreakerRegistry(3,30);
        c.Failure("a");
        c.Failure("a");
        Assert.True(c.CanExecute("a"));
        c.Failure("a");
        Assert.False(c.CanExecute("a"));
    }

    [Fact]
    public void CircuitHalfOpenAllowsOnlyOneProbe()
    {
        var c=new CircuitBreakerRegistry(1,0);
        c.Failure("a");
        Assert.True(c.CanExecute("a"));
        Assert.False(c.CanExecute("a"));
        c.Success("a");
        Assert.True(c.CanExecute("a"));
    }
}
