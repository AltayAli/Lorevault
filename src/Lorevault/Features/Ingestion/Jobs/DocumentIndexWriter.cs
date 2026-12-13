using Lorevault.Features.Ingestion.Events;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;

namespace Lorevault.Features.Ingestion.Jobs;

/// <summary>
/// Applies an outcome in one short transaction, serialized per S3 key with an advisory lock. The expensive work
/// (download, embed) happens before, outside the transaction; here the decision is re-checked against the row as it
/// is now, so a slower job never overwrites a newer event's result.
/// </summary>
internal sealed class DocumentIndexWriter(LorevaultDbContext db, TimeProvider timeProvider)
{
    /// <param name="versionAtStart">Row version read before processing (null = no row); guards sync changes.</param>
    /// <returns>False when the change is stale and nothing was written.</returns>
    public async Task<bool> ApplyAsync(
        ObjectChange change, uint? versionAtStart, IngestionOutcome outcome, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({change.Key}))", cancellationToken);

        var document = await db.Documents.SingleOrDefaultAsync(d => d.S3Key == change.Key, cancellationToken);
        if (IsStale(change, versionAtStart, document))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        if (document is null)
        {
            document = new Document { S3Key = change.Key, CreatedAt = now };
            db.Documents.Add(document);
        }
        else
        {
            // Chunks exist only for the current indexed version: always replace, whatever the new status.
            await db.DocumentChunks.Where(c => c.DocumentId == document.Id).ExecuteDeleteAsync(cancellationToken);
        }

        Apply(document, change, outcome, now);
        db.DocumentChunks.AddRange((outcome.Chunks ?? []).Select((chunk, ordinal) => new DocumentChunk
        {
            DocumentId = document.Id,
            Ordinal = ordinal,
            Text = chunk.Chunk.Text,
            TokenCount = chunk.Chunk.TokenCount,
            Embedding = chunk.Embedding,
        }));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Same version already applied: only remember the newer sequencer (duplicate/re-sent event).</summary>
    public async Task<bool> RecordSequencerAsync(string key, string sequencer, CancellationToken cancellationToken)
    {
        var updated = await db.Documents
            .Where(d => d.S3Key == key)
            .ExecuteUpdateAsync(
                set => set.SetProperty(d => d.LastSequencer, sequencer).SetProperty(d => d.UpdatedAt, timeProvider.GetUtcNow()),
                cancellationToken);
        return updated > 0;
    }

    /// <summary>Removes the poller's "enqueued" marker if it still names this event (a newer marker is kept).</summary>
    public Task<int> ClearPendingAsync(string key, string sequencer, CancellationToken cancellationToken) =>
        db.Documents
            .Where(d => d.S3Key == key && d.PendingSequencer == sequencer)
            .ExecuteUpdateAsync(
                set => set.SetProperty(d => d.PendingSequencer, (string?)null).SetProperty(d => d.PendingSince, (DateTimeOffset?)null),
                cancellationToken);

    private static bool IsStale(ObjectChange change, uint? versionAtStart, Document? document) =>
        change.Sequencer is { } sequencer
            ? !Sequencers.IsNewer(sequencer, document?.LastSequencer)
            : document?.Version != versionAtStart;

    private static void Apply(Document document, ObjectChange change, IngestionOutcome outcome, DateTimeOffset now)
    {
        document.Status = outcome.Status;
        document.Error = Truncate(outcome.Error, DocumentConfiguration.ErrorMaxLength);
        document.UpdatedAt = now;
        if (change.Sequencer is not null)
        {
            document.LastSequencer = change.Sequencer;
        }

        if (outcome.Status == DocumentStatus.Deleted)
        {
            return;
        }

        document.ETag = outcome.ETag ?? change.ETag;
        document.ContentType = outcome.ContentType;
        document.SizeBytes = outcome.Size;
        if (outcome.Status is DocumentStatus.Indexed or DocumentStatus.Empty)
        {
            document.IndexedAt = now;
        }
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
