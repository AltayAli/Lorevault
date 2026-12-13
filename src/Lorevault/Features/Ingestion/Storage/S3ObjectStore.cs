using System.Net;
using System.Runtime.CompilerServices;
using Amazon.S3;
using Amazon.S3.Model;
using Lorevault.Infrastructure.Aws;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Ingestion.Storage;

internal sealed class S3ObjectStore(IAmazonS3 s3, IOptions<AwsOptions> awsOptions) : IObjectStore
{
    private string Bucket => awsOptions.Value.BucketName;

    public async Task<ObjectDownload> DownloadAsync(string key, string? expectedETag, long maxBytes, CancellationToken cancellationToken)
    {
        var request = new GetObjectRequest
        {
            BucketName = Bucket,
            Key = key,
            EtagToMatch = expectedETag is null ? null : $"\"{expectedETag}\"",
        };

        GetObjectResponse response;
        try
        {
            response = await s3.GetObjectAsync(request, cancellationToken);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new ObjectDownload(DownloadStatus.NotFound);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return new ObjectDownload(DownloadStatus.Changed);
        }

        using (response)
        {
            var eTag = NormalizeETag(response.ETag);
            var contentType = response.Headers.ContentType;
            var size = response.ContentLength;
            if (size > maxBytes)
            {
                return new ObjectDownload(DownloadStatus.TooLarge, eTag, contentType, size);
            }

            var content = await ReadAtMostAsync(response.ResponseStream, size, maxBytes, cancellationToken);
            return content is null
                ? new ObjectDownload(DownloadStatus.TooLarge, eTag, contentType, size)
                : new ObjectDownload(DownloadStatus.Ok, eTag, contentType, content.Length, content);
        }
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await s3.GetObjectMetadataAsync(Bucket, key, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async IAsyncEnumerable<StoredObjectInfo> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var request = new ListObjectsV2Request { BucketName = Bucket };
        do
        {
            var response = await s3.ListObjectsV2Async(request, cancellationToken);
            foreach (var item in response.S3Objects ?? [])
            {
                yield return new StoredObjectInfo(item.Key, NormalizeETag(item.ETag), item.Size ?? 0);
            }

            request.ContinuationToken = response.IsTruncated == true ? response.NextContinuationToken : null;
        }
        while (request.ContinuationToken is not null);
    }

    internal static string NormalizeETag(string? eTag) => (eTag ?? string.Empty).Trim('"');

    /// <summary>
    /// Reads the body into a buffer pre-sized from Content-Length (no grow-and-copy for 20 MB files), giving up once it
    /// exceeds <paramref name="maxBytes"/>: Content-Length is only a hint.
    /// </summary>
    private static async Task<byte[]?> ReadAtMostAsync(Stream stream, long expectedLength, long maxBytes, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream((int)Math.Clamp(expectedLength, 0, maxBytes));
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        // Exact-length body: hand out the buffer itself instead of copying it.
        return buffer.Length == buffer.Capacity ? buffer.GetBuffer() : buffer.ToArray();
    }
}
