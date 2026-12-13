using System.Net;
using Amazon.S3;
using Lorevault.Infrastructure.Aws;
using Lorevault.Tests.Support;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Lorevault.Tests.Unit;

public sealed class S3HealthCheckTests
{
    private static readonly AwsOptions Options = new()
    {
        Region = "eu-north-1",
        BucketName = FakeS3.Bucket,
        EventsTableName = "lorevault-s3-events",
    };

    private static S3HealthCheck Create(IAmazonS3 s3, TimeProvider time) =>
        new(s3, Microsoft.Extensions.Options.Options.Create(Options), time);

    private static async Task<HealthCheckResult> CheckAsync(IAmazonS3 s3)
    {
        using (s3)
        {
            return await Create(s3, TimeProvider.System)
                .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Healthy_when_head_bucket_succeeds()
    {
        var handler = new StatusHandler(HttpStatusCode.OK);

        var result = await CheckAsync(FakeS3.Create(handler));

        result.Status.Should().Be(HealthStatus.Healthy);
        handler.Requests.Should().ContainSingle();
        handler.Requests[0].Method.Should().Be(HttpMethod.Head);
        handler.Requests[0].RequestUri!.AbsolutePath.TrimEnd('/').Should().Be($"/{FakeS3.Bucket}");
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Unhealthy_when_s3_rejects_head_bucket(HttpStatusCode status)
    {
        var result = await CheckAsync(FakeS3.Create(new StatusHandler(status)));

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Unhealthy_when_s3_is_unreachable()
    {
        var result = await CheckAsync(FakeS3.Create(new ThrowingHandler()));

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Be("S3 is not reachable.");
    }

    [Fact]
    public async Task Unhealthy_when_credentials_are_missing()
    {
        var result = await CheckAsync(FakeS3.Create(new StatusHandler(HttpStatusCode.OK), new MissingCredentials()));

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("credentials");
    }

    [Fact]
    public async Task Result_is_cached_so_probes_do_not_bill_an_s3_request_each_time()
    {
        var handler = new StatusHandler(HttpStatusCode.OK);
        using var s3 = FakeS3.Create(handler);
        var time = new ManualTimeProvider();
        var check = Create(s3, time);
        var ct = TestContext.Current.CancellationToken;

        await check.CheckHealthAsync(new HealthCheckContext(), ct);
        time.Advance(S3HealthCheck.CacheDuration - TimeSpan.FromSeconds(1));
        await check.CheckHealthAsync(new HealthCheckContext(), ct);

        handler.Requests.Should().ContainSingle();

        time.Advance(TimeSpan.FromSeconds(1));
        var result = await check.CheckHealthAsync(new HealthCheckContext(), ct);

        handler.Requests.Should().HaveCount(2);
        result.Status.Should().Be(HealthStatus.Healthy);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }
}
