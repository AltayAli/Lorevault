using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class DocumentModelTests(LorevaultApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chunk_embeddings_have_an_hnsw_cosine_index()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);

        var indexDef = await db.Database
            .SqlQuery<string>($"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE schemaname = 'app' AND indexname = 'ix_document_chunks_embedding'")
            .SingleAsync(Ct);

        indexDef.Should().Contain("USING hnsw").And.Contain("vector_cosine_ops")
            .And.Contain("m='16'").And.Contain("ef_construction='64'");
    }

    [Fact]
    public async Task Document_with_chunks_round_trips_and_stores_status_in_lower_case()
    {
        var document = NewDocument(DocumentStatus.Indexed);
        document.Chunks.Add(NewChunk(0, Axis(0)));
        document.Chunks.Add(NewChunk(1, Axis(1)));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = Db(scope);
            db.Documents.Add(document);
            await db.SaveChangesAsync(Ct);
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var readDb = Db(readScope);
        var loaded = await readDb.Documents.Include(d => d.Chunks).SingleAsync(d => d.Id == document.Id, Ct);
        var rawStatus = await readDb.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM app.documents WHERE id = {document.Id}")
            .SingleAsync(Ct);

        loaded.S3Key.Should().Be(document.S3Key);
        loaded.Status.Should().Be(DocumentStatus.Indexed);
        loaded.Version.Should().NotBe(0u);
        loaded.Chunks.Select(c => c.Ordinal).Should().BeEquivalentTo([0, 1]);
        loaded.Chunks.Single(c => c.Ordinal == 1).Embedding.ToArray().Should().Equal(Axis(1).ToArray());
        rawStatus.Should().Be("indexed");
    }

    [Fact]
    public async Task Nearest_chunk_by_cosine_distance_ignores_vector_length()
    {
        var document = NewDocument(DocumentStatus.Indexed);
        document.Chunks.Add(NewChunk(0, Axis(0, 10f)));
        document.Chunks.Add(NewChunk(1, Axis(1)));
        document.Chunks.Add(NewChunk(2, Axis(2)));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);

        // Mostly along axis 0 but much shorter than chunk 0: L2 would pick another chunk, cosine picks 0.
        var query = Mixed((0, 0.9f), (1, 0.1f));
        var nearest = await db.DocumentChunks
            .Where(c => c.DocumentId == document.Id)
            .OrderBy(c => c.Embedding.CosineDistance(query))
            .Select(c => c.Ordinal)
            .FirstAsync(Ct);

        nearest.Should().Be(0);
    }

    [Fact]
    public async Task S3_key_is_unique()
    {
        var key = $"docs/{Guid.NewGuid():N}.md";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(NewDocument(DocumentStatus.Pending, key));
        await db.SaveChangesAsync(Ct);
        db.Documents.Add(NewDocument(DocumentStatus.Pending, key));

        var act = () => db.SaveChangesAsync(Ct);

        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task Chunk_ordinal_is_unique_per_document()
    {
        var document = NewDocument(DocumentStatus.Indexed);
        document.Chunks.Add(NewChunk(0, Axis(0)));
        document.Chunks.Add(NewChunk(0, Axis(1)));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(document);

        var act = () => db.SaveChangesAsync(Ct);

        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task Embedding_with_wrong_dimension_is_rejected()
    {
        var document = NewDocument(DocumentStatus.Indexed);
        document.Chunks.Add(NewChunk(0, new Vector(Enumerable.Repeat(1f, 3).ToArray())));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(document);

        var act = () => db.SaveChangesAsync(Ct);

        // pgvector: "expected 1024 dimensions, not 3"
        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.DataException);
    }

    [Theory]
    [InlineData("archived", 0, "docs/a.txt", 1)]
    [InlineData("pending", -1, "docs/a.txt", 1)]
    [InlineData("pending", 0, "", 1)]
    // 513 x 'ş' = 513 characters but 1026 UTF-8 bytes: over the S3 limit of 1024 bytes.
    [InlineData("pending", 0, "ş", 513)]
    public async Task Check_constraints_reject_invalid_document_rows(string status, long size, string keyPart, int keyRepeat)
    {
        var key = string.Concat(Enumerable.Repeat(keyPart, keyRepeat));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);

        var act = () => db.Database.ExecuteSqlAsync(
            $"INSERT INTO app.documents (id, s3_key, size_bytes, status) VALUES ({Guid.NewGuid()}, {key}, {size}, {status})", Ct);

        (await act.Should().ThrowAsync<PostgresException>())
            .Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(0, 0)]
    public async Task Check_constraints_reject_invalid_chunks(int ordinal, int tokenCount)
    {
        var document = NewDocument(DocumentStatus.Indexed);
        document.Chunks.Add(new DocumentChunk { Ordinal = ordinal, Text = "x", Embedding = Axis(0), TokenCount = tokenCount });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(document);

        var act = () => db.SaveChangesAsync(Ct);

        (await act.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Multibyte_s3_key_up_to_1024_bytes_is_accepted()
    {
        // 512 x 'ş' = 1024 UTF-8 bytes, exactly the S3 limit.
        var key = new string('ş', 512);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        await db.Documents.Where(d => d.S3Key == key).ExecuteDeleteAsync(Ct);
        db.Documents.Add(NewDocument(DocumentStatus.Pending, key));

        var act = () => db.SaveChangesAsync(Ct);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Timestamps_default_to_now_when_not_set()
    {
        var document = new Document { S3Key = $"docs/{Guid.NewGuid():N}.txt" };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = Db(scope);
            db.Documents.Add(document);
            await db.SaveChangesAsync(Ct);
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var loaded = await Db(readScope).Documents.SingleAsync(d => d.Id == document.Id, Ct);

        loaded.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        loaded.UpdatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        loaded.Status.Should().Be(DocumentStatus.Pending);
    }

    [Fact]
    public async Task Deleting_a_document_deletes_its_chunks()
    {
        var document = NewDocument(DocumentStatus.Indexed);
        document.Chunks.Add(NewChunk(0, Axis(0)));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);

        await db.Documents.Where(d => d.Id == document.Id).ExecuteDeleteAsync(Ct);

        (await db.DocumentChunks.CountAsync(c => c.DocumentId == document.Id, Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Concurrent_update_of_the_same_document_is_detected()
    {
        var document = NewDocument(DocumentStatus.Pending);
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var seedDb = Db(seedScope);
            seedDb.Documents.Add(document);
            await seedDb.SaveChangesAsync(Ct);
        }

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var dbA = Db(scopeA);
        var dbB = Db(scopeB);
        var first = await dbA.Documents.SingleAsync(d => d.Id == document.Id, Ct);
        var second = await dbB.Documents.SingleAsync(d => d.Id == document.Id, Ct);
        first.Status = DocumentStatus.Indexed;
        second.Status = DocumentStatus.Failed;
        await dbA.SaveChangesAsync(Ct);

        var act = () => dbB.SaveChangesAsync(Ct);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [Fact]
    public async Task Ingestion_cursor_round_trips()
    {
        var name = $"bucket-{Guid.NewGuid():N}";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = Db(scope);
            db.IngestionCursors.Add(new IngestionCursor { Name = name, LastSortKey = "2026-12-13T10:00:00.000Z#00A1", UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
            var cursor = await db.IngestionCursors.SingleAsync(c => c.Name == name, Ct);
            cursor.LastSortKey = "2026-12-13T10:01:00.000Z#00B2";
            await db.SaveChangesAsync(Ct);
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var loaded = await Db(readScope).IngestionCursors.SingleAsync(c => c.Name == name, Ct);

        loaded.LastSortKey.Should().Be("2026-12-13T10:01:00.000Z#00B2");
    }

    private static LorevaultDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();

    private static Document NewDocument(DocumentStatus status, string? key = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new Document
        {
            S3Key = key ?? $"docs/{Guid.NewGuid():N}.md",
            ETag = "\"9b2cf535f27731c974343645a3985328\"",
            SizeBytes = 42,
            ContentType = "text/markdown",
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private static DocumentChunk NewChunk(int ordinal, Vector embedding) =>
        new() { Ordinal = ordinal, Text = $"chunk {ordinal}", Embedding = embedding, TokenCount = 2 };

    private static Vector Axis(int index, float length = 1f) => Mixed((index, length));

    private static Vector Mixed(params (int Index, float Value)[] components)
    {
        var values = new float[DocumentChunk.EmbeddingDimensions];
        foreach (var (index, value) in components)
        {
            values[index] = value;
        }

        return new Vector(values);
    }
}
