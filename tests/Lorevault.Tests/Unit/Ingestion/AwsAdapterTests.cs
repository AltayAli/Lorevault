using System.Net;
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.Runtime;
using Lorevault.Features.Ingestion.Events;
using Lorevault.Features.Ingestion.Storage;
using Lorevault.Infrastructure.Aws;
using Lorevault.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit.Ingestion;

public sealed class AwsAdapterTests
{
    private static readonly IOptions<AwsOptions> Aws = Options.Create(new AwsOptions
    {
        Region = "eu-north-1",
        BucketName = FakeS3.Bucket,
        EventsTableName = "lorevault-s3-events",
    });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Download_returns_body_metadata_and_unquoted_etag_and_sends_if_match()
    {
        var eTag = Md5Hex("hello");
        var handler = new RouteHandler((_, _) => Respond(HttpStatusCode.OK, "hello", "text/plain", ("ETag", $"\"{eTag}\"")));
        var store = new S3ObjectStore(FakeS3.Create(handler), Aws);

        var download = await store.DownloadAsync("docs/a.txt", eTag, 1024, Ct);

        download.Status.Should().Be(DownloadStatus.Ok);
        download.ETag.Should().Be(eTag);
        download.ContentType.Should().Be("text/plain");
        Encoding.UTF8.GetString(download.Content!).Should().Be("hello");
        handler.Requests.Single().Headers.IfMatch.Single().Tag.Should().Be($"\"{eTag}\"");
        handler.Requests.Single().RequestUri!.AbsolutePath.Should().Be($"/{FakeS3.Bucket}/docs/a.txt");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, nameof(DownloadStatus.NotFound))]
    [InlineData(HttpStatusCode.PreconditionFailed, nameof(DownloadStatus.Changed))]
    public async Task Download_maps_missing_and_changed_objects(HttpStatusCode status, string expected)
    {
        var store = new S3ObjectStore(FakeS3.Create(new RouteHandler((_, _) => Respond(status, ErrorXml(status)))), Aws);

        var download = await store.DownloadAsync("docs/a.txt", "abc", 1024, Ct);

        download.Status.Should().Be(Enum.Parse<DownloadStatus>(expected));
    }

    [Fact]
    public async Task Download_over_the_limit_is_not_read()
    {
        var store = new S3ObjectStore(
            FakeS3.Create(new RouteHandler((_, _) => Respond(HttpStatusCode.OK, new string('x', 100), "text/plain", ("ETag", $"\"{Md5Hex(new string('x', 100))}\"")))), Aws);

        var download = await store.DownloadAsync("docs/a.txt", null, 10, Ct);

        download.Status.Should().Be(DownloadStatus.TooLarge);
        download.Size.Should().Be(100);
        download.Content.Should().BeNull();
    }

    [Fact]
    public async Task Other_s3_errors_propagate_for_hangfire_retry()
    {
        var store = new S3ObjectStore(
            FakeS3.Create(new RouteHandler((_, _) => Respond(HttpStatusCode.Forbidden, ErrorXml(HttpStatusCode.Forbidden)))), Aws);

        var act = () => store.DownloadAsync("docs/a.txt", null, 10, Ct);

        await act.Should().ThrowAsync<Amazon.S3.AmazonS3Exception>();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task Exists_uses_head_object(HttpStatusCode status, bool expected)
    {
        var handler = new RouteHandler((_, _) => Respond(status, string.Empty));
        var store = new S3ObjectStore(FakeS3.Create(handler), Aws);

        (await store.ExistsAsync("docs/a.txt", Ct)).Should().Be(expected);
        handler.Requests.Single().Method.Should().Be(HttpMethod.Head);
    }

    [Fact]
    public async Task List_follows_continuation_tokens()
    {
        var handler = new RouteHandler((request, _) => request.RequestUri!.Query.Contains("continuation-token=next", StringComparison.Ordinal)
            ? Respond(HttpStatusCode.OK, ListXml(truncated: false, ("b.md", "\"e2\"", 20)), "application/xml")
            : Respond(HttpStatusCode.OK, ListXml(truncated: true, ("a.pdf", "\"e1\"", 10)), "application/xml"));
        var store = new S3ObjectStore(FakeS3.Create(handler), Aws);

        var items = new List<StoredObjectInfo>();
        await foreach (var item in store.ListAsync(Ct))
        {
            items.Add(item);
        }

        items.Should().Equal(new StoredObjectInfo("a.pdf", "e1", 10), new StoredObjectInfo("b.md", "e2", 20));
        handler.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Event_source_queries_after_the_start_key_and_pages()
    {
        var handler = new RouteHandler((_, body) =>
        {
            return body.Contains("ExclusiveStartKey", StringComparison.Ordinal)
                ? Respond(HttpStatusCode.OK, QueryJson(lastKey: false, Item("2026-12-13T10:00:02.000Z#02", "ObjectRemoved:Delete", "b.md")), "application/x-amz-json-1.0")
                : Respond(HttpStatusCode.OK, QueryJson(lastKey: true, Item("2026-12-13T10:00:01.000Z#01", "ObjectCreated:Put", "a.pdf", "e1"), "{\"sk\":{\"S\":\"broken\"}}"), "application/x-amz-json-1.0");
        });
        var source = new DynamoDbS3EventSource(DynamoDb(handler), Aws, NullLogger<DynamoDbS3EventSource>.Instance);

        var events = await source.ReadAfterAsync("2026-12-13T09:55:00.000Z", Ct);

        events.Select(e => (e.Key, e.Kind)).Should().Equal(("a.pdf", S3EventKind.Created), ("b.md", S3EventKind.Removed));
        var firstRequest = handler.Bodies[0];
        firstRequest.Should().Contain("\"TableName\":\"lorevault-s3-events\"")
            .And.Contain("#b = :b AND #sk \\u003E :start")
            .And.Contain("2026-12-13T09:55:00.000Z")
            .And.Contain(FakeS3.Bucket);
    }

    [Fact]
    public async Task Event_source_without_start_key_reads_the_whole_partition()
    {
        var handler = new RouteHandler((_, _) => Respond(HttpStatusCode.OK, QueryJson(lastKey: false), "application/x-amz-json-1.0"));
        var source = new DynamoDbS3EventSource(DynamoDb(handler), Aws, NullLogger<DynamoDbS3EventSource>.Instance);

        var events = await source.ReadAfterAsync(null, Ct);

        events.Should().BeEmpty();
        handler.Bodies.Single().Should().Contain("\"KeyConditionExpression\":\"#b = :b\"").And.NotContain(":start");
    }

    // S3 ETags of single-part uploads are the MD5 of the body; the SDK validates GetObject bodies against it.
#pragma warning disable CA5351
    private static string Md5Hex(string body) => Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(body)));
