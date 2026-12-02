using FinWell.Application.Abstractions;
using FinWell.Application.Model;
using FinWell.Application.PendingActions;
using FinWell.Application.Schedules;
using FinWell.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FinWell.Infrastructure.Jobs;

/// <summary>Work executed once per workspace, inside a scope bound to that workspace.</summary>
public interface IWorkspaceJob
{
    string Name { get; }

    Task RunAsync(IServiceProvider services, CancellationToken ct);
}

/// <summary>Work that is not tied to one workspace (e.g. processing the integration inbox).</summary>
public interface IGlobalJob
{
    string Name { get; }

    TimeSpan Interval { get; }

    Task RunAsync(IServiceProvider services, CancellationToken ct);
}

public sealed class OccurrenceGenerationJob : IWorkspaceJob
{
    public string Name => "occurrence-generation";

    public Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var occurrences = services.GetRequiredService<OccurrenceService>();
        return occurrences.GenerateAsync(occurrences.DefaultHorizon(), ct);
    }
}

public sealed class PendingActionExpiryJob : IWorkspaceJob
{
    public string Name => "pending-action-expiry";

    public Task RunAsync(IServiceProvider services, CancellationToken ct) => services.GetRequiredService<PendingActionService>().ExpireAsync(ct);
}

/// <summary>
/// Runs daily per-workspace jobs and periodic global jobs. Each run is recorded in JobRuns; failures are
/// logged with sanitized messages and retried on the next tick. No broker: PostgreSQL is the queue.
/// </summary>
public sealed class JobRunner(IServiceScopeFactory scopes, IConfiguration config, ILogger<JobRunner> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Jobs:Enabled", true)) return;
        var lastDaily = DateOnly.MinValue;
        var lastGlobal = new Dictionary<string, DateTimeOffset>();
        using var timer = new PeriodicTimer(Tick);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var clock = scope.ServiceProvider.GetRequiredService<IClock>();
                if (clock.Today != lastDaily)
                {
                    await RunWorkspaceJobsAsync(stoppingToken);
                    lastDaily = clock.Today;
                }
                foreach (var job in scope.ServiceProvider.GetServices<IGlobalJob>())
                {
                    if (lastGlobal.TryGetValue(job.Name, out var last) && clock.UtcNow - last < job.Interval) continue;
                    await RunRecordedAsync(job.Name, sp => job.RunAsync(sp, stoppingToken), null, stoppingToken);
                    lastGlobal[job.Name] = clock.UtcNow;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Job runner tick failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunWorkspaceJobsAsync(CancellationToken ct)
    {
        List<Guid> workspaces;
        await using (var scope = scopes.CreateAsyncScope())
            workspaces = await scope.ServiceProvider.GetRequiredService<FinWellDbContext>().Workspaces.Select(w => w.Id).ToListAsync(ct);

        await using var jobsScope = scopes.CreateAsyncScope();
        foreach (var job in jobsScope.ServiceProvider.GetServices<IWorkspaceJob>())
            foreach (var ws in workspaces)
                await RunRecordedAsync(job.Name, sp => job.RunAsync(sp, ct), ws, ct);
    }

    private async Task RunRecordedAsync(string name, Func<IServiceProvider, Task> work, Guid? workspaceId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        if (workspaceId is { } ws) sp.GetRequiredService<RequestContext>().Set(ws, $"job:{name}", Channel.Job);
        var clock = sp.GetRequiredService<IClock>();
        var run = new JobRun { Name = name, StartedAt = clock.UtcNow };
        try
        {
            await work(sp);
            run.Succeeded = true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            run.Error = e.GetType().Name;
            logger.LogError(e, "Job {Job} failed", name);
        }
        run.FinishedAt = clock.UtcNow;
        await using var recordScope = scopes.CreateAsyncScope();
        var db = recordScope.ServiceProvider.GetRequiredService<FinWellDbContext>();
        db.JobRuns.Add(run);
        await db.SaveChangesAsync(ct);
    }
}
