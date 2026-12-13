namespace Lorevault.Infrastructure.Persistence.Model;

/// <summary>Ingestion state of an S3 object. Stored as lower-case text (<c>documents.status</c>).</summary>
internal enum DocumentStatus
{
    /// <summary>Event seen, job not finished yet.</summary>
    Pending,

    /// <summary>Parsed, chunked and embedded.</summary>
    Indexed,

    /// <summary>Valid file without extractable text (e.g. scanned PDF; no OCR).</summary>
    Empty,

    /// <summary>Rejected by validation (extension, content type, size).</summary>
    Skipped,

    /// <summary>Processing error; see <see cref="Document.Error"/>.</summary>
    Failed,

    /// <summary>Object removed from S3; chunks deleted.</summary>
    Deleted,
}
