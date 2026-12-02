using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FinWell.Application;
using FinWell.Host.Auth;
using FinWell.Host.Endpoints;
using FinWell.Host.Http;
using FinWell.Host.Mcp;
using FinWell.Infrastructure;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// Container HEALTHCHECK without curl: `dotnet FinWell.Host.dll healthcheck`.
if (args is ["healthcheck", ..])
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0] ?? "8080";
    try
    {
        return (await http.GetAsync($"http://127.0.0.1:{port}/healthz")).IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 1_048_576);

builder.Services.AddFinWellInfrastructure(builder.Configuration);
builder.Services.AddFinWellApplication();
builder.Services.AddFinWellAuth(builder.Configuration, builder.Environment);
builder.Services.AddFinWellMcp(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Per identity for the API and MCP; anonymous callers are partitioned by IP.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var path = ctx.Request.Path;
        if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/mcp")) return RateLimitPartition.GetNoLimiter("static");
        var key = ctx.User.FindFirst(AuthSetup.EmailClaim)?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) });
    });
    o.AddPolicy("webhooks", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("export", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst(AuthSetup.EmailClaim)?.Value ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(10) }));
});

// Telemetry carries no financial values, names or descriptions as attributes; OTLP export is enabled by env.
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(r => r.AddService("finwell"))
        .WithTracing(t => t.AddAspNetCoreInstrumentation(o => o.RecordException = false).AddSource("Npgsql", "FinWell"))
        .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddMeter("FinWell"))
        .WithLogging()
        .UseOtlpExporter();
}

var app = builder.Build();

// Controlled deploy step: `FinWell.Host migrate` applies migrations and exits (never on normal startup).
if (args.Contains("migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<FinWell.Infrastructure.Persistence.FinWellDbContext>().Database.MigrateAsync();
    Console.WriteLine("Migrations applied.");
    return 0;
}

app.UseExceptionHandler();
app.UseFinWellSecurity();
app.UseRequestBuffering();
app.UseAuthentication();
app.UseWorkspaceResolution();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/healthz").AllowAnonymous();
app.MapOpenApi("/openapi/{documentName}.json").RequireAuthorization();
app.MapStaticAssets();

app.MapGroup("/api/v1").RequireAuthorization()
    .MapCoreEndpoints()
    .MapCardEndpoints()
    .MapBudgetEndpoints()
    .MapPlanningEndpoints()
    .MapImportEndpoints()
    .MapSystemEndpoints();
app.MapWebhookEndpoints();
app.MapFinWellMcp(app.Configuration);
app.MapSpaFallback();

await app.RunAsync();
return 0;

public partial class Program;
