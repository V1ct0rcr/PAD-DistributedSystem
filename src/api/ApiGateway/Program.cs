using ApiGateway.Services;

var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders(); builder.Logging.AddJsonConsole();
var backends=(Environment.GetEnvironmentVariable("BACKENDS") ?? "http://localhost:5001,http://localhost:5002")
    .Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpClient("backend").ConfigurePrimaryHttpMessageHandler(()=>new SocketsHttpHandler { PooledConnectionLifetime=TimeSpan.FromMinutes(5) });
builder.Services.AddSingleton(new RoundRobinLoadBalancer(backends));
builder.Services.AddSingleton<ClientAffinityRegistry>(); builder.Services.AddSingleton<ProxyCache>(); builder.Services.AddSingleton<CircuitBreakerRegistry>(); builder.Services.AddSingleton<LatencyMetrics>(); builder.Services.AddSingleton<ResilientForwarder>();
builder.Services.AddHealthChecks();
var app=builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers(); app.MapHealthChecks("/health"); app.MapHealthChecks("/ready"); app.Run();
public partial class Program { }
