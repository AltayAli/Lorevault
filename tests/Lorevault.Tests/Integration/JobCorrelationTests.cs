using System.Collections.Concurrent;
using System.Diagnostics;
using Hangfire;
using Hangfire.Server;
using Lorevault.Infrastructure.Jobs;
using Lorevault.Infrastructure.Logging;
using Lorevault.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class JobCorrelationTests(LorevaultApiFactory factory)
{
    private static readonly TimeSpan JobTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Job_enqueued_inside_an_activity_logs_with_its_trace_id()
    {
        var jobs = factory.Services.GetRequiredService<IBackgroundJobClient>();
        var key = Guid.NewGuid().ToString("N");
        using var activity = new Activity("enqueue-test").SetIdFormat(ActivityIdFormat.W3C).Start();

        var jobId = jobs.Enqueue(() => CorrelationProbeJob.Run(key));
        var logEvent = await CorrelationProbeJob.WaitForAsync(key, JobTimeout);

        Scalar(logEvent, CorrelationIdMiddleware.LogPropertyName).Should().Be(activity.TraceId.ToHexString());
        Scalar(logEvent, JobCorrelationFilter.JobIdLogPropertyName).Should().Be(jobId);
    }

    [Fact]
    public async Task Job_enqueued_without_an_activity_gets_a_new_id_that_survives_await()
    {
        var jobs = factory.Services.GetRequiredService<IBackgroundJobClient>();
        var key = Guid.NewGuid().ToString("N");
        var previous = Activity.Current;
        Activity.Current = null;
        string jobId;
        try
        {
            jobId = jobs.Enqueue(() => CorrelationProbeJob.RunAsync(key));
        }
        finally
        {
            Activity.Current = previous;
        }

        var logEvent = await CorrelationProbeJob.WaitForAsync(key, JobTimeout);

        Scalar(logEvent, CorrelationIdMiddleware.LogPropertyName).Should().MatchRegex("^[0-9a-f]{32}$");
        Scalar(logEvent, JobCorrelationFilter.JobIdLogPropertyName).Should().Be(jobId);
    }

    [Fact]
    public async Task Log_context_is_restored_once_the_job_has_run()
    {
        CorrelationProbeJob.EnsureLeakProbe();
        var jobs = factory.Services.GetRequiredService<IBackgroundJobClient>();
        var key = Guid.NewGuid().ToString("N");

        jobs.Enqueue(() => CorrelationProbeJob.Run(key));
        var inside = await CorrelationProbeJob.WaitForAsync(key, JobTimeout);
        var after = await CorrelationProbeJob.WaitForAsync(CorrelationProbeJob.AfterKey(key), JobTimeout);

        Scalar(inside, CorrelationIdMiddleware.LogPropertyName).Should().NotBeNull();
        after.Properties.Should().NotContainKey(CorrelationIdMiddleware.LogPropertyName);
        after.Properties.Should().NotContainKey(JobCorrelationFilter.JobIdLogPropertyName);
    }

    [Fact]
    public async Task Job_enqueued_by_a_running_job_inherits_its_correlation_id()
    {
        var jobs = factory.Services.GetRequiredService<IBackgroundJobClient>();
        var key = Guid.NewGuid().ToString("N");

        var parentId = jobs.Enqueue(() => CorrelationProbeJob.RunParent(key));
        var parent = await CorrelationProbeJob.WaitForAsync(key, JobTimeout);
        var child = await CorrelationProbeJob.WaitForAsync(CorrelationProbeJob.ChildKey(key), JobTimeout);

        Scalar(child, CorrelationIdMiddleware.LogPropertyName).Should().Be(Scalar(parent, CorrelationIdMiddleware.LogPropertyName));
        Scalar(parent, JobCorrelationFilter.JobIdLogPropertyName).Should().Be(parentId);
        Scalar(child, JobCorrelationFilter.JobIdLogPropertyName).Should().NotBe(parentId);
    }

    private static string? Scalar(LogEvent logEvent, string property) =>
        logEvent.Properties.TryGetValue(property, out var value) && value is ScalarValue { Value: string text } ? text : null;
}

/// <summary>Background job that records the log event it writes, keyed by a per-test value.</summary>
public static class CorrelationProbeJob
{
    private static readonly ConcurrentDictionary<string, TaskCompletionSource<LogEvent>> Events = new();

    private static readonly Logger Logger = new LoggerConfiguration()
        .Enrich.FromLogContext()
        .WriteTo.Sink(new CaptureSink())
        .CreateLogger();

    public static void Run(string key) => Logger.Information("Probe {ProbeKey}", key);

    public static void RunParent(string key)
    {
        Logger.Information("Probe {ProbeKey}", key);
        BackgroundJob.Enqueue(() => Run(ChildKey(key)));
    }

    public static string ChildKey(string key) => key + ":child";

    public static string AfterKey(string key) => key + ":after";

    /// <summary>
    /// Registers an outermost server filter (runs before <see cref="JobCorrelationFilter"/> and its
    /// OnPerformed after it) that logs once the correlation scope should be gone.
    /// </summary>
    public static void EnsureLeakProbe()
    {
        lock (Events)
        {
            if (!GlobalJobFilters.Filters.Any(filter => filter.Instance is LeakProbeFilter))
            {
                GlobalJobFilters.Filters.Add(new LeakProbeFilter(), int.MinValue);
            }
        }
    }

    public static async Task RunAsync(string key)
    {
        await Task.Yield();
        Logger.Information("Probe {ProbeKey}", key);
    }

    public static async Task<LogEvent> WaitForAsync(string key, TimeSpan timeout) =>
        await Completion(key).Task.WaitAsync(timeout, TestContext.Current.CancellationToken);

    private static TaskCompletionSource<LogEvent> Completion(string key) =>
        Events.GetOrAdd(key, _ => new TaskCompletionSource<LogEvent>(TaskCreationOptions.RunContinuationsAsynchronously));

    private sealed class LeakProbeFilter : IServerFilter
    {
        public void OnPerforming(PerformingContext context)
        {
        }

        public void OnPerformed(PerformedContext context)
        {
            if (context.BackgroundJob.Job.Type == typeof(CorrelationProbeJob)
                && context.BackgroundJob.Job.Method.Name == nameof(Run)
                && context.BackgroundJob.Job.Args[0] is string key)
            {
                Logger.Information("Probe {ProbeKey}", AfterKey(key));
            }
        }
    }

    private sealed class CaptureSink : ILogEventSink
    {
        public void Emit(LogEvent logEvent)
        {
            if (logEvent.Properties.TryGetValue("ProbeKey", out var value) && value is ScalarValue { Value: string key })
            {
                Completion(key).TrySetResult(logEvent);
            }
        }
    }
}
