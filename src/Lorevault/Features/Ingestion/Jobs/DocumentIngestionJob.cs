using Hangfire;
using Lorevault.Features.Ingestion.Events;
using Lorevault.Features.Ingestion.Storage;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;

namespace Lorevault.Features.Ingestion.Jobs;

/// <summary>
/// Per-object Hangfire job. Idempotent: duplicates and out-of-order events are dropped by sequencer, an already
/// indexed ETag is not processed twice. Transient failures (S3, Ollama, DB) throw and are retried by Hangfire without
/// touching the stored row; only unreadable files are recorded as <c>failed</c>.
/// </summary>
internal sealed class DocumentIngestionJob(
    LorevaultDbContext db,
    IObjectStore store,
    DocumentProcessor processor,
    DocumentIndexWriter writer,
    ILogger<DocumentIngestionJob> logger)
{
    [AutomaticRetry(Attempts = 5)]
    public async Task RunAsync(ObjectChange change, CancellationToken cancellationToken)
    {
        await ProcessAsync(change, cancellationToken);

        // Finished (applied or dropped): let the poller enqueue this key again. On an exception the marker stays, so
        // the poller does not add duplicates while Hangfire retries; it expires after Ingestion:PendingTimeout.
        if (change.Sequencer is not null)
        {
            await writer.ClearPendingAsync(change.Key, change.Sequencer, cancellationToken);
        }
    }

    private async Task ProcessAsync(ObjectChange change, CancellationToken cancellationToken)
    {
        var current = await db.Documents.AsNoTracking()
            .Where(d => d.S3Key == change.Key)
            .Select(d => new { d.ETag, d.Status, d.LastSequencer, d.Version })
            .SingleOrDefaultAsync(cancellationToken);

        if (change.Sequencer is { } sequencer && !Sequencers.IsNewer(sequencer, current?.LastSequencer))
        {
            IngestionLog.StaleChange(logger, change.Key, sequencer, current?.LastSequencer);
            return;
        }

        IngestionOutcome? outcome;
        if (change.Kind == ObjectChangeKind.Remove)
        {
            if (change.IsSync && await store.ExistsAsync(change.Key, cancellationToken))
            {
                IngestionLog.ObjectStillExists(logger, change.Key);
                return;
            }

            outcome = IngestionOutcome.Removed();
        }
        else
        {
            if (current is not null && current.ETag == change.ETag && current.Status is (DocumentStatus.Indexed or DocumentStatus.Empty))
            {
                if (change.Sequencer is not null)
                {
                    await writer.RecordSequencerAsync(change.Key, change.Sequencer, cancellationToken);
                }

                IngestionLog.AlreadyIndexed(logger, change.Key, change.ETag);
                return;
            }

            outcome = await processor.ProcessAsync(change, cancellationToken);
            if (outcome is null)
            {
                return;
            }
        }

        if (await writer.ApplyAsync(change, current?.Version, outcome, cancellationToken))
        {
            LogApplied(change, outcome);
        }
        else
        {
            IngestionLog.SupersededWhileProcessing(logger, change.Key);
        }
    }

    private void LogApplied(ObjectChange change, IngestionOutcome outcome)
    {
        switch (outcome.Status)
        {
            case DocumentStatus.Indexed:
                IngestionLog.Indexed(logger, change.Key, outcome.ETag, outcome.Chunks?.Count ?? 0);
                break;
            case DocumentStatus.Deleted:
                IngestionLog.Removed(logger, change.Key);
                break;
            case DocumentStatus.Skipped or DocumentStatus.Failed:
                IngestionLog.NotIndexed(logger, change.Key, outcome.Status, outcome.Error);
                break;
            default:
                IngestionLog.Applied(logger, change.Key, outcome.Status);
                break;
        }
    }
}
