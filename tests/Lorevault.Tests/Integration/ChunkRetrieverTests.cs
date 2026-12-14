using Lorevault.Features.Chat;
using Lorevault.Features.Chat.Retrieval;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pgvector;

namespace Lorevault.Tests.Integration;

/// <summary>
/// The chunk table is shared with other integration tests (their vectors are single axes). Queries here point along
/// a four-axis diagonal of high axes, so any foreign chunk scores at most 0.5 and stays below the thresholds used.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ChunkRetrieverTests(LorevaultApiFactory factory)
{
    private const int A = 1000, B = 1001, C = 1002, D = 1003, E = 1004;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly float[] Query = Vec((A, 1), (B, 1), (C, 1), (D, 1));

    [Fact]
    public async Task Returns_chunks_above_the_threshold_best_first()
    {
        var ids = await SeedAsync(
            ("exact", Query),                              // 1.0
            ("close", Vec((A, 1), (B, 1), (C, 1))),        // ~0.87
            ("half", Vec((A, 1), (E, 1))),                 // ~0.35 → below threshold
            ("scaled", Vec((A, 9), (B, 9), (C, 9), (D, 9), (E, 3)))); // ~0.95, length ignored

        var result = await RetrieveAsync(new ChatRagOptions { TopK = 10, MinScore = 0.6 });

        result.Chunks.Select(c => c.Text).Should().StartWith(["exact", "scaled", "close"]);
        result.Chunks.Should().NotContain(c => c.Text == "half");
        result.Chunks.Should().OnlyContain(c => c.Score >= 0.6);
        result.Chunks[0].Score.Should().BeApproximately(1.0, 1e-5);
        result.Chunks[0].Id.Should().Be(ids["exact"]);
        result.BestScore.Should().BeApproximately(1.0, 1e-5);
    }

    [Fact]
    public async Task Top_k_limits_the_candidates()
    {
        await SeedAsync(("k1", Query), ("k2", Vec((A, 1), (B, 1), (C, 1), (D, 0.9f))), ("k3", Vec((A, 1), (B, 1), (C, 1))));

        var result = await RetrieveAsync(new ChatRagOptions { TopK = 2, MinScore = 0.6 });

        result.Chunks.Select(c => c.Text).Should().Equal("k1", "k2");
    }

    [Fact]
    public async Task Weak_matches_are_rejected_but_the_best_score_is_reported()
    {
        await SeedAsync(("weak", Vec((A, 1), (E, 3))));

        var result = await RetrieveAsync(new ChatRagOptions { TopK = 50, MinScore = 0.99 }, Vec((A, 2), (E, 3)));

        result.Chunks.Should().BeEmpty();
        result.BestScore.Should().BeGreaterThan(0.9).And.BeLessThan(0.99);
    }

    [Fact]
    public async Task Top_k_above_ef_search_still_returns_k_rows_through_the_hnsw_index()
    {
        var chunks = Enumerable.Range(0, 60).Select(i => ($"many-{i}", Vec((A, 1), (B, 1), (C, 1), (D, 1), (E, i / 100f)))).ToArray();
        await SeedAsync(chunks);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();

        // Force the index (a table this small would be seq-scanned) and turn off iterative scans (pgvector 1.0 default
        // strict_order keeps scanning past ef_search): an HNSW scan then returns at most ef_search rows, so 50 rows
        // prove the retriever raised ef_search (configured 10, server default 40) to TopK.
        await db.Database.OpenConnectionAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("SET enable_seqscan = off; SET hnsw.iterative_scan = off", Ct);
        var plan = await ExplainAsync(db);

        var result = await Retriever(scope, new ChatRagOptions { TopK = 50, MinScore = 0.9, HnswEfSearch = 10 }, Query)
            .RetrieveAsync("question", Ct);
        var efSearchAfter = await db.Database.SqlQueryRaw<string>("SELECT current_setting('hnsw.ef_search') AS \"Value\"").SingleAsync(Ct);

        plan.Should().Contain(line => line.Contains("ix_document_chunks_embedding", StringComparison.Ordinal));
        result.Chunks.Should().HaveCount(50);
        efSearchAfter.Should().Be("40", "SET LOCAL must not leak to the pooled connection");
    }

    [Fact]
    public async Task Wrong_embedding_size_fails_loudly()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var retriever = Retriever(scope, new ChatRagOptions(), new float[8]);

        var act = () => retriever.RetrieveAsync("question", Ct);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*8 dimensions*");
    }

    private static async Task<List<string>> ExplainAsync(LorevaultDbContext db)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "EXPLAIN SELECT id FROM app.document_chunks ORDER BY embedding <=> @q LIMIT 50";
        command.Parameters.Add(new Npgsql.NpgsqlParameter("q", new Vector(Query)));
        var lines = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    private async Task<RetrievalResult> RetrieveAsync(ChatRagOptions options, float[]? query = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await Retriever(scope, options, query ?? Query).RetrieveAsync("question", Ct);
    }

    private static ChunkRetriever Retriever(AsyncServiceScope scope, ChatRagOptions options, float[] query) => new(
        scope.ServiceProvider.GetRequiredService<LorevaultDbContext>(),
        new FixedEmbedder(query),
        Options.Create(options),
        NullLogger<ChunkRetriever>.Instance);

    /// <summary>Stores one indexed document with the given chunks; removes earlier chunks seeded by this class.</summary>
    private async Task<Dictionary<string, long>> SeedAsync(params (string Text, float[] Vector)[] chunks)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        await db.Documents.Where(d => d.S3Key.StartsWith("retriever-tests/")).ExecuteDeleteAsync(Ct);

        var document = new Document { S3Key = $"retriever-tests/{Guid.NewGuid():N}.txt", Status = DocumentStatus.Indexed };
        document.Chunks.AddRange(chunks.Select((c, i) => new DocumentChunk
        {
            Ordinal = i,
            Text = c.Text,
            Embedding = new Vector(c.Vector),
            TokenCount = 1,
        }));
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Chunks.ToDictionary(c => c.Text, c => c.Id);
    }

    private static float[] Vec(params (int Index, float Value)[] components)
    {
        var values = new float[DocumentChunk.EmbeddingDimensions];
        foreach (var (index, value) in components)
        {
            values[index] = value;
        }

        return values;
    }

    private sealed class FixedEmbedder(float[] vector) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(values.Select(_ => new Embedding<float>(vector))));

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
