namespace Lorevault.Features.Ingestion.Storage;

internal enum DownloadStatus
{
    Ok,

    /// <summary>The key does not exist (a remove event follows or already happened).</summary>
    NotFound,

    /// <summary>The object no longer has the expected ETag (a newer version's event follows).</summary>
    Changed,

    /// <summary>Over the size limit; the body was not read.</summary>
    TooLarge,
}

/// <param name="ETag">ETag without quotes.</param>
internal sealed record ObjectDownload(
    DownloadStatus Status,
    string? ETag = null,
    string? ContentType = null,
    long Size = 0,
    byte[]? Content = null);

/// <param name="ETag">ETag without quotes.</param>
internal sealed record StoredObjectInfo(string Key, string ETag, long Size);

/// <summary>Read side of the document bucket, as the ingestion pipeline needs it.</summary>
internal interface IObjectStore
{
    /// <param name="expectedETag">Only download this version (null = current version).</param>
    Task<ObjectDownload> DownloadAsync(string key, string? expectedETag, long maxBytes, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(string key, CancellationToken cancellationToken);

    IAsyncEnumerable<StoredObjectInfo> ListAsync(CancellationToken cancellationToken);
}
