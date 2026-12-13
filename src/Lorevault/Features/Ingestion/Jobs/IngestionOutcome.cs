using Lorevault.Features.Ingestion.Chunking;
using Lorevault.Infrastructure.Persistence.Model;
using Pgvector;

namespace Lorevault.Features.Ingestion.Jobs;

internal sealed record EmbeddedChunk(TextChunk Chunk, Vector Embedding);

/// <summary>What to write for one object: final status, metadata seen in S3 and (for <c>indexed</c>) the chunks.</summary>
internal sealed record IngestionOutcome(
    DocumentStatus Status,
    string? ETag = null,
    string? ContentType = null,
    long Size = 0,
    string? Error = null,
    IReadOnlyList<EmbeddedChunk>? Chunks = null)
{
    public static IngestionOutcome Removed() => new(DocumentStatus.Deleted);

    public static IngestionOutcome Skipped(string error, string? eTag, string? contentType, long size) =>
        new(DocumentStatus.Skipped, eTag, contentType, size, error);
}
