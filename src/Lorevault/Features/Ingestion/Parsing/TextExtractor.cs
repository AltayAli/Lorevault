using System.Text;

namespace Lorevault.Features.Ingestion.Parsing;

/// <summary>Bounds for one document; parsers stop as soon as one is crossed instead of finishing first.</summary>
/// <param name="MaxChars">Extracted characters (before normalization).</param>
/// <param name="MaxPdfPages">Pages read from a PDF.</param>
/// <param name="MaxUnpackedBytes">Total uncompressed size of a DOCX package.</param>
internal sealed record ParseLimits(int MaxChars, int MaxPdfPages, long MaxUnpackedBytes);

/// <summary>
/// Turns a downloaded file into normalized plain text. Throws <see cref="DocumentLimitExceededException"/> when the
/// file is over a limit and <see cref="DocumentParseException"/> when it is unreadable.
/// </summary>
internal static class TextExtractor
{
    private const int TurkishWindowsCodePage = 1254;

    static TextExtractor() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Extract(DocumentKind kind, byte[] content, ParseLimits limits, CancellationToken cancellationToken = default)
    {
        var raw = kind switch
        {
            DocumentKind.Text or DocumentKind.Markdown => DecodeText(content),
            DocumentKind.Html => HtmlTextParser.Parse(content, limits),
            DocumentKind.Pdf => PdfTextParser.Parse(content, limits, cancellationToken),
            DocumentKind.Docx => DocxTextParser.Parse(content, limits),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported document kind."),
        };

        EnsureWithin(raw.Length, limits);
        return TextNormalizer.Normalize(raw);
    }

    internal static void EnsureWithin(int length, ParseLimits limits)
    {
        if (length > limits.MaxChars)
        {
            throw new DocumentLimitExceededException($"Extracted text exceeds {limits.MaxChars} characters.");
        }
    }

    /// <summary>
    /// BOM-aware UTF-8. Bytes that are not valid UTF-8 and carry no BOM are most likely a legacy Turkish file
    /// (windows-1254 / ISO-8859-9 overlap for letters), so that is the fallback instead of U+FFFD everywhere.
    /// </summary>
    internal static string DecodeText(byte[] content)
    {
        using var reader = new StreamReader(
            new MemoryStream(content), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        try
        {
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(TurkishWindowsCodePage).GetString(content);
        }
    }
}
