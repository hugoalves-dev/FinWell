using FinWell.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddFinWellInfrastructure(builder.Configuration);

var app = builder.Build();

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program;
