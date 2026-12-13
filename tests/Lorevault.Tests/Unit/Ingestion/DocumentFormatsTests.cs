using Lorevault.Features.Ingestion;

namespace Lorevault.Tests.Unit.Ingestion;

public sealed class DocumentFormatsTests
{
    [Theory]
    [InlineData("docs/guide.pdf", nameof(DocumentKind.Pdf))]
    [InlineData("README.MD", nameof(DocumentKind.Markdown))]
    [InlineData("a/b/notes.txt", nameof(DocumentKind.Text))]
    [InlineData("report.final.docx", nameof(DocumentKind.Docx))]
    [InlineData("page.html", nameof(DocumentKind.Html))]
    public void Allowed_extensions_are_recognised_case_insensitively(string key, string kind)
    {
        DocumentFormats.FindByKey(key)!.Kind.Should().Be(Enum.Parse<DocumentKind>(kind));
    }

    [Theory]
    [InlineData("page.htm")]
    [InlineData("legacy.doc")]
    [InlineData("image.png")]
    [InlineData("noextension")]
    [InlineData("folder.pdf/file")]
    [InlineData("archive.pdf.zip")]
    public void Other_extensions_are_rejected(string key)
    {
        DocumentFormats.FindByKey(key).Should().BeNull();
    }

    [Theory]
    [InlineData(".pdf", "application/pdf", true)]
    [InlineData(".pdf", "APPLICATION/PDF", true)]
    [InlineData(".txt", "text/plain; charset=utf-8", true)]
    [InlineData(".md", "text/plain", true)]
    [InlineData(".md", "text/markdown", true)]
    [InlineData(".html", "text/html;charset=UTF-8", true)]
    [InlineData(".pdf", "binary/octet-stream", false)]
    [InlineData(".txt", "text/html", false)]
    [InlineData(".docx", "application/msword", false)]
    [InlineData(".pdf", "", false)]
    [InlineData(".pdf", null, false)]
    public void Content_type_must_match_the_extension(string extension, string? contentType, bool expected)
    {
        DocumentFormats.FindByKey("x" + extension)!.Accepts(contentType).Should().Be(expected);
    }
}
