using System.Security.Claims;
using System.Text.Encodings.Web;
using FinWell.Application.Abstractions;
using FinWell.Application.Workspaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FinWell.Host.Auth;

public sealed class AuthOptions
{
    /// <summary>"CloudflareAccess" (production) or "Development".</summary>
    public string Mode { get; set; } = "CloudflareAccess";

    /// <summary>Access team domain, e.g. "myteam.cloudflareaccess.com".</summary>
    public string? TeamDomain { get; set; }

    /// <summary>Access application AUD tag(s).</summary>
    public string[] Audiences { get; set; } = [];

    /// <summary>Only this identity may use the installation (single owner).</summary>
    public string? OwnerEmail { get; set; }

    public string DevUser { get; set; } = "dev@finwell.local";
    public bool AllowDevUserHeader { get; set; }

    public bool IsDevelopment => string.Equals(Mode, "Development", StringComparison.OrdinalIgnoreCase);
}

public static class AuthSetup
{
    public const string DevScheme = "Dev";
    public const string EmailClaim = "email";

    public static IServiceCollection AddFinWellAuth(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var options = config.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
        services.AddSingleton(options);

        if (options.IsDevelopment)
        {
            // Allowlist, not denylist: a Staging or custom environment must never run with a fixed identity.
            if (!env.IsDevelopment() && !env.IsEnvironment("Testing"))
                throw new InvalidOperationException($"Auth:Mode=Development is only allowed in Development or Testing (current: {env.EnvironmentName}).");
            services.AddAuthentication(DevScheme).AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevScheme, null);
        }
        else
        {
            ValidateAccessOptions(options);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
            {
                var issuer = $"https://{options.TeamDomain}";
                o.MapInboundClaims = false;
                o.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    $"{issuer}/cdn-cgi/access/certs", new AccessKeysRetriever(), new HttpDocumentRetriever { RequireHttps = true });
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = issuer,
                    ValidAudiences = options.Audiences,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromMinutes(1),
                    NameClaimType = EmailClaim,
                };
                // Signing keys rotate in the Access JWKS; an unknown kid triggers a refresh before failing.
                o.RefreshOnIssuerKeyNotFound = true;
                o.Events = new JwtBearerEvents
                {
                    // Cloudflare Access forwards the JWT in this header (browser and MCP/Managed OAuth alike);
                    // the CF_Authorization cookie is a fallback for same-origin browser calls. The Authorization
                    // header is deliberately ignored: only tokens minted by Access for this application count.
                    OnMessageReceived = ctx =>
                    {
                        var header = ctx.Request.Headers["Cf-Access-Jwt-Assertion"].FirstOrDefault();
                        ctx.Token = !string.IsNullOrEmpty(header) ? header : ctx.Request.Cookies["CF_Authorization"];
                        if (string.IsNullOrEmpty(ctx.Token)) ctx.NoResult();
                        return Task.CompletedTask;
                    },
                    OnAuthenticationFailed = ctx =>
                    {
                        AuthLog.Failed(ctx.HttpContext, ctx.Exception);
                        return Task.CompletedTask;
                    },
                };
            });
        }
        // Every endpoint that requires authorization also requires an email identity (no workspace without it).
        services.AddAuthorizationBuilder().SetDefaultPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser().RequireClaim(EmailClaim).Build());
        return services;
    }

    /// <summary>Fails fast on missing or placeholder Access settings instead of answering 401 to everyone.</summary>
    private static void ValidateAccessOptions(AuthOptions options)
    {
        static bool Placeholder(string? v) => string.IsNullOrWhiteSpace(v) || v.Contains("PENDING", StringComparison.OrdinalIgnoreCase) || v.Contains("yourteam", StringComparison.OrdinalIgnoreCase);
        if (Placeholder(options.TeamDomain) || !options.TeamDomain!.EndsWith(".cloudflareaccess.com", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Auth:TeamDomain must be the Cloudflare Access team domain (e.g. team.cloudflareaccess.com).");
        if (options.Audiences.Length == 0 || options.Audiences.Any(a => Placeholder(a) || !System.Text.RegularExpressions.Regex.IsMatch(a, "^[a-f0-9]{64}$")))
            throw new InvalidOperationException("Auth:Audiences must contain the Access application AUD tag (64 hex characters).");
        if (Placeholder(options.OwnerEmail) || !options.OwnerEmail!.Contains('@'))
            throw new InvalidOperationException("Auth:OwnerEmail is required for Cloudflare Access.");
    }

    /// <summary>Resolves the workspace of the authenticated identity; rejects identities other than the owner.</summary>
    public static IApplicationBuilder UseWorkspaceResolution(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var email = ctx.User.FindFirstValue(EmailClaim);
        if (email is not null)
        {
            var options = ctx.RequestServices.GetRequiredService<AuthOptions>();
            if (!options.IsDevelopment && !string.Equals(email, options.OwnerEmail, StringComparison.OrdinalIgnoreCase))
            {
                AuthLog.NotOwner(ctx);
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var ws = await ctx.RequestServices.GetRequiredService<WorkspaceProvisioner>().GetOrCreateAsync(email, ctx.RequestAborted);
            var channel = ctx.Request.Path.StartsWithSegments("/mcp") ? Channel.Mcp : Channel.Web;
            ctx.RequestServices.GetRequiredService<RequestContext>().Set(ws.Id, email, channel);
        }
        await next();
    });
}

/// <summary>Turns the Access JWKS document into the configuration shape JwtBearer expects.</summary>
public sealed class AccessKeysRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        var json = await retriever.GetDocumentAsync(address, cancel);
        var config = new OpenIdConnectConfiguration();
        foreach (var key in new JsonWebKeySet(json).GetSigningKeys()) config.SigningKeys.Add(key);
        return config;
    }
}

/// <summary>Local development identity. Refused in Production.</summary>
internal sealed class DevAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthOptions auth)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var email = auth.AllowDevUserHeader && Request.Headers.TryGetValue("X-Dev-User", out var header) && !string.IsNullOrWhiteSpace(header)
            ? header.ToString()
            : auth.DevUser;
        var identity = new ClaimsIdentity([new Claim(AuthSetup.EmailClaim, email)], AuthSetup.DevScheme, AuthSetup.EmailClaim, null);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AuthSetup.DevScheme)));
    }
}
