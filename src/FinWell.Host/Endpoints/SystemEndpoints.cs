using FinWell.Application.Audit;
using FinWell.Application.Export;
using FinWell.Host.Auth;
using FinWell.Host.Http;

namespace FinWell.Host.Endpoints;

public static class SystemEndpoints
{
    // Cloudflare Access (/cdn-cgi) and OAuth/MCP discovery (/.well-known) must never be answered by the SPA shell.
    private static readonly string[] ReservedPrefixes = ["/api", "/mcp", "/webhooks", "/healthz", "/openapi", "/cdn-cgi", "/.well-known"];

    public static RouteGroupBuilder MapSystemEndpoints(this RouteGroupBuilder api)
    {
        var export = api.MapGroup("/export").WithTags("Exportação").RequireRateLimiting("export");
        export.MapGet("/", (ExportService s, CancellationToken ct) => s.ExportAsync(ct));
        export.MapGet("/transactions.csv", async (ExportService s, CancellationToken ct) =>
            Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(await s.TransactionsCsvAsync(ct))).ToArray(),
                "text/csv", $"finwell-transacoes.csv"));

        api.MapGet("/audit", (AuditService s, int? take, CancellationToken ct) => s.ListAsync(take ?? 50, ct)).WithTags("Sistema");
        api.MapGet("/me", (HttpContext ctx, AuthOptions auth) => new
        {
            email = ctx.User.FindFirst(AuthSetup.EmailClaim)?.Value,
            authMode = auth.Mode,
        }).WithTags("Sistema");
        return api;
    }

    /// <summary>
    /// SPA fallback restricted to client routes: API/MCP/webhook paths keep their real 404s.
    /// index.html is served with no-cache so a new deploy is picked up.
    /// </summary>
    public static IEndpointRouteBuilder MapSpaFallback(this IEndpointRouteBuilder app)
    {
        app.MapFallback((HttpContext ctx, IWebHostEnvironment env) =>
        {
            var path = ctx.Request.Path;
            if (ReservedPrefixes.Any(p => path.StartsWithSegments(p)) || Path.HasExtension(path.Value) || !HttpMethods.IsGet(ctx.Request.Method))
                return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Não encontrado");
            var index = env.WebRootFileProvider.GetFileInfo("index.html");
            if (!index.Exists) return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Interface não publicada");
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.Stream(index.CreateReadStream(), "text/html; charset=utf-8");
        }).AllowAnonymous();
        return app;
    }
}
