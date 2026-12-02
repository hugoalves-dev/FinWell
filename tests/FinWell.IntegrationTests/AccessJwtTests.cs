using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FinWell.Host.Auth;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FinWell.IntegrationTests;

/// <summary>Production auth path: Cloudflare Access JWTs in Cf-Access-Jwt-Assertion, validated against the team JWKS.</summary>
[Collection("db")]
public sealed class AccessJwtTests(PostgresFixture fx) : IDisposable
{
    private const string Team = "finwell-test.cloudflareaccess.com";
    private const string Issuer = "https://" + Team;
    private const string Aud = "751471fcf53b52278e797998cb6841e8c4d1f58bd2124c8cf0443f9fc04272a1";
    private const string Owner = "owner@finwell.test";

    private readonly RSA _current = RSA.Create(2048);
    private readonly RSA _next = RSA.Create(2048);
    private readonly RSA _foreign = RSA.Create(2048);
    private WebApplicationFactory<Program>? _factory;

    private RsaSecurityKey Key(RSA rsa, string kid) => new(rsa) { KeyId = kid };

    private WebApplicationFactory<Program> Factory => _factory ??= fx.Factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("Auth:Mode", "CloudflareAccess");
        b.UseSetting("Auth:TeamDomain", Team);
        b.UseSetting("Auth:Audiences:0", Aud);
        b.UseSetting("Auth:OwnerEmail", Owner);
        b.ConfigureServices(s => s.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // Same shape the Access JWKS produces: the current key plus the next one during rotation.
            var config = new OpenIdConnectConfiguration();
            config.SigningKeys.Add(Key(_current, "kid-current"));
            config.SigningKeys.Add(Key(_next, "kid-next"));
            o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
        }));
    });

    private string Token(string? email = Owner, string issuer = Issuer, string aud = Aud, RSA? rsa = null, string kid = "kid-current", DateTime? expires = null)
    {
        var claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString(), ["type"] = "app" };
        if (email is not null) claims["email"] = email;
        var exp = expires ?? DateTime.UtcNow.AddMinutes(10);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = aud,
            Claims = claims,
            NotBefore = exp.AddMinutes(-30),
            IssuedAt = exp.AddMinutes(-30),
            Expires = exp,
            SigningCredentials = new SigningCredentials(Key(rsa ?? _current, kid), SecurityAlgorithms.RsaSha256),
        });
    }

    private async Task<HttpStatusCode> Get(string path, string? token, bool asBearer = false)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            if (asBearer) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            else req.Headers.Add("Cf-Access-Jwt-Assertion", token);
        }
        return (await Factory.CreateClient().SendAsync(req)).StatusCode;
    }

    [Fact]
    public async Task ValidAccessJwt_AuthenticatesRestRequests() =>
        Assert.Equal(HttpStatusCode.OK, await Get("/api/v1/accounts", Token()));

    [Fact]
    public async Task TokenSignedWithRotatedKey_IsAccepted() =>
        Assert.Equal(HttpStatusCode.OK, await Get("/api/v1/accounts", Token(rsa: _next, kid: "kid-next")));

    [Fact]
    public async Task ExpiredToken_IsRejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/accounts", Token(expires: DateTime.UtcNow.AddMinutes(-5))));

    [Fact]
    public async Task WrongAudience_IsRejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/accounts", Token(aud: "another-application-aud")));

    [Fact]
    public async Task WrongIssuer_IsRejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/accounts", Token(issuer: "https://other.cloudflareaccess.com")));

    [Fact]
    public async Task UnknownSigningKey_IsRejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/accounts", Token(rsa: _foreign, kid: "kid-current")));

    [Fact]
    public async Task TokenWithoutEmail_IsForbidden() =>
        Assert.Equal(HttpStatusCode.Forbidden, await Get("/api/v1/accounts", Token(email: null)));

    [Fact]
    public async Task IdentityOtherThanOwner_IsForbidden() =>
        Assert.Equal(HttpStatusCode.Forbidden, await Get("/api/v1/accounts", Token(email: "intruder@finwell.test")));

    [Fact]
    public async Task AuthorizationBearerWithoutAccessHeader_IsNotAccepted() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/accounts", Token(), asBearer: true));

    [Fact]
    public async Task MissingToken_IsUnauthorized() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/accounts", null));

    [Fact]
    public async Task AndroidLogin_HandsValidatedAccessTokenToTheApp()
    {
        var token = Token();
        var state = "s0me-Random_state-1234567890abcdef";
        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/auth/android?state={state}");
        req.Headers.Add("Cf-Access-Jwt-Assertion", token);
        var res = await Factory.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", res.Headers.CacheControl?.ToString());
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains($"dev.hugojava.finwell://auth#token={token}&amp;state={state}", html);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("has spaces and more than sixteen chars")]
    [InlineData("%22%3E%3Cscript%3Ealert(1)%3C/script%3E-padding")]
    public async Task AndroidLogin_RejectsMissingOrMalformedState(string state)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/auth/android?state={state}");
        req.Headers.Add("Cf-Access-Jwt-Assertion", Token());
        Assert.Equal(HttpStatusCode.BadRequest, (await Factory.CreateClient().SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task AndroidLogin_RequiresTheOwnerAccessToken()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/auth/android?state=s0me-Random_state-1234567890abcdef", null));
        Assert.Equal(HttpStatusCode.Forbidden, await Get("/api/v1/auth/android?state=s0me-Random_state-1234567890abcdef", Token(email: "intruder@finwell.test")));
    }

    [Theory]
    [InlineData("/cartoes?mes=2027-01", "/cartoes?mes=2027-01")]
    [InlineData("/", "/")]
    [InlineData("//evil.example/x", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData(@"/\evil.example", "/")]
    [InlineData(null, "/")]
    public async Task AuthReturn_RedirectsOnlyToLocalPaths(string? to, string expected)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var req = new HttpRequestMessage(HttpMethod.Get, to is null ? "/api/v1/auth/return" : $"/api/v1/auth/return?to={Uri.EscapeDataString(to)}");
        req.Headers.Add("Cf-Access-Jwt-Assertion", Token());
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(expected, res.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AuthReturn_RequiresAccess() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/api/v1/auth/return?to=/", null));

    [Fact]
    public async Task McpInitializeAndToolsList_WorkWithAccessJwt()
    {
        var http = Factory.CreateClient();
        var transport = new ModelContextProtocol.Client.HttpClientTransport(new ModelContextProtocol.Client.HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = ModelContextProtocol.Client.HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Cf-Access-Jwt-Assertion"] = Token() },
        }, http, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, false);
        await using var client = await ModelContextProtocol.Client.McpClient.CreateAsync(transport, null, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var tools = await client.ListToolsAsync();
        Assert.Contains(tools, t => t.Name == "get_financial_overview");
    }

    [Fact]
    public async Task McpWithoutAccessJwt_IsUnauthorized()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Factory.CreateClient().SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task AccessKeysRetriever_ParsesCloudflareJwks()
    {
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(Key(_current, "kid-a"));
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            keys = new[] { new { kid = "kid-a", kty = "RSA", alg = "RS256", use = "sig", e = jwk.E, n = jwk.N } },
            public_cert = new { kid = "kid-a", cert = "-----BEGIN CERTIFICATE-----" },
        });
        var config = await new AccessKeysRetriever().GetConfigurationAsync("https://x/cdn-cgi/access/certs", new FakeRetriever(json), CancellationToken.None);
        Assert.Single(config.SigningKeys, k => k.KeyId == "kid-a");
    }

    [Theory]
    [InlineData("PENDING.cloudflareaccess.com", Aud, "Auth:TeamDomain")]
    [InlineData(Team, "PENDING", "Auth:Audiences")]
    public void PlaceholderAccessConfiguration_FailsAtStartup(string team, string aud, string expected)
    {
        using var factory = fx.Factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:Mode", "CloudflareAccess");
            b.UseSetting("Auth:TeamDomain", team);
            b.UseSetting("Auth:Audiences:0", aud);
            b.UseSetting("Auth:OwnerEmail", Owner);
        });
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains(expected, ex.ToString());
    }

    public void Dispose()
    {
        _factory?.Dispose();
        _current.Dispose();
        _next.Dispose();
        _foreign.Dispose();
    }

    private sealed class FakeRetriever(string json) : IDocumentRetriever
    {
        public Task<string> GetDocumentAsync(string address, CancellationToken cancel) => Task.FromResult(json);
    }
}
