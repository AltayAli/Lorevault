using System.Collections.Frozen;

namespace Lorevault.Features.Ingestion;

internal enum DocumentKind
{
    Pdf,
    Markdown,
    Text,
    Docx,
    Html,
}

internal sealed record DocumentFormat(string Extension, DocumentKind Kind, IReadOnlyList<string> ContentTypes);

/// <summary>The only accepted formats: <c>.pdf</c>, <c>.md</c>, <c>.txt</c>, <c>.docx</c>, <c>.html</c>.</summary>
internal static class DocumentFormats
{
    public static readonly IReadOnlyList<DocumentFormat> All =
    [
        new(".pdf", DocumentKind.Pdf, ["application/pdf"]),
        // Many tools label Markdown as text/plain.
        new(".md", DocumentKind.Markdown, ["text/markdown", "text/x-markdown", "text/plain"]),
        new(".txt", DocumentKind.Text, ["text/plain"]),
        new(".docx", DocumentKind.Docx, ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"]),
        new(".html", DocumentKind.Html, ["text/html"]),
    ];

    private static readonly FrozenDictionary<string, DocumentFormat> ByExtension =
        All.ToFrozenDictionary(f => f.Extension, StringComparer.OrdinalIgnoreCase);

    public static DocumentFormat? FindByKey(string key)
    {
        var extension = Path.GetExtension(key);
        return extension.Length > 0 && ByExtension.TryGetValue(extension, out var format) ? format : null;
    }

    /// <summary>Compares the media type only; parameters such as <c>charset</c> are ignored.</summary>
    public static bool Accepts(this DocumentFormat format, string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mediaType = contentType.Split(';', 2)[0].Trim();
        return format.ContentTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase);
    }
}
