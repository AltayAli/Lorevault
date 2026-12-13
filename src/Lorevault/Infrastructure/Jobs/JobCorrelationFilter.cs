using System.Diagnostics;
using Hangfire.Client;
using Hangfire.Server;
using Lorevault.Infrastructure.Logging;
using Serilog.Context;
using Serilog.Core.Enrichers;

namespace Lorevault.Infrastructure.Jobs;

/// <summary>
/// Gives every background job a correlation id, like <see cref="CorrelationIdMiddleware"/> does for requests.
/// On creation the id is stored as a job parameter, taken from (first match):
/// the running parent job (poller → per-object jobs share one id), the current W3C trace id (job
/// enqueued inside a request, so request and job logs share one id), or a new id (recurring jobs).
/// While the job runs, the id and the job id are pushed into the Serilog log context; retries reuse
/// the stored id.
/// </summary>
internal sealed class JobCorrelationFilter : IClientFilter, IServerFilter
{
    public const string ParameterName = "CorrelationId";
    public const string JobIdLogPropertyName = "JobId";
    private const string ScopeItemKey = "Lorevault.JobCorrelationScope";

    /// <summary>Correlation id of the job running on this execution flow (null outside jobs).</summary>
    private static readonly AsyncLocal<string?> CurrentJobCorrelationId = new();

    public void OnCreating(CreatingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!CorrelationIdMiddleware.IsValid(context.GetJobParameter<string>(ParameterName)))
        {
            context.SetJobParameter(
                ParameterName,
                CurrentJobCorrelationId.Value ?? CorrelationIdMiddleware.NewId(Activity.Current));
        }
    }

    public void OnCreated(CreatedContext context)
    {
    }

    public void OnPerforming(PerformingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var stored = context.GetJobParameter<string>(ParameterName);
        var correlationId = CorrelationIdMiddleware.IsValid(stored) ? stored : CorrelationIdMiddleware.NewId(null);

        // Synchronous changes: Hangfire runs the job on this flow after the filter returns, so the
        // AsyncLocal values reach the job (also across its awaits) and are restored in OnPerformed.
        var logScope = LogContext.Push(
            new PropertyEnricher(CorrelationIdMiddleware.LogPropertyName, correlationId),
            new PropertyEnricher(JobIdLogPropertyName, context.BackgroundJob.Id));
        context.Items[ScopeItemKey] = new Scope(logScope, CurrentJobCorrelationId.Value);
        CurrentJobCorrelationId.Value = correlationId;
    }

    public void OnPerformed(PerformedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Items.TryGetValue(ScopeItemKey, out var value) && value is Scope scope)
        {
            context.Items.Remove(ScopeItemKey);
            CurrentJobCorrelationId.Value = scope.PreviousCorrelationId;
            scope.LogScope.Dispose();
        }
    }

    private sealed record Scope(IDisposable LogScope, string? PreviousCorrelationId);
}
