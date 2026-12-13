using System.ComponentModel.DataAnnotations;
using Lorevault.Features.Ingestion.Parsing;

namespace Lorevault.Features.Ingestion;

internal sealed class IngestionOptions : IValidatableObject
{
    public const string SectionName = "Ingestion";

    /// <summary>
    /// Re-read window behind the cursor. S3 orders events only per key, and Lambda retries can write an older
    /// <c>eventTime</c> after the cursor moved; duplicates are dropped by sequencer idempotency.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00", "01:00:00")]
    public TimeSpan PollOverlap { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Registers the recurring poller and enqueues the startup reconcile. Off in tests.</summary>
    public bool ScheduleJobs { get; init; } = true;

    /// <summary>Target chunk size in estimated tokens (bge-m3 accepts 8192; small chunks retrieve more precisely).</summary>
    [Range(64, 4096)]
    public int ChunkMaxTokens { get; init; } = 512;

    [Range(0, 2048)]
    public int ChunkOverlapTokens { get; init; } = 64;

    [Range(1, 256)]
    public int EmbeddingBatchSize { get; init; } = 16;

    /// <summary>Upper bound on extracted text; larger documents are skipped instead of embedding millions of tokens.</summary>
    [Range(1_000, 50_000_000)]
    public int MaxExtractedChars { get; init; } = 5_000_000;

    [Range(1, 100_000)]
    public int MaxPdfPages { get; init; } = 2_000;

    /// <summary>Total uncompressed size of a DOCX package (zip bomb guard).</summary>
    [Range(1_000_000L, 2_000_000_000L)]
    public long MaxUnpackedBytes { get; init; } = 200_000_000;

    /// <summary>How long an enqueued-but-unfinished event blocks re-enqueueing of the same event by the poller.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan PendingTimeout { get; init; } = TimeSpan.FromHours(1);

    public ParseLimits ParseLimits => new(MaxExtractedChars, MaxPdfPages, MaxUnpackedBytes);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ChunkOverlapTokens * 2 > ChunkMaxTokens)
        {
            yield return new ValidationResult(
                "Ingestion:ChunkOverlapTokens must be at most half of Ingestion:ChunkMaxTokens.",
                [nameof(ChunkOverlapTokens)]);
        }
    }
}
