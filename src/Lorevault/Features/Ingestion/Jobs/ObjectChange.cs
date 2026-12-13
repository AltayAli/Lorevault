namespace Lorevault.Features.Ingestion.Jobs;

internal enum ObjectChangeKind
{
    Upsert,
    Remove,
}

/// <summary>
/// Work item for <see cref="DocumentIngestionJob"/> (serialized into the Hangfire job, so plain data only).
/// With a <see cref="Sequencer"/> it comes from an S3 event and is ordered against other events of the key; without
/// one it is a reconcile "sync to the bucket's current state" that only applies if nothing else changed the row meanwhile.
/// </summary>
/// <param name="ETag">Expected version (no quotes) for upserts.</param>
/// <param name="Size">Size as reported by the event or listing; lets oversize objects be skipped without a download.</param>
internal sealed record ObjectChange(string Key, ObjectChangeKind Kind, string? ETag, long? Size, string? Sequencer)
{
    public bool IsSync => Sequencer is null;
}
