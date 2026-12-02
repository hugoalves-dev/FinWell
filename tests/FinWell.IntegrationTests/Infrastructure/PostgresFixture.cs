using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using FinWell.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace FinWell.IntegrationTests.Infrastructure;

/// <summary>Controllable clock shared by the test host.</summary>
public sealed class TestClock : IClock
{
    public DateOnly Today { get; set; } = new(2026, 12, 1);
    public DateTimeOffset UtcNow => new(Today.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero);
}

public sealed class FinWellFactory(string connectionString, TestClock clock) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        var webRoot = Path.Combine(Path.GetTempPath(), "finwell-test-webroot");
        Directory.CreateDirectory(webRoot);
        File.WriteAllText(Path.Combine(webRoot, "index.html"), "<!doctype html><html><head><title>FinWell</title></head><body></body></html>");
        builder.UseWebRoot(webRoot);
        builder.UseSetting("ConnectionStrings:FinWell", connectionString);
        builder.UseSetting("Auth:Mode", "Development");
        builder.UseSetting("Auth:AllowDevUserHeader", "true");
        builder.UseSetting("Auth:OwnerEmail", "owner@finwell.test");
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Pluggy:WebhookSecret", "test-webhook-secret");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(clock);
        });
    }
}

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public TestClock Clock { get; } = new();
    public FinWellFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Factory = new FinWellFactory(_pg.GetConnectionString(), Clock);
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FinWellDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _pg.DisposeAsync();
    }

    /// <summary>Creates a fresh workspace and returns its id, so tests never share data.</summary>
    public async Task<Guid> NewWorkspaceAsync(string? email = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinWellDbContext>();
        var ws = new Workspace { OwnerEmail = email ?? $"{Guid.NewGuid():N}@finwell.test", Name = "Test", CreatedAt = DateTimeOffset.UtcNow };
        db.Workspaces.Add(ws);
        await db.SaveChangesAsync();
        return ws.Id;
    }

    public async Task<T> InWorkspaceAsync<T>(Guid workspaceId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<RequestContext>().Set(workspaceId, "test", Channel.System);
        return await work(scope.ServiceProvider);
    }

    public Task InWorkspaceAsync(Guid workspaceId, Func<IServiceProvider, Task> work) =>
        InWorkspaceAsync(workspaceId, async sp => { await work(sp); return true; });
}

[CollectionDefinition("db")]
public sealed class DbCollection : ICollectionFixture<PostgresFixture>;
