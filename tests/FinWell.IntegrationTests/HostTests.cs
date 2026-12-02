using System.Net;
using System.Text.Json;
using FinWell.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using static FinWell.IntegrationTests.AccountsAndTransactionsTests;
using static FinWell.IntegrationTests.CardsTests;

namespace FinWell.IntegrationTests;

[Collection("db")]
public class HostTests(PostgresFixture fx)
{
    [Fact]
    public async Task UnknownApiRoute_Returns404Json_NotSpaShell()
    {
        var api = fx.NewUser();
        var res = await api.Http.GetAsync("/api/v1/nao-existe");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.DoesNotContain("<!doctype", await res.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var mcp = await api.Http.GetAsync("/mcp/nao-existe");
        Assert.NotEqual("text/html", mcp.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/cdn-cgi/access/authorized?token=x")]
    [InlineData("/cdn-cgi/access/login/finwell.example.dev")]
    [InlineData("/.well-known/oauth-protected-resource")]
    [InlineData("/.well-known/oauth-authorization-server")]
    public async Task AccessAndOAuthPaths_NeverFallBackToSpa(string path)
    {
        var res = await fx.Factory.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.NotEqual("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task ServiceWorkerScript_IsRevalidated()
    {
        var res = await fx.Factory.CreateClient().GetAsync("/planejamento");
        Assert.Contains("no-cache", res.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task SpaRoutes_ServeIndexHtml()
    {
        var res = await fx.Factory.CreateClient().GetAsync("/planejamento/2026-12");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Contains("FinWell", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ApiResponses_AreNotCacheable_AndCarrySecurityHeaders()
    {
        var api = fx.NewUser();
        var res = await api.Http.GetAsync("/api/v1/accounts");
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        Assert.True(res.Headers.Contains("X-Content-Type-Options"));
        Assert.True(res.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task Mutations_WithoutClientHeader_OrForeignOrigin_AreRejected()
    {
        var http = fx.Factory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Dev-User", $"{Guid.NewGuid():N}@finwell.test");
        var noHeader = await http.PostAsync("/api/v1/categories", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, noHeader.StatusCode);

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/categories") { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") };
        req.Headers.Add("X-FinWell-Client", "web");
        req.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task ConfiguredPublicOrigin_IsAccepted_BehindTunnel()
    {
        using var factory = fx.Factory.WithWebHostBuilder(b => b.UseSetting("Security:AllowedOrigins:0", "https://finwell.example.dev"));
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Dev-User", $"{Guid.NewGuid():N}@finwell.test");
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/categories")
        {
            Content = new StringContent("""{"name":"Viagem","kind":"Expense"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("X-FinWell-Client", "web");
        req.Headers.Add("Origin", "https://finwell.example.dev");
        Assert.Equal(HttpStatusCode.Created, (await http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task Export_ReturnsDocumentedBackup()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 10000);
        var export = await api.GetAsync("/api/v1/export");
        Assert.Equal("finwell-export/v1", export.GetProperty("format").GetString());
        Assert.Single(export.GetProperty("accounts").EnumerateArray());
        Assert.NotEmpty(export.GetProperty("journalEntries").EnumerateArray());
        var csv = await api.Http.GetAsync("/api/v1/export/transactions.csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task AuditTrail_ListsRecentOperations()
    {
        var api = fx.NewUser();
        await CreateAccount(api, "Conta", 10000);
        var audit = await api.GetAsync("/api/v1/audit?take=10");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("operation").GetString() == "account.create");
        Assert.All(audit.EnumerateArray(), a => Assert.StartsWith("web:", a.GetProperty("actor").GetString()));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void DevelopmentAuth_IsRefusedOutsideDevelopmentAndTesting(string environment)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("ConnectionStrings:FinWell", "Host=localhost;Database=x");
            b.UseSetting("Auth:Mode", "Development");
            b.UseSetting("Jobs:Enabled", "false");
        });
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("only allowed in Development", ex.ToString());
    }

    [Fact]
    public async Task AccessMode_WithoutToken_Returns401()
    {
        using var factory = fx.Factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:Mode", "CloudflareAccess");
            b.UseSetting("Auth:TeamDomain", "finwell-test.cloudflareaccess.com");
            b.UseSetting("Auth:Audiences:0", new string('a', 64));
            b.UseSetting("Auth:OwnerEmail", "owner@finwell.test");
        });
        var res = await factory.CreateClient().GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
