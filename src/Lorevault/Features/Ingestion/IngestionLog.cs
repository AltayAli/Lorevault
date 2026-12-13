using Lorevault.Features.Ingestion.Storage;
using Lorevault.Infrastructure.Persistence.Model;

namespace Lorevault.Features.Ingestion;

internal static partial class IngestionLog
{
    [LoggerMessage(EventId = 3001, Level = LogLevel.Warning, Message = "Ignoring malformed S3 event item {SortKey}: {Reason}")]
    public static partial void InvalidEventItem(ILogger logger, string? sortKey, string? reason);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Information, Message = "Polled {EventCount} S3 events, enqueued {EnqueuedCount} ingestion jobs, cursor {Cursor}")]
    public static partial void Polled(ILogger logger, int eventCount, int enqueuedCount, string cursor);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Information, Message = "Reconcile: {ObjectCount} objects in bucket, {UpsertCount} to (re)index, {RemoveCount} to remove")]
    public static partial void Reconciled(ILogger logger, int objectCount, int upsertCount, int removeCount);

    [LoggerMessage(EventId = 3004, Level = LogLevel.Information, Message = "Ingestion jobs are not scheduled (Ingestion:ScheduleJobs = false)")]
    public static partial void SchedulingDisabled(ILogger logger);

    [LoggerMessage(EventId = 3005, Level = LogLevel.Warning, Message = "Ingestion {Operation} skipped: AWS credentials are not configured (AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY)")]
    public static partial void AwsNotConfigured(ILogger logger, string operation);

    [LoggerMessage(EventId = 3010, Level = LogLevel.Debug, Message = "Skipping stale change for {S3Key}: sequencer {Sequencer} <= stored {StoredSequencer}")]
    public static partial void StaleChange(ILogger logger, string s3Key, string sequencer, string? storedSequencer);

    [LoggerMessage(EventId = 3011, Level = LogLevel.Information, Message = "{S3Key} with ETag {ETag} is already indexed")]
    public static partial void AlreadyIndexed(ILogger logger, string s3Key, string? eTag);

    [LoggerMessage(EventId = 3012, Level = LogLevel.Information, Message = "{S3Key} changed since the event ({DownloadStatus}); a newer event covers it")]
    public static partial void ObjectChangedSinceEvent(ILogger logger, string s3Key, DownloadStatus downloadStatus);

    [LoggerMessage(EventId = 3013, Level = LogLevel.Information, Message = "Not removing {S3Key}: the object still exists")]
    public static partial void ObjectStillExists(ILogger logger, string s3Key);

    [LoggerMessage(EventId = 3014, Level = LogLevel.Information, Message = "{S3Key} was changed by another job while processing; result discarded")]
    public static partial void SupersededWhileProcessing(ILogger logger, string s3Key);

    [LoggerMessage(EventId = 3020, Level = LogLevel.Information, Message = "Indexed {S3Key} (ETag {ETag}) as {ChunkCount} chunks")]
    public static partial void Indexed(ILogger logger, string s3Key, string? eTag, int chunkCount);

    [LoggerMessage(EventId = 3021, Level = LogLevel.Information, Message = "Removed {S3Key} from the index")]
    public static partial void Removed(ILogger logger, string s3Key);

    [LoggerMessage(EventId = 3022, Level = LogLevel.Warning, Message = "{S3Key} not indexed: {Status} — {Reason}")]
    public static partial void NotIndexed(ILogger logger, string s3Key, DocumentStatus status, string? reason);

    [LoggerMessage(EventId = 3023, Level = LogLevel.Information, Message = "{S3Key} stored as {Status}")]
    public static partial void Applied(ILogger logger, string s3Key, DocumentStatus status);
}
