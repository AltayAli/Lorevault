namespace Lorevault.Features.Ingestion.Parsing;

internal static class ParseFailures
{
    /// <summary>
    /// Parsers run on bytes already in memory, so any failure (the libraries throw many types for malformed input)
    /// is a property of the file and retrying cannot help. Cancellation and out-of-memory are not.
    /// </summary>
    public static bool IsFileProblem(Exception exception) =>
        exception is not (OperationCanceledException or OutOfMemoryException or DocumentParseException);
}
