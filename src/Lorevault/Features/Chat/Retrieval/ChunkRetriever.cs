using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Lorevault.Features.Chat.Retrieval;

/// <summary>Embeds the question and returns the nearest indexed chunks by cosine similarity.</summary>
internal sealed class ChunkRetriever(
    LorevaultDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IOptions<ChatRagOptions> options,
    ILogger<ChunkRetriever> logger)
{
    public async Task<RetrievalResult> RetrieveAsync(string question, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var settings = options.Value;
        var query = await EmbedAsync(question, cancellationToken);
        var candidates = await SearchAsync(query, settings, cancellationToken);

        // Threshold in C#, not in SQL: a WHERE on the distance post-filters the HNSW scan and can return fewer than k rows.
        var ranked = candidates
            .Where(c => !double.IsNaN(c.Distance)) // zero vector → undefined cosine
            .Select(c => new RetrievedChunk(c.Id, c.Text, 1 - c.Distance))
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Id)
            .ToList();
        var accepted = ranked.Where(c => c.Score >= settings.MinScore).ToList();
        var bestScore = ranked.Count == 0 ? (double?)null : ranked[0].Score;

        ChatLog.Retrieved(logger, ranked.Count, accepted.Count, settings.MinScore, bestScore);
        return new RetrievalResult(accepted, bestScore);
    }

    private async Task<Vector> EmbedAsync(string question, CancellationToken cancellationToken)
    {
        var embedding = await embedder.GenerateVectorAsync(question, cancellationToken: cancellationToken);
        if (embedding.Length != DocumentChunk.EmbeddingDimensions)
        {
            throw new InvalidOperationException(
                $"Embedding model returned {embedding.Length} dimensions; document_chunks.embedding is vector({DocumentChunk.EmbeddingDimensions}).");
        }

        return new Vector(embedding);
    }

    private async Task<List<Candidate>> SearchAsync(Vector query, ChatRagOptions settings, CancellationToken cancellationToken)
    {
        var efSearch = Math.Max(settings.HnswEfSearch, settings.TopK);

        // set_config(..., is_local: true) = SET LOCAL: scoped to this transaction, so pooled connections keep the default.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT set_config('hnsw.ef_search', {efSearch.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true)",
            cancellationToken);

        // Single ORDER BY key so the HNSW index serves the query; ties are broken in memory.
        var candidates = await db.DocumentChunks
            .AsNoTracking()
            .OrderBy(c => c.Embedding.CosineDistance(query))
            .Take(settings.TopK)
            .Select(c => new Candidate(c.Id, c.Text, c.Embedding.CosineDistance(query)))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return candidates;
    }

    private sealed record Candidate(long Id, string Text, double Distance);
}
