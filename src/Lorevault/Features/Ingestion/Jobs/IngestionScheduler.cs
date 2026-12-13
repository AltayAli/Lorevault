using Hangfire;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Ingestion.Jobs;

/// <summary>On startup: (re)registers the minute poller and the hourly reconcile, and runs one reconcile now.</summary>
internal sealed class IngestionScheduler(
    IRecurringJobManager recurringJobs,
    IBackgroundJobClient jobs,
    IOptions<IngestionOptions> options,
    ILogger<IngestionScheduler> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.ScheduleJobs)
        {
            IngestionLog.SchedulingDisabled(logger);
            return Task.CompletedTask;
        }

        recurringJobs.AddOrUpdate<IngestionPollerJob>(
            IngestionPollerJob.RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron.Minutely());
        recurringJobs.AddOrUpdate<ReconcileJob>(
            ReconcileJob.RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron.Hourly());
        jobs.Enqueue<ReconcileJob>(job => job.RunAsync(CancellationToken.None));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
