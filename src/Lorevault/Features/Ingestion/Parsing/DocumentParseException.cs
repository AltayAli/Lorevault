namespace Lorevault.Features.Ingestion.Parsing;

/// <summary>The file itself is unreadable (corrupt, encrypted, not the claimed format). Retrying will not help.</summary>
internal class DocumentParseException : Exception
{
    public DocumentParseException()
    {
    }

    public DocumentParseException(string message)
        : base(message)
    {
    }

    public DocumentParseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The file is readable but over a processing limit (text length, pages, unpacked size) → status <c>skipped</c>.</summary>
internal sealed class DocumentLimitExceededException : DocumentParseException
{
    public DocumentLimitExceededException()
    {
    }

    public DocumentLimitExceededException(string message)
        : base(message)
    {
    }

    public DocumentLimitExceededException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
