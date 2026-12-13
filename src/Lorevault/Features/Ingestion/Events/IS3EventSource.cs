namespace Lorevault.Features.Ingestion.Events;

internal interface IS3EventSource
{
    /// <summary>Events of the configured bucket with a sort key above <paramref name="exclusiveStartSortKey"/> (null = all), in sort-key order.</summary>
    Task<IReadOnlyList<S3ObjectEvent>> ReadAfterAsync(string? exclusiveStartSortKey, CancellationToken cancellationToken);
}
