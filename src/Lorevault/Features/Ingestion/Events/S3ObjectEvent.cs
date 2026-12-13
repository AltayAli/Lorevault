namespace Lorevault.Features.Ingestion.Events;

internal enum S3EventKind
{
    Created,
    Removed,
}

/// <summary>One S3 notification as stored in DynamoDB by the <c>S3Notifier</c> Lambda.</summary>
/// <param name="Key">Object key, already URL-decoded by the Lambda.</param>
/// <param name="ETag">ETag without quotes; null for removals.</param>
internal sealed record S3ObjectEvent(
    string SortKey,
    S3EventKind Kind,
    string Key,
    string? ETag,
    long? Size,
    string Sequencer);
