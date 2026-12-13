using Hangfire;
using Lorevault.Features.Ingestion.Storage;
using Lorevault.Infrastructure.Aws;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;

namespace Lorevault.Features.Ingestion.Jobs;

/// <summary>
/// Diff of bucket vs. <c>documents</c>, on startup and hourly: covers events that were missed, expired by TTL, arrived
/// later than the poll overlap, or whose job failed after all retries, and the first run on a fresh setup. Enqueues
/// sync changes (no sequencer). An object whose ETag already has a final status (also skipped/failed: both are
/// deterministic for the same bytes and limits) is left alone.
/// </summary>
internal sealed class ReconcileJob(
    LorevaultDbContext db,
    IObjectStore store,
    IBackgroundJobClient jobs,
    ILogger<ReconcileJob> logger)
{
    public const string RecurringJobId = "ingestion-reconcile";
    private const int LockTimeoutSeconds = 600;

    [AutomaticRetry(Attempts = 3)]
    [DisableConcurrentExecution(LockTimeoutSeconds)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var documents = await db.Documents.AsNoTracking()
            .Select(d => new IndexedState(d.S3Key, d.ETag, d.Status))
            .ToDictionaryAsync(d => d.S3Key, StringComparer.Ordinal, cancellationToken);

        try
        {
            await DiffAsync(documents, cancellationToken);
        }
        catch (MissingAwsCredentialsException)
        {
            IngestionLog.AwsNotConfigured(logger, "reconcile");
        }
    }

    private async Task DiffAsync(Dictionary<string, IndexedState> documents, CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var upserts = 0;
        await foreach (var item in store.ListAsync(cancellationToken))
        {
            seen.Add(item.Key);
            var isCurrent = documents.TryGetValue(item.Key, out var document)
                && document.ETag == item.ETag
                && document.Status is not (DocumentStatus.Deleted or DocumentStatus.Pending);
            if (!isCurrent)
            {
                Enqueue(new ObjectChange(item.Key, ObjectChangeKind.Upsert, item.ETag, item.Size, Sequencer: null));
                upserts++;
            }
        }

        var removals = 0;
        foreach (var document in documents.Values.Where(d => d.Status != DocumentStatus.Deleted && !seen.Contains(d.S3Key)))
        {
            Enqueue(new ObjectChange(document.S3Key, ObjectChangeKind.Remove, ETag: null, Size: null, Sequencer: null));
            removals++;
        }

        IngestionLog.Reconciled(logger, seen.Count, upserts, removals);
    }

    private void Enqueue(ObjectChange change) =>
        jobs.Enqueue<DocumentIngestionJob>(job => job.RunAsync(change, CancellationToken.None));

    private sealed record IndexedState(string S3Key, string? ETag, DocumentStatus Status);
}
