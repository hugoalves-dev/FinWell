using FinWell.Application.Abstractions;
using FinWell.Infrastructure.Integrations.Pluggy;
using FinWell.Infrastructure.Jobs;
using FinWell.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinWell.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddFinWellInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("FinWell")
            ?? throw new InvalidOperationException("Connection string 'FinWell' is not configured.");

        services.AddScoped<RequestContext>();
        services.AddSingleton<IClock>(new SystemClock(configuration["FinWell:TimeZone"] ?? "America/Sao_Paulo"));
        services.AddDbContext<FinWellDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IFinWellDb>(sp => sp.GetRequiredService<FinWellDbContext>());
        services.AddScoped<IWorkspaceJob, OccurrenceGenerationJob>();
        services.AddScoped<IWorkspaceJob, PendingActionExpiryJob>();
        var pluggy = configuration.GetSection("Pluggy").Get<PluggyOptions>() ?? new PluggyOptions();
        services.AddSingleton(pluggy);
        services.AddHttpClient<IPluggyClient, PluggyClient>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<IntegrationService>();
        services.AddScoped<IGlobalJob, PluggyInboxProcessor>();
        services.AddSingleton<JobRunner>();
        services.AddHostedService(sp => sp.GetRequiredService<JobRunner>());
        return services;
    }
}

public sealed class SystemClock(string timeZoneId) : IClock
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(UtcNow, _zone).DateTime);
}

/// <summary>Used only by `dotnet ef` tooling.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<FinWellDbContext>
{
    public FinWellDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FinWellDbContext>()
            .UseNpgsql("Host=localhost;Database=finwell_design;Username=finwell;Password=design")
            .Options;
        return new FinWellDbContext(options, new RequestContext(), new SystemClock("America/Sao_Paulo"));
    }
}
