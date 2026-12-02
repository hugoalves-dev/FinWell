namespace FinWell.Host.Http;

public static class SecurityMiddleware
{
    private static readonly string[] PrivatePrefixes = ["/api", "/mcp", "/cdn-cgi", "/.well-known"];

    /// <summary>Security headers, no-store for private data, and CSRF defence for state-changing calls.</summary>
    public static IApplicationBuilder UseFinWellSecurity(this IApplicationBuilder app)
    {
        // Public origins (e.g. https://finwell.example.com) for deployments behind a tunnel, where the
        // Host header the app sees is the local origin (localhost:port) and not the public hostname.
        var allowedOrigins = app.ApplicationServices.GetRequiredService<IConfiguration>()
            .GetSection("Security:AllowedOrigins").Get<string[]>() ?? [];
        return app.Use(async (ctx, next) => await HandleAsync(ctx, next, allowedOrigins));
    }

    private static async Task HandleAsync(HttpContext ctx, Func<Task> next, string[] allowedOrigins)
    {
        var headers = ctx.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-Frame-Options"] = "DENY";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers.ContentSecurityPolicy =
            "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
            "font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

        var path = ctx.Request.Path;
        if (PrivatePrefixes.Any(p => path.StartsWithSegments(p)))
        {
            headers.CacheControl = "no-store";
            headers.Pragma = "no-cache";

            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method)
                && path.StartsWithSegments("/api") && !IsTrustedClient(ctx.Request, allowedOrigins))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { title = "Acesso negado", status = 403, detail = "Cliente não identificado (CSRF)." });
                return;
            }
        }
        await next();
    }

    /// <summary>
    /// Browsers cannot attach custom headers cross-site without a CORS preflight (which we never allow),
    /// so requiring it blocks CSRF via the automatically-sent Access cookie. Origin must match when present.
    /// </summary>
    private static bool IsTrustedClient(HttpRequest request, string[] allowedOrigins)
    {
        if (request.Headers["X-FinWell-Client"].ToString() is not ("web" or "mcp")) return false;
        var origin = request.Headers.Origin.ToString();
        return string.IsNullOrEmpty(origin)
            || allowedOrigins.Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase))
            || (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase));
    }
}
