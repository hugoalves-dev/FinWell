using System.Security.Claims;
using System.Text.Encodings.Web;
using FinWell.Application.Abstractions;
using FinWell.Application.Workspaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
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
            if (string.IsNullOrWhiteSpace(options.TeamDomain) || options.Audiences.Length == 0 || string.IsNullOrWhiteSpace(options.OwnerEmail))
                throw new InvalidOperationException("Auth:TeamDomain, Auth:Audiences and Auth:OwnerEmail are required for Cloudflare Access.");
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
                o.Events = new JwtBearerEvents
                {
                    // Access sends the JWT in this header; the cookie is a fallback for same-origin browser calls.
                    OnMessageReceived = ctx =>
                    {
                        ctx.Token = ctx.Request.Headers["Cf-Access-Jwt-Assertion"].FirstOrDefault()
                            ?? ctx.Request.Cookies["CF_Authorization"];
                        return Task.CompletedTask;
                    },
                };
            });
        }
        services.AddAuthorization();
        return services;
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
internal sealed class AccessKeysRetriever : IConfigurationRetriever<OpenIdConnectConfiguration>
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
