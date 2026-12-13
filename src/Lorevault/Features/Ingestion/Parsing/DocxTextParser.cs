using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Lorevault.Features.Ingestion.Parsing;

/// <summary>
/// Body paragraphs (including table cells) in document order, one paragraph per block. The zip directory is checked
/// first (declared unpacked size, entry count), so a small archive cannot inflate into gigabytes of XML DOM.
/// </summary>
internal static class DocxTextParser
{
    internal const int MaxEntries = 2_000;

    public static string Parse(byte[] content, ParseLimits limits)
    {
        try
        {
            EnsurePackageWithinLimits(content, limits);
            using var document = WordprocessingDocument.Open(
                new MemoryStream(content),
                isEditable: false,
                new OpenSettings { MaxCharactersInPart = limits.MaxUnpackedBytes });

            var body = document.MainDocumentPart?.Document?.Body
                ?? throw new DocumentParseException("DOCX has no document body.");

            var builder = new StringBuilder();
            foreach (var paragraph in body.Descendants<Paragraph>())
            {
                builder.Append(paragraph.InnerText).Append("\n\n");
                TextExtractor.EnsureWithin(builder.Length, limits);
            }

            return builder.ToString();
        }
        catch (Exception ex) when (ParseFailures.IsFileProblem(ex))
        {
            throw new DocumentParseException("DOCX is malformed.", ex);
        }
    }

    private static void EnsurePackageWithinLimits(byte[] content, ParseLimits limits)
    {
        using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
        if (zip.Entries.Count > MaxEntries)
        {
            throw new DocumentLimitExceededException($"DOCX has {zip.Entries.Count} parts; the limit is {MaxEntries}.");
        }

        var unpacked = zip.Entries.Sum(e => e.Length);
        if (unpacked > limits.MaxUnpackedBytes)
        {
            throw new DocumentLimitExceededException($"DOCX unpacks to {unpacked} bytes; the limit is {limits.MaxUnpackedBytes}.");
        }
    }
}
