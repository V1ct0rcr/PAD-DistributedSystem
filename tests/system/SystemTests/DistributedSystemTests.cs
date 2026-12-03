using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SystemTests;

public sealed class DistributedSystemTests
{
    private static readonly HttpClient Http=new(){Timeout=TimeSpan.FromSeconds(10)};
    private const string Proxy="http://localhost:8080";
    private const string Integration="http://localhost:7000";

    [Fact]
    public async Task SameIdempotencyKey_ReplaysSameLogicalOrder()
    {
        var key="idem-"+Guid.NewGuid().ToString("N");
        var product="Idem-"+Guid.NewGuid().ToString("N");
        var first=await RemoteOrder(product,key,false);
        var second=await RemoteOrder(product,key,false);
        Assert.Equal(first,second);
    }

    [Fact]
    public async Task LostResponse_RetryUsesSameKey_AndCreatesOneOrder()
    {
        var key="lost-"+Guid.NewGuid().ToString("N");
        var product="Lost-"+Guid.NewGuid().ToString("N");
        var id=await RemoteOrder(product,key,true);

        var orders=await Http.GetFromJsonAsync<List<OrderDto>>($"{Proxy}/api/v1/orders") ?? [];
        Assert.Single(orders.Where(x=>x.Product==product));
        Assert.Equal(id,orders.Single(x=>x.Product==product).Id);
    }

    [Fact]
    public async Task ConcurrentSameKey_ReturnsSameOrder()
    {
        var key="race-"+Guid.NewGuid().ToString("N");
        var product="Race-"+Guid.NewGuid().ToString("N");

        async Task<int> Send()
        {
            using var req=new HttpRequestMessage(HttpMethod.Post,$"{Proxy}/api/v1/orders");
            req.Headers.TryAddWithoutValidation("Idempotency-Key",key);
            req.Headers.TryAddWithoutValidation("X-Correlation-Id",Guid.NewGuid().ToString("N"));
            req.Content=JsonContent.Create(new{product,quantity=1});
            using var resp=await Http.SendAsync(req);
            Assert.True(resp.IsSuccessStatusCode,$"Unexpected status {(int)resp.StatusCode}");
            using var doc=JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("id").GetInt32();
        }

        var ids=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Send()));
        Assert.Single(ids.Distinct());
    }

    [Fact]
    public async Task TcpServiceDown_Returns503_AndPublishReadinessStaysHealthy()
    {
        RunDocker("compose stop external-socket-service");
        try
        {
            await Task.Delay(500);
            using var socketResp=await Http.GetAsync($"{Integration}/api/v1/integration/socket-order/1");
            Assert.Equal(HttpStatusCode.ServiceUnavailable,socketResp.StatusCode);

            using var ready=await Http.GetAsync($"{Integration}/ready");
            Assert.Equal(HttpStatusCode.OK,ready.StatusCode);
        }
        finally
        {
            RunDocker("compose start external-socket-service");
        }
    }

    private static async Task<int> RemoteOrder(string product,string key,bool simulate)
    {
        using var req=new HttpRequestMessage(HttpMethod.Post,$"{Integration}/api/v1/integration/remote-order");
        req.Headers.TryAddWithoutValidation("Idempotency-Key",key);
        req.Headers.TryAddWithoutValidation("X-Correlation-Id",Guid.NewGuid().ToString("N"));
        req.Headers.TryAddWithoutValidation("X-Request-Deadline-Ms","4000");
        req.Content=JsonContent.Create(new{product,quantity=1,simulateLostResponse=simulate});
        using var resp=await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetInt32();
    }

    private static void RunDocker(string arguments)
    {
        using var p=Process.Start(new ProcessStartInfo("docker",arguments)
        {
            RedirectStandardOutput=true,
            RedirectStandardError=true,
            UseShellExecute=false
        }) ?? throw new InvalidOperationException("Could not start docker.");
        p.WaitForExit(30000);
        if(p.ExitCode!=0) throw new InvalidOperationException(p.StandardError.ReadToEnd());
    }

    private sealed class OrderDto
    {
        public int Id { get; set; }
        public string Product { get; set; }=string.Empty;
    }
}
