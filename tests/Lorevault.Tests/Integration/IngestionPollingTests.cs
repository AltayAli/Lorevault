using Lorevault.Features.Ingestion;
using Lorevault.Features.Ingestion.Events;
using Lorevault.Features.Ingestion.Jobs;
using Lorevault.Infrastructure.Aws;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Integration;

/// <summary>Poller (cursor, overlap, dedup) and startup reconcile against the real schema.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class IngestionPollingTests(LorevaultApiFactory factory)
{
    private readonly FakeEventSource events = new();
    private readonly RecordingJobClient jobs = new();
    private readonly string bucket = $"bucket-{Guid.NewGuid():N}";
    private readonly string prefix = $"poll-{Guid.NewGuid():N}/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task First_poll_reads_everything_enqueues_newest_event_per_key_and_sets_the_cursor()
    {
        var a = Key("a.pdf");
        var b = Key("b.md");
        events.Events.AddRange(
        [
            Created(a, "2026-12-13T10:00:00.000Z", "01", "e1"),
            Created(a, "2026-12-13T10:00:01.000Z", "02", "e2"),
            Created(b, "2026-12-13T10:00:02.000Z", "0A", "e3"),
            Removed(b, "2026-12-13T10:00:03.000Z", "0B"),
        ]);

        await PollAsync();

        events.Requests.Should().Equal([null]);
        jobs.Changes.Should().BeEquivalentTo(
        [
            new ObjectChange(a, ObjectChangeKind.Upsert, "e2", 1, "02"),
            new ObjectChange(b, ObjectChangeKind.Remove, null, null, "0B"),
        ]);
        (await CursorAsync()).Should().Be("2026-12-13T10:00:03.000Z#0B");
    }

    [Fact]
    public async Task Next_poll_starts_one_overlap_before_the_cursor_and_skips_applied_events()
    {
        var a = Key("a.pdf");
        events.Events.Add(Created(a, "2026-12-13T10:00:00.000Z", "01", "e1"));
        await PollAsync();
        // The job ran: event applied, marker cleared.
        await MarkAppliedAsync(a, "01");
        jobs.Created.Clear();

        await PollAsync();

        events.Requests[^1].Should().Be("2026-12-13T09:55:00.000Z");
        jobs.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task Cursor_never_moves_backwards()
    {
        events.Events.Add(Created(Key("new.txt"), "2026-12-13T10:10:00.000Z", "05", "e1"));
        await PollAsync();
        events.Events.Clear();
        // An event older than the cursor but still inside the overlap window, e.g. a late Lambda retry.
        events.Events.Add(Created(Key("late.txt"), "2026-12-13T10:07:00.000Z", "03", "e2"));

        await PollAsync();

        jobs.Changes.Should().Contain(c => c.Key == Key("late.txt"));
        (await CursorAsync()).Should().Be("2026-12-13T10:10:00.000Z#05");
    }

    [Fact]
    public async Task Empty_poll_changes_nothing()
    {
        await PollAsync();

        jobs.Created.Should().BeEmpty();
        (await CursorAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Reconcile_enqueues_new_changed_and_vanished_objects_only()
    {
        var store = new FakeObjectStore();
        var unchanged = Key("unchanged.txt");
        var changed = Key("changed.txt");
        var fresh = Key("fresh.txt");
        var vanished = Key("vanished.txt");
        var alreadyDeleted = Key("deleted.txt");
        var skippedSameETag = Key("skipped.png");
        await SeedDocumentAsync(unchanged, eTag: store.Put(unchanged, "same"));
        await SeedDocumentAsync(changed, eTag: "old-etag");
        store.Put(changed, "new content");
        store.Put(fresh, "brand new");
        await SeedDocumentAsync(vanished, eTag: "gone");
        await SeedDocumentAsync(alreadyDeleted, eTag: "x", status: DocumentStatus.Deleted);
        await SeedDocumentAsync(skippedSameETag, eTag: store.Put(skippedSameETag, "png"), status: DocumentStatus.Skipped);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await new ReconcileJob(Db(scope), store, jobs, NullLogger<ReconcileJob>.Instance).RunAsync(Ct);
        }

        var mine = jobs.Changes.Where(c => c.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        mine.Should().AllSatisfy(c => c.Sequencer.Should().BeNull());
        mine.Select(c => (c.Key, c.Kind)).Should().BeEquivalentTo(
        [
            (changed, ObjectChangeKind.Upsert),
            (fresh, ObjectChangeKind.Upsert),
            (vanished, ObjectChangeKind.Remove),
        ]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Scheduler_registers_the_poller_and_reconcile_only_when_enabled(bool enabled)
    {
        var recurring = new RecordingRecurringJobManager();
        var scheduler = new IngestionScheduler(
            recurring, jobs, Options.Create(new IngestionOptions { ScheduleJobs = enabled }), NullLogger<IngestionScheduler>.Instance);

        await scheduler.StartAsync(Ct);
        await scheduler.StopAsync(Ct);

        if (enabled)
        {
            recurring.Registered.Select(r => (r.Id, r.Cron, r.Job.Type)).Should().BeEquivalentTo(
            [
                (IngestionPollerJob.RecurringJobId, "* * * * *", typeof(IngestionPollerJob)),
                (ReconcileJob.RecurringJobId, "0 * * * *", typeof(ReconcileJob)),
            ]);
            jobs.Created.Should().ContainSingle().Which.Type.Should().Be<ReconcileJob>();
        }
        else
        {
            recurring.Registered.Should().BeEmpty();
            jobs.Created.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Event_already_enqueued_is_not_enqueued_again_until_its_job_finishes()
    {
        var key = Key("slow.pdf");
        events.Events.Add(Created(key, "2026-12-13T10:00:00.000Z", "01", "e1"));
        await PollAsync();

        await PollAsync();

        jobs.Changes.Should().ContainSingle();
        var document = await DocumentAsync(key);
        document.Status.Should().Be(DocumentStatus.Pending);
        document.PendingSequencer.Should().Be("01");
        document.PendingSince.Should().NotBeNull();
    }

    [Fact]
    public async Task Newer_event_is_enqueued_even_while_an_older_one_is_pending()
    {
        var key = Key("edited.pdf");
        events.Events.Add(Created(key, "2026-12-13T10:00:00.000Z", "01", "e1"));
        await PollAsync();
        events.Events.Add(Created(key, "2026-12-13T10:00:30.000Z", "02", "e2"));

        await PollAsync();

        jobs.Changes.Select(c => c.Sequencer).Should().Equal("01", "02");
        (await DocumentAsync(key)).PendingSequencer.Should().Be("02");
    }

    [Fact]
    public async Task Stale_pending_marker_does_not_block_forever()
    {
        var key = Key("crashed.pdf");
        await SeedDocumentAsync(key, pendingSequencer: "01", pendingSince: DateTimeOffset.UtcNow.AddHours(-2), status: DocumentStatus.Pending);
        events.Events.Add(Created(key, "2026-12-13T10:00:00.000Z", "01", "e1"));

        await PollAsync();

        jobs.Changes.Should().ContainSingle(c => c.Key == key);
    }

    [Fact]
    public async Task Missing_aws_credentials_skip_the_poll_quietly()
    {
        events.FailWith = new MissingAwsCredentialsException(new InvalidOperationException("no env vars"));

        await PollAsync();

        jobs.Created.Should().BeEmpty();
        (await CursorAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Other_event_source_errors_fail_the_run()
    {
        events.FailWith = new HttpRequestException("dynamodb unreachable");

        var act = PollAsync;

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task Reconcile_with_an_empty_bucket_removes_every_live_document_and_tolerates_missing_credentials()
    {
        var live = Key("live.txt");
        await SeedDocumentAsync(live, eTag: "e1");
        var store = new FakeObjectStore();

        await ReconcileAsync(store);
        store.FailListWith = new MissingAwsCredentialsException(new InvalidOperationException("no env vars"));
        var withoutCredentials = () => ReconcileAsync(store);

        jobs.Changes.Should().ContainSingle(c => c.Key == live).Which.Kind.Should().Be(ObjectChangeKind.Remove);
        await withoutCredentials.Should().NotThrowAsync();
    }

    private string Key(string name) => prefix + name;

    private static S3ObjectEvent Created(string key, string time, string sequencer, string eTag) =>
        new($"{time}#{sequencer}", S3EventKind.Created, key, eTag, 1, sequencer);

    private static S3ObjectEvent Removed(string key, string time, string sequencer) =>
        new($"{time}#{sequencer}", S3EventKind.Removed, key, null, null, sequencer);

    private async Task PollAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var poller = new IngestionPollerJob(
            Db(scope),
            events,
            jobs,
            Options.Create(new AwsOptions { Region = "eu-north-1", BucketName = bucket, EventsTableName = "events" }),
            Options.Create(new IngestionOptions()),
            TimeProvider.System,
            NullLogger<IngestionPollerJob>.Instance);
        await poller.RunAsync(Ct);
    }

    private async Task<string?> CursorAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await Db(scope).IngestionCursors.Where(c => c.Name == bucket).Select(c => c.LastSortKey).SingleOrDefaultAsync(Ct);
    }

    private async Task SeedDocumentAsync(
        string key,
        string? lastSequencer = null,
        string? eTag = null,
        DocumentStatus status = DocumentStatus.Indexed,
        string? pendingSequencer = null,
        DateTimeOffset? pendingSince = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = Db(scope);
        db.Documents.Add(new Document
        {
            S3Key = key,
            ETag = eTag,
            Status = status,
            LastSequencer = lastSequencer,
            PendingSequencer = pendingSequencer,
            PendingSince = pendingSince,
        });
        await db.SaveChangesAsync(Ct);
    }

    private async Task MarkAppliedAsync(string key, string sequencer)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await Db(scope).Documents.Where(d => d.S3Key == key).ExecuteUpdateAsync(
            set => set.SetProperty(d => d.LastSequencer, sequencer).SetProperty(d => d.PendingSequencer, (string?)null),
            Ct);
    }

    private async Task<Document> DocumentAsync(string key)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await Db(scope).Documents.AsNoTracking().SingleAsync(d => d.S3Key == key, Ct);
    }

    private async Task ReconcileAsync(FakeObjectStore store)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await new ReconcileJob(Db(scope), store, jobs, NullLogger<ReconcileJob>.Instance).RunAsync(Ct);
    }

    private static LorevaultDbContext Db(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
}
