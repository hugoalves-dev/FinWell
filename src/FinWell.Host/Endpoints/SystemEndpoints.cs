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
        api.MapGet("/auth/android", AndroidLogin).WithTags("Sistema").ExcludeFromDescription();
        // Re-authentication hop: the web client navigates here when an API call was redirected to the Access login.
        // A real navigation (not cached by the service worker) lets Access sign the user in, then this returns to the page.
        api.MapGet("/auth/return", (string? to) => Results.Redirect(IsLocalPath(to) ? to! : "/")).WithTags("Sistema").ExcludeFromDescription();
        return api;
    }

    private static bool IsLocalPath(string? path) =>
        !string.IsNullOrEmpty(path) && path[0] == '/' && (path.Length == 1 || (path[1] != '/' && path[1] != '\\'));

    private const string AndroidCallback = "dev.hugojava.finwell://auth";

    /// <summary>
    /// Android app login. Google refuses sign-in inside a WebView, so the app signs in through Cloudflare Access in a
    /// Chrome Custom Tab and lands here: the request already passed Access and this API's JWT validation (owner only).
    /// The page hands that same Access token back to the app, which uses it as its CF_Authorization cookie. The app's
    /// random state is echoed so it only accepts the login it started.
    /// </summary>
    private static IResult AndroidLogin(HttpContext ctx, string? state)
    {
        if (state is null || !System.Text.RegularExpressions.Regex.IsMatch(state, "^[A-Za-z0-9_-]{16,128}$"))
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Login do app inválido", detail: "Parâmetro state ausente ou inválido.");
        var token = ctx.Request.Headers["Cf-Access-Jwt-Assertion"].FirstOrDefault() ?? ctx.Request.Cookies["CF_Authorization"];
        if (string.IsNullOrEmpty(token))
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Login do app indisponível", detail: "Disponível apenas com Cloudflare Access.");

        var link = System.Net.WebUtility.HtmlEncode($"{AndroidCallback}#token={Uri.EscapeDataString(token)}&state={state}");
        var html = $"""
            <!doctype html>
            <html lang="pt-BR"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="refresh" content="0;url={link}"><title>FinWell</title></head>
            <body style="font-family:system-ui,sans-serif;background:#0b0d12;color:#e5e7eb;text-align:center;padding:48px 24px">
            <p>Login concluído.</p><p><a href="{link}" style="display:inline-block;padding:12px 24px;border-radius:8px;background:#4f46e5;color:#fff;text-decoration:none">Voltar ao app FinWell</a></p>
            </body></html>
            """;
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.Content(html, "text/html; charset=utf-8");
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