#pragma warning restore CA5351

    private static AmazonDynamoDBClient DynamoDb(HttpMessageHandler handler) =>
        new(new BasicAWSCredentials("test-access-key", "test-secret-key"), new AmazonDynamoDBConfig
        {
            ServiceURL = "http://dynamodb.test",
            AuthenticationRegion = "eu-north-1",
            MaxErrorRetry = 0,
            HttpClientFactory = new FakeAwsHttpClientFactory(handler),
        });

    private static HttpResponseMessage Respond(HttpStatusCode status, string body, string contentType = "application/xml", params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };
        response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        foreach (var (name, value) in headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    private static string ErrorXml(HttpStatusCode status) =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>{status}</Code><Message>test</Message></Error>";

    private static string ListXml(bool truncated, params (string Key, string ETag, long Size)[] items) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><ListBucketResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
        + $"<Name>{FakeS3.Bucket}</Name><IsTruncated>{(truncated ? "true" : "false")}</IsTruncated>"
        + (truncated ? "<NextContinuationToken>next</NextContinuationToken>" : string.Empty)
        + string.Concat(items.Select(i => $"<Contents><Key>{i.Key}</Key><ETag>{i.ETag}</ETag><Size>{i.Size}</Size></Contents>"))
        + "</ListBucketResult>";

    private static string Item(string sortKey, string eventName, string key, string? eTag = null) =>
        $"{{\"bucket\":{{\"S\":\"{FakeS3.Bucket}\"}},\"sk\":{{\"S\":\"{sortKey}\"}},\"eventName\":{{\"S\":\"{eventName}\"}},"
        + $"\"key\":{{\"S\":\"{key}\"}},\"sequencer\":{{\"S\":\"{sortKey[^2..]}\"}}"
        + (eTag is null ? string.Empty : $",\"eTag\":{{\"S\":\"{eTag}\"}},\"size\":{{\"N\":\"5\"}}")
        + "}";

    private static string QueryJson(bool lastKey, params string[] items) =>
        $"{{\"Count\":{items.Length},\"ScannedCount\":{items.Length},\"Items\":[{string.Join(',', items)}]"
        + (lastKey ? $",\"LastEvaluatedKey\":{{\"bucket\":{{\"S\":\"{FakeS3.Bucket}\"}},\"sk\":{{\"S\":\"page-1\"}}}}" : string.Empty)
        + "}";

    private sealed class RouteHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            var response = respond(request, body);
            response.RequestMessage = request;
            return response;
        }
    }
}
