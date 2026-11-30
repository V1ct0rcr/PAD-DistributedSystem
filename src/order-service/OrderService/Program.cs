using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using OrderService.Data;

var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();

var connectionString=builder.Configuration.GetConnectionString("Postgres")
    ?? Environment.GetEnvironmentVariable("POSTGRES_CONNECTION")
    ?? throw new InvalidOperationException("POSTGRES_CONNECTION is required.");

builder.Services.AddControllers().AddXmlSerializerFormatters();
builder.Services.AddDbContext<OrderDbContext>(o=>o.UseNpgsql(connectionString));
builder.Services.AddHealthChecks()
    .AddDbContextCheck<OrderDbContext>(tags:["ready"]);

var app=builder.Build();

app.Use(async (context,next)=>
{
    var correlationId=context.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if(string.IsNullOrWhiteSpace(correlationId))
        correlationId=Guid.NewGuid().ToString("N");

    context.Request.Headers["X-Correlation-Id"]=correlationId;
    context.Response.Headers["X-Correlation-Id"]=correlationId;

    using var scope=app.Logger.BeginScope(new Dictionary<string,object>
    {
        ["CorrelationId"]=correlationId,
        ["Component"]="OrderService"
    });
    await next();
});

app.MapControllers();
app.MapHealthChecks("/health",new HealthCheckOptions{Predicate=_=>false});
app.MapHealthChecks("/ready",new HealthCheckOptions{Predicate=x=>x.Tags.Contains("ready")});
app.Run();

public partial class Program { }
