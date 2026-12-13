namespace Lorevault.Infrastructure.Persistence.Model;

/// <summary>One S3 object known to the index. Identity is the S3 key; the row survives deletion as <see cref="DocumentStatus.Deleted"/>.</summary>
internal sealed class Document
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required string S3Key { get; init; }

    /// <summary>ETag of the last processed version; null until a create event is processed.</summary>
    public string? ETag { get; set; }

    public long SizeBytes { get; set; }

    public string? ContentType { get; set; }

    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;

    /// <summary>
    /// S3 sequencer of the last applied event for this key, create or remove (higher wins, so a late create after a
    /// remove is a no-op). Hex of varying length: compare only after zero-padding to equal length.
    /// </summary>
    public string? LastSequencer { get; set; }

    /// <summary>Reason for <see cref="DocumentStatus.Failed"/> / <see cref="DocumentStatus.Skipped"/>; null otherwise.</summary>
    public string? Error { get; set; }

    /// <summary>
    /// Sequencer of an event enqueued but not finished yet; the poller does not enqueue it again while the marker is
    /// fresh (a large document can take longer than one poll interval). Cleared when the event is applied or dropped.
    /// </summary>
    public string? PendingSequencer { get; set; }

    public DateTimeOffset? PendingSince { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? IndexedAt { get; set; }

    /// <summary>Postgres <c>xmin</c>: optimistic concurrency between ingestion jobs for the same key.</summary>
    public uint Version { get; init; }

    public List<DocumentChunk> Chunks { get; init; } = [];
}
