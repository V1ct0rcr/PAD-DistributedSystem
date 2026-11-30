using ApiGateway.Services;
using Microsoft.AspNetCore.Mvc;
namespace ApiGateway.Controllers;
[ApiController]
[Route("proxy")]
public sealed class ProxyStatusController(ProxyCache cache, ClientAffinityRegistry affinity, CircuitBreakerRegistry circuits, LatencyMetrics metrics) : ControllerBase
{
    [HttpGet("status")] public IActionResult Status()=>Ok(new { cachedItems=cache.Count, clientRoutes=affinity.Snapshot(), circuits=circuits.Snapshot() });
    [HttpGet("metrics")] public IActionResult Metrics()=>Ok(metrics.Snapshot());
}
