using Pgvector;

namespace Lorevault.Infrastructure.Persistence.Model;

internal sealed class DocumentChunk
{
    /// <summary>Embedding size of <c>bge-m3</c>; the column is <c>vector(1024)</c>, so a different model needs a migration.</summary>
    public const int EmbeddingDimensions = 1024;

    public long Id { get; init; }

    public Guid DocumentId { get; init; }

    /// <summary>Zero-based position of the chunk inside the document.</summary>
    public int Ordinal { get; init; }

    public required string Text { get; init; }

    public required Vector Embedding { get; init; }

    public int TokenCount { get; init; }
}
