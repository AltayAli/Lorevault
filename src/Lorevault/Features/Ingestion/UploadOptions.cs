using System.ComponentModel.DataAnnotations;

namespace Lorevault.Features.Ingestion;

/// <summary>
/// Size limit shared by the presigned POST policy (phase 6) and the ingestion job, which re-checks it because
/// console/CLI uploads bypass the POST policy.
/// </summary>
internal sealed class UploadOptions
{
    public const string SectionName = "Upload";
    public const long DefaultMaxBytes = 20 * 1024 * 1024;

    [Range(1L, 1024L * 1024 * 1024)]
    public long MaxBytes { get; init; } = DefaultMaxBytes;
}
