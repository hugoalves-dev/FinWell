using System.Threading.RateLimiting;
using System.Text.Json.Serialization;
using FinWell.Application;
using FinWell.Host.Auth;
using FinWell.Host.Endpoints;
using FinWell.Host.Http;
using FinWell.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddFinWellInfrastructure(builder.Configuration);
builder.Services.AddFinWellApplication();
builder.Services.AddFinWellAuth(builder.Configuration, builder.Environment);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("webhooks", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseFinWellSecurity();
app.UseRequestBuffering();
app.UseAuthentication();
app.UseWorkspaceResolution();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapOpenApi("/openapi/{documentName}.json").RequireAuthorization();

app.MapGroup("/api/v1").RequireAuthorization()
    .MapCoreEndpoints()
    .MapCardEndpoints()
    .MapBudgetEndpoints()
    .MapPlanningEndpoints()
    .MapImportEndpoints();
app.MapWebhookEndpoints();

app.Run();

public partial class Program;
