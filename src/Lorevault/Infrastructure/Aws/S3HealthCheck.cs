using System.Globalization;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Lorevault.Infrastructure.Aws;

/// <summary>
/// <c>HeadBucket</c> on the configured bucket: proves credentials, region, bucket name and
/// <c>s3:ListBucket</c> permission in one call. Ingestion cannot work without it.
/// Registered as a singleton and cached for <see cref="CacheDuration"/>: the ready endpoint is
/// anonymous and every HeadBucket is a billed S3 request (free tier is small).
/// </summary>
internal sealed class S3HealthCheck(IAmazonS3 s3, IOptions<AwsOptions> options, TimeProvider time) : IHealthCheck
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private CachedResult? cached;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var snapshot = Volatile.Read(ref cached);
        if (snapshot is not null && time.GetUtcNow() < snapshot.ExpiresAt)
        {
            return snapshot.Result;
        }

        var result = await HeadBucketAsync(cancellationToken);
        Volatile.Write(ref cached, new CachedResult(result, time.GetUtcNow() + CacheDuration));
        return result;
    }

    private async Task<HealthCheckResult> HeadBucketAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = options.Value.BucketName }, timeout.Token);
            return HealthCheckResult.Healthy();
        }
        catch (AmazonServiceException ex) when (ex.StatusCode != 0)
        {
            // 403 = credentials/permissions, 404 = bucket name/region, 301 = wrong region.
            return HealthCheckResult.Unhealthy(
                string.Create(CultureInfo.InvariantCulture, $"S3 HeadBucket failed with status {(int)ex.StatusCode}."), ex);
        }
        catch (MissingAwsCredentialsException ex)
        {
            return HealthCheckResult.Unhealthy(ex.Message, ex);
        }
        catch (Exception ex) when (
            (ex is HttpRequestException or AmazonClientException or OperationCanceledException)
            && !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("S3 is not reachable.", ex);
        }
    }

    private sealed record CachedResult(HealthCheckResult Result, DateTimeOffset ExpiresAt);
}
