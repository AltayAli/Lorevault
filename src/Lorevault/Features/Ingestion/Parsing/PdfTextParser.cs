using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace Lorevault.Features.Ingestion.Parsing;

/// <summary>
/// Text layer only — no OCR. A scanned PDF yields an empty string (→ status <c>empty</c>). Page count and text length
/// are checked while reading, so a huge PDF is rejected early instead of holding a worker for minutes.
/// </summary>
internal static class PdfTextParser
{
    public static string Parse(byte[] content, ParseLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            using var pdf = PdfDocument.Open(content);
            if (pdf.NumberOfPages > limits.MaxPdfPages)
            {
                throw new DocumentLimitExceededException($"PDF has {pdf.NumberOfPages} pages; the limit is {limits.MaxPdfPages}.");
            }

            var builder = new StringBuilder();
            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                builder.Append(ContentOrderTextExtractor.GetText(page)).Append("\n\n");
                TextExtractor.EnsureWithin(builder.Length, limits);
            }

            return builder.ToString();
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new DocumentParseException("PDF is encrypted.", ex);
        }
        catch (Exception ex) when (ParseFailures.IsFileProblem(ex))
        {
            throw new DocumentParseException("PDF is malformed.", ex);
        }
    }
}
