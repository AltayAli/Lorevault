using System.Text;
using Lorevault.Features.Ingestion;
using Lorevault.Features.Ingestion.Jobs;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Integration;

/// <summary>Per-object job against the real schema, with an in-memory bucket and a deterministic embedder.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class IngestionJobTests(LorevaultApiFactory factory) : IDisposable
{
    private const long MaxBytes = 1024;
    private const string LongText = "Lorevault answers questions only from stored documents. "
        + "Each paragraph here is long enough to need more than one chunk.\n\n"
        + "Second paragraph talks about ingestion, chunking and embeddings in some detail.\n\n"
        + "Third paragraph closes the document with a final remark about retrieval.";

    private readonly FakeObjectStore store = new();
    private readonly FakeEmbedder embedder = new();
    private readonly string prefix = $"it-{Guid.NewGuid():N}/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Created_event_indexes_the_document_and_records_its_sequencer()
    {
        var key = Key("guide.txt");
        var eTag = store.Put(key, LongText);

        await RunAsync(Upsert(key, eTag, "0A"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Indexed);
        document.ETag.Should().Be(eTag);
        document.LastSequencer.Should().Be("0A");
        document.ContentType.Should().Be("text/plain");
        document.SizeBytes.Should().Be(Encoding.UTF8.GetByteCount(LongText));
        document.IndexedAt.Should().NotBeNull();
        document.Chunks.Should().HaveCountGreaterThan(1);
        document.Chunks.Select(c => c.Ordinal).Should().BeEquivalentTo(Enumerable.Range(0, document.Chunks.Count));
        document.Chunks.Should().AllSatisfy(c => c.TokenCount.Should().BeInRange(1, 64));
    }

    [Fact]
    public async Task Same_event_delivered_twice_is_processed_once()
    {
        var key = Key("dup.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Upsert(key, eTag, "0A"));
        var callsAfterFirst = embedder.Calls;

        await RunAsync(Upsert(key, eTag, "0A"));

        embedder.Calls.Should().Be(callsAfterFirst);
        store.Downloads.Should().ContainSingle();
    }

    [Fact]
    public async Task Newer_event_for_an_indexed_etag_only_records_the_sequencer()
    {
        var key = Key("same.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Upsert(key, eTag, "0A"));

        await RunAsync(Upsert(key, eTag, "0B"));

        (await LoadAsync(key)).LastSequencer.Should().Be("0B");
        store.Downloads.Should().ContainSingle();
    }

    [Fact]
    public async Task Late_create_after_a_remove_is_ignored()
    {
        var key = Key("late.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Upsert(key, eTag, "0A"));
        await RunAsync(Remove(key, "0C"));

        await RunAsync(Upsert(key, eTag, "0B"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Deleted);
        document.LastSequencer.Should().Be("0C");
        document.Chunks.Should().BeEmpty();
    }

    [Fact]
    public async Task Remove_for_an_unknown_key_leaves_a_tombstone_that_blocks_older_creates()
    {
        var key = Key("tomb.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Remove(key, "05"));

        await RunAsync(Upsert(key, eTag, "04"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Deleted);
        store.Downloads.Should().BeEmpty();
    }

    [Fact]
    public async Task New_version_replaces_all_chunks()
    {
        var key = Key("versioned.md");
        var first = store.Put(key, LongText, "text/markdown");
        await RunAsync(Upsert(key, first, "01"));

        var second = store.Put(key, "Short replacement.", "text/markdown");
        await RunAsync(Upsert(key, second, "02"));

        var document = await LoadAsync(key);
        document.ETag.Should().Be(second);
        document.Chunks.Should().ContainSingle().Which.Text.Should().Be("Short replacement.");
    }

    [Fact]
    public async Task Oversize_object_from_the_event_is_skipped_without_download()
    {
        var key = Key("big.txt");

        await RunAsync(new ObjectChange(key, ObjectChangeKind.Upsert, "e1", MaxBytes + 1, "01"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Skipped);
        document.Error.Should().Contain("limit");
        store.Downloads.Should().BeEmpty();
    }

    [Fact]
    public async Task Object_larger_than_the_event_claimed_is_skipped()
    {
        var key = Key("grown.txt");
        var eTag = store.Put(key, new string('x', (int)MaxBytes + 10));

        await RunAsync(new ObjectChange(key, ObjectChangeKind.Upsert, eTag, 10, "01"));

        (await LoadAsync(key)).Status.Should().Be(DocumentStatus.Skipped);
    }

    [Theory]
    [InlineData("doc.pdf", "text/plain", "Content type")]
    [InlineData("image.png", "image/png", "extension")]
    public async Task Disallowed_type_is_skipped_with_a_reason(string name, string contentType, string reason)
    {
        var key = Key(name);
        var eTag = store.Put(key, "content", contentType);

        await RunAsync(Upsert(key, eTag, "01"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Skipped);
        document.Error.Should().Contain(reason);
        document.Chunks.Should().BeEmpty();
    }

    [Fact]
    public async Task Corrupt_file_is_marked_failed_and_not_retried()
    {
        var key = Key("broken.pdf");
        var eTag = store.Put(key, "not a pdf", "application/pdf");

        await RunAsync(Upsert(key, eTag, "01"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Failed);
        document.Error.Should().Be("PDF is malformed.");
        document.LastSequencer.Should().Be("01");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\n  \t ")]
    public async Task File_without_text_is_marked_empty(string content)
    {
        var key = Key("blank.txt");
        var eTag = store.Put(key, content);

        await RunAsync(Upsert(key, eTag, "01"));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Empty);
        document.Chunks.Should().BeEmpty();
        embedder.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Object_changed_since_the_event_writes_nothing()
    {
        var key = Key("moving.txt");
        store.Put(key, "newer content");

        await RunAsync(Upsert(key, "stale-etag", "01"));

        (await TryLoadAsync(key)).Should().BeNull();
    }

    [Fact]
    public async Task Embedding_failure_throws_for_retry_and_keeps_the_indexed_version()
    {
        var key = Key("retry.txt");
        var first = store.Put(key, LongText);
        await RunAsync(Upsert(key, first, "01"));
        var second = store.Put(key, "Updated text.");
        embedder.FailWith = new HttpRequestException("ollama down");

        var act = () => RunAsync(Upsert(key, second, "02"));

        await act.Should().ThrowAsync<HttpRequestException>();
        var document = await LoadAsync(key);
        document.ETag.Should().Be(first);
        document.LastSequencer.Should().Be("01");
        document.Chunks.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Embedding_with_the_wrong_dimension_is_a_configuration_error()
    {
        var key = Key("dims.txt");
        var eTag = store.Put(key, LongText);

        using var wrongModel = new FakeEmbedder(dimensions: 768);
        var act = () => RunAsync(Upsert(key, eTag, "01"), wrongModel);

        (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*768 dimensions*");
    }

    [Fact]
    public async Task Sync_remove_is_skipped_while_the_object_still_exists()
    {
        var key = Key("still.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Upsert(key, eTag, "01"));

        await RunAsync(new ObjectChange(key, ObjectChangeKind.Remove, null, null, Sequencer: null));

        (await LoadAsync(key)).Status.Should().Be(DocumentStatus.Indexed);
    }

    [Fact]
    public async Task Sync_upsert_indexes_and_sync_remove_deletes_when_the_object_is_gone()
    {
        var key = Key("sync.txt");
        var eTag = store.Put(key, LongText);

        await RunAsync(new ObjectChange(key, ObjectChangeKind.Upsert, eTag, null, Sequencer: null));
        (await LoadAsync(key)).Status.Should().Be(DocumentStatus.Indexed);

        store.Delete(key);
        await RunAsync(new ObjectChange(key, ObjectChangeKind.Remove, null, null, Sequencer: null));

        var document = await LoadAsync(key);
        document.Status.Should().Be(DocumentStatus.Deleted);
        document.LastSequencer.Should().BeNull();
        document.Chunks.Should().BeEmpty();
    }

    [Fact]
    public async Task Writer_discards_a_sync_result_when_the_row_changed_during_processing()
    {
        var key = Key("race.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Upsert(key, eTag, "01"));
        var staleVersion = (await LoadAsync(key)).Version - 1;

        await using var scope = factory.Services.CreateAsyncScope();
        var writer = new DocumentIndexWriter(Db(scope), TimeProvider.System);
        var applied = await writer.ApplyAsync(
            new ObjectChange(key, ObjectChangeKind.Remove, null, null, null), staleVersion, IngestionOutcome.Removed(), Ct);

        applied.Should().BeFalse();
        (await LoadAsync(key)).Status.Should().Be(DocumentStatus.Indexed);
    }

    [Fact]
    public async Task Writer_discards_a_result_older_than_the_stored_sequencer()
    {
        var key = Key("older.txt");
        var eTag = store.Put(key, LongText);
        await RunAsync(Upsert(key, eTag, "0F"));

        await using var scope = factory.Services.CreateAsyncScope();
        var writer = new DocumentIndexWriter(Db(scope), TimeProvider.System);
        var applied = await writer.ApplyAsync(Remove(key, "0E"), null, IngestionOutcome.Removed(), Ct);

        applied.Should().BeFalse();
    }

    [Fact]
    public async Task Finished_job_clears_its_pending_marker_but_keeps_a_newer_one()
    {
        var key = Key("pending.txt");
        var eTag = store.Put(key, LongText);
        await SetPendingAsync(key, "01");
        await RunAsync(Upsert(key, eTag, "01"));
        (await LoadAsync(key)).PendingSequencer.Should().BeNull();

        await SetPendingAsync(key, "03");
        await RunAsync(Upsert(key, eTag, "02"));

        var document = await LoadAsync(key);
        document.PendingSequencer.Should().Be("03");
        document.LastSequencer.Should().Be("02");
    }

    [Fact]
    public async Task Failed_job_keeps_its_pending_marker_for_the_retry()
    {
        var key = Key("pending-fail.txt");
        var eTag = store.Put(key, LongText);
        await SetPendingAsync(key, "01");
        embedder.FailWith = new HttpRequestException("ollama down");

        var act = () => RunAsync(Upsert(key, eTag, "01"));

        await act.Should().ThrowAsync<HttpRequestException>();
        (await LoadAsync(key)).PendingSequencer.Should().Be("01");
    }

    [Fact]
    public async Task Job_round_trips_through_real_hangfire_storage_and_activation()
    {
        var key = Key("hangfire-roundtrip.txt");
        var client = factory.Services.GetRequiredService<Hangfire.IBackgroundJobClient>();

        // A sequenced remove of an unknown key needs no S3 call: it only writes a tombstone.
        Hangfire.BackgroundJobClientExtensions.Enqueue<DocumentIngestionJob>(
            client, job => job.RunAsync(Remove(key, "0A"), CancellationToken.None));

        var deadline = DateTime.UtcNow.AddSeconds(30);
        Document? document;
        while ((document = await TryLoadAsync(key)) is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200, Ct);
        }

        document.Should().NotBeNull();
        document!.Status.Should().Be(DocumentStatus.Deleted);
        document.LastSequencer.Should().Be("0A");
    }

    [Fact]
    public async Task Ingestion_services_resolve_from_the_container()
    {
        await using var scope = factory.Services.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<DocumentIngestionJob>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IngestionPollerJob>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<ReconcileJob>().Should().NotBeNull();
    }

    public void Dispose() => embedder.Dispose();

    private string Key(string name) => prefix + name;

    private static ObjectChange Upsert(string key, string eTag, string sequencer) =>
        new(key, ObjectChangeKind.Upsert, eTag, null, sequencer);

    private static ObjectChange Remove(string key, string sequencer) =>
        new(key, ObjectChangeKind.Remove, null, null, sequencer);

    private async Task RunAsync(ObjectChange change, FakeEmbedder? withEmbedder = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        var processor = new DocumentProcessor(
            store,
            withEmbedder ?? embedder,
            Options.Create(new IngestionOptions { ChunkMaxTokens = 64, ChunkOverlapTokens = 8 }),
            Options.Create(new UploadOptions { MaxBytes = MaxBytes }),
            NullLogger<DocumentProcessor>.Instance);
        var job = new DocumentIngestionJob(
            db, store, processor, new DocumentIndexWriter(db, TimeProvider.System), NullLogger<DocumentIngestionJob>.Instance);

        await job.RunAsync(change, Ct);
    }

    private async Task SetPendingAsync(string key, string sequencer)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        var document = await db.Documents.SingleOrDefaultAsync(d => d.S3Key == key, Ct);
        if (document is null)
        {
            document = new Document { S3Key = key };
            db.Documents.Add(document);
        }

        document.PendingSequencer = sequencer;
        document.PendingSince = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(Ct);
    }

    private async Task<Document> LoadAsync(string key) =>
        await TryLoadAsync(key) ?? throw new InvalidOperationException($"No document row for {key}.");

    private async Task<Document?> TryLoadAsync(string key)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await Db(scope).Documents.AsNoTracking()
            .Include(d => d.Chunks.OrderBy(c => c.Ordinal))
            .SingleOrDefaultAsync(d => d.S3Key == key, Ct);
    }

    private static LorevaultDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
}
