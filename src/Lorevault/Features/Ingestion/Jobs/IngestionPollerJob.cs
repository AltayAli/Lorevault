using Hangfire;
using Lorevault.Features.Ingestion.Events;
using Lorevault.Infrastructure.Aws;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Ingestion.Jobs;

/// <summary>
/// Recurring (every minute): reads events after <c>cursor − overlap</c>, keeps the newest event per key, drops those
/// already applied or already enqueued (pending marker), enqueues one <see cref="DocumentIngestionJob"/> each and only
/// then advances the cursor.
/// </summary>
internal sealed class IngestionPollerJob(
    LorevaultDbContext db,
    IS3EventSource events,
    IBackgroundJobClient jobs,
    IOptions<AwsOptions> awsOptions,
    IOptions<IngestionOptions> ingestionOptions,
    TimeProvider timeProvider,
    ILogger<IngestionPollerJob> logger)
{
    public const string RecurringJobId = "ingestion-poll";
    private const int LockTimeoutSeconds = 60;

    // A missed run is harmless (next minute re-reads): no retries, and failed runs are deleted instead of piling up
    // in the Failed list (one per minute). The error itself is still logged by Hangfire.
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    [DisableConcurrentExecution(LockTimeoutSeconds)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var cursorName = awsOptions.Value.BucketName;
        var cursor = await db.IngestionCursors.AsNoTracking()
            .Where(c => c.Name == cursorName)
            .Select(c => c.LastSortKey)
            .SingleOrDefaultAsync(cancellationToken);

        IReadOnlyList<S3ObjectEvent> batch;
        try
        {
            batch = await events.ReadAfterAsync(SortKeys.PollStart(cursor, ingestionOptions.Value.PollOverlap), cancellationToken);
        }
        catch (MissingAwsCredentialsException)
        {
            IngestionLog.AwsNotConfigured(logger, "poll");
            return;
        }

        if (batch.Count == 0)
        {
            return;
        }

        var enqueued = await EnqueueNewestPerKeyAsync(batch, cancellationToken);
        var newCursor = batch.Select(e => e.SortKey).Max(StringComparer.Ordinal)!;
        await AdvanceCursorAsync(cursorName, newCursor, cancellationToken);
        IngestionLog.Polled(logger, batch.Count, enqueued, newCursor);
    }

    private async Task<int> EnqueueNewestPerKeyAsync(IReadOnlyList<S3ObjectEvent> batch, CancellationToken cancellationToken)
    {
        // Sequencers order events of one key only, which is exactly the scope compared here.
        var newest = batch
            .GroupBy(e => e.Key, StringComparer.Ordinal)
            .Select(g => g.Aggregate((a, b) => Sequencers.Compare(b.Sequencer, a.Sequencer) > 0 ? b : a))
            .ToList();

        var keys = newest.Select(e => e.Key).ToList();
        var documents = await db.Documents
            .Where(d => keys.Contains(d.S3Key))
            .ToDictionaryAsync(d => d.S3Key, StringComparer.Ordinal, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var pendingFreshAfter = now - ingestionOptions.Value.PendingTimeout;
        var toEnqueue = new List<S3ObjectEvent>();
        foreach (var e in newest)
        {
            var document = documents.GetValueOrDefault(e.Key);
            if (!Sequencers.IsNewer(e.Sequencer, document?.LastSequencer) || IsAlreadyPending(document, e.Sequencer, pendingFreshAfter))
            {
                continue;
            }

            if (document is null)
            {
                document = new Document { S3Key = e.Key, CreatedAt = now, UpdatedAt = now };
                db.Documents.Add(document);
            }

            document.PendingSequencer = e.Sequencer;
            document.PendingSince = now;
            toEnqueue.Add(e);
        }

        // Markers first: if this fails nothing is enqueued and the next run retries; if enqueueing fails after it, the
        // markers expire after PendingTimeout (and the hourly reconcile covers the objects meanwhile).
        await db.SaveChangesAsync(cancellationToken);
        foreach (var e in toEnqueue)
        {
            var change = new ObjectChange(
                e.Key, e.Kind == S3EventKind.Created ? ObjectChangeKind.Upsert : ObjectChangeKind.Remove, e.ETag, e.Size, e.Sequencer);
            jobs.Enqueue<DocumentIngestionJob>(job => job.RunAsync(change, CancellationToken.None));
        }

        return toEnqueue.Count;
    }

    private static bool IsAlreadyPending(Document? document, string sequencer, DateTimeOffset freshAfter) =>
        document?.PendingSequencer is { } pending
        && document.PendingSince > freshAfter
        && Sequencers.Compare(pending, sequencer) >= 0;

    /// <summary>
    /// Upsert that never moves the cursor backwards (e.g. a slow run finishing after a faster one). Byte-order collation:
    /// the default (glibc locale) collation ignores punctuation such as <c>-</c>, <c>:</c> and <c>#</c> at first pass.
    /// </summary>
    private Task<int> AdvanceCursorAsync(string name, string sortKey, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO app.ingestion_cursor (name, last_sort_key, updated_at)
            VALUES ({name}, {sortKey}, {timeProvider.GetUtcNow()})
            ON CONFLICT (name) DO UPDATE
                SET last_sort_key = excluded.last_sort_key, updated_at = excluded.updated_at
                WHERE ingestion_cursor.last_sort_key COLLATE "C" < excluded.last_sort_key COLLATE "C"
            """,
            cancellationToken);
}
