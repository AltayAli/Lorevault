using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Lorevault.Features.Ingestion;
using Lorevault.Features.Ingestion.Parsing;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Lorevault.Tests.Unit.Ingestion;

public sealed class ParserTests
{
    private static readonly ParseLimits Limits = new(MaxChars: 1_000_000, MaxPdfPages: 100, MaxUnpackedBytes: 50_000_000);

    private static string Extract(DocumentKind kind, byte[] content, ParseLimits limits) =>
        TextExtractor.Extract(kind, content, limits, TestContext.Current.CancellationToken);

    [Fact]
    public void Text_is_decoded_as_utf8_and_normalized()
    {
        var bytes = Encoding.UTF8.GetBytes("Salam dünya,\r\n  şəhər   və  ölkə.\r\n\r\n\r\n\tİkinci paraqraf.\u0000");

        Extract(DocumentKind.Text, bytes, Limits).Should().Be("Salam dünya,\nşəhər və ölkə.\n\nİkinci paraqraf.");
    }

    [Fact]
    public void Text_with_a_utf16_bom_is_decoded()
    {
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Merhaba çağ")).ToArray();

        Extract(DocumentKind.Text, bytes, Limits).Should().Be("Merhaba çağ");
    }

    [Fact]
    public void Markdown_is_kept_as_text()
    {
        var bytes = Encoding.UTF8.GetBytes("# Title\n\n- item *one*\n- item two\n");

        Extract(DocumentKind.Markdown, bytes, Limits).Should().Be("# Title\n\n- item *one*\n- item two");
    }

    [Fact]
    public void Html_markup_scripts_and_styles_are_stripped_and_blocks_become_paragraphs()
    {
        const string html = """
            <html><head><title>Page title</title><style>p { color: red }</style></head>
            <body>
              <h1>Heading</h1>
              <p>First   <b>bold</b>
                 paragraph.<br>Next line.</p>
              <script>alert('x')</script>
              <ul><li>One</li><li>Two</li></ul>
              <table><tr><td>A1</td><td>B1</td></tr></table>
              <pre>keep   spacing</pre>
            </body></html>
            """;

        var text = Extract(DocumentKind.Html, Encoding.UTF8.GetBytes(html), Limits);

        text.Should().Be("Page title\n\nHeading\n\nFirst bold paragraph.\nNext line.\n\nOne\n\nTwo\n\nA1 B1\n\nkeep spacing");
        text.Should().NotContain("alert").And.NotContain("color");
    }

    [Fact]
    public void Pdf_text_layer_is_extracted_page_by_page()
    {
        var pdf = BuildPdf("First page text", "Second page text");

        var text = Extract(DocumentKind.Pdf, pdf, Limits);

        text.Should().Be("First page text\n\nSecond page text");
    }

    [Fact]
    public void Pdf_without_a_text_layer_yields_empty_text()
    {
        var pdf = BuildPdf(string.Empty);

        Extract(DocumentKind.Pdf, pdf, Limits).Should().BeEmpty();
    }

    [Theory]
    [InlineData(nameof(DocumentKind.Pdf))]
    [InlineData(nameof(DocumentKind.Docx))]
    public void Corrupt_binary_documents_raise_a_parse_exception(string kind)
    {
        var garbage = Encoding.ASCII.GetBytes("this is not a real document at all");

        var act = () => Extract(Enum.Parse<DocumentKind>(kind), garbage, Limits);

        act.Should().Throw<DocumentParseException>();
    }

    [Fact]
    public void Docx_paragraphs_and_table_cells_are_extracted_in_order()
    {
        var docx = BuildDocx(body =>
        {
            body.Append(Paragraph("Başlıq"));
            body.Append(Paragraph("Birinci abzas."));
            body.Append(new Table(new TableRow(new TableCell(Paragraph("Hücrə 1")), new TableCell(Paragraph("Hücrə 2")))));
        });

        Extract(DocumentKind.Docx, docx, Limits).Should().Be("Başlıq\n\nBirinci abzas.\n\nHücrə 1\n\nHücrə 2");
    }

    [Fact]
    public void Deeply_nested_html_is_walked_without_recursion()
    {
        const int depth = 100_000;
        var html = string.Concat(Enumerable.Repeat("<span>", depth)) + "deep text" + string.Concat(Enumerable.Repeat("</span>", depth));

        Extract(DocumentKind.Html, Encoding.UTF8.GetBytes(html), Limits).Should().Be("deep text");
    }

    [Theory]
    [InlineData(nameof(DocumentKind.Text))]
    [InlineData(nameof(DocumentKind.Html))]
    [InlineData(nameof(DocumentKind.Pdf))]
    [InlineData(nameof(DocumentKind.Docx))]
    public void Text_over_the_character_limit_is_a_limit_failure(string kind)
    {
        var parsed = Enum.Parse<DocumentKind>(kind);
        var words = string.Join(' ', Enumerable.Repeat("word", 200));
        var content = parsed switch
        {
            DocumentKind.Pdf => BuildPdf(words[..80], words[..80], words[..80]),
            DocumentKind.Docx => BuildDocx(body => body.Append(Paragraph(words))),
            _ => Encoding.UTF8.GetBytes(words),
        };

        var act = () => Extract(parsed, content, Limits with { MaxChars = 100 });

        act.Should().Throw<DocumentLimitExceededException>().WithMessage("*100 characters*");
    }

    [Fact]
    public void Pdf_with_too_many_pages_is_rejected_before_reading_them()
    {
        var act = () => Extract(DocumentKind.Pdf, BuildPdf("a", "b", "c"), Limits with { MaxPdfPages = 2 });

        act.Should().Throw<DocumentLimitExceededException>().WithMessage("*3 pages*");
    }

    [Fact]
    public void Docx_that_unpacks_beyond_the_limit_is_rejected_before_parsing()
    {
        var docx = BuildDocx(body => body.Append(Paragraph(new string('a', 10_000))));

        var act = () => Extract(DocumentKind.Docx, docx, Limits with { MaxUnpackedBytes = 5_000 });

        act.Should().Throw<DocumentLimitExceededException>().WithMessage("*unpacks*");
    }

    [Fact]
    public void Invalid_utf8_text_falls_back_to_windows_1254()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(1254).GetBytes("Ağaç, şeker, ılık, İstanbul");

        Extract(DocumentKind.Text, bytes, Limits).Should().Be("Ağaç, şeker, ılık, İstanbul");
    }

    private static byte[] BuildPdf(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var pageText in pages)
        {
            var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            if (pageText.Length > 0)
            {
                page.AddText(pageText, 12, new PdfPoint(50, 700), font);
            }
        }

        return builder.Build();
    }

    private static byte[] BuildDocx(Action<Body> fill)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            var body = new Body();
            fill(body);
            main.Document = new Document(body);
        }

        return stream.ToArray();
    }

    private static Paragraph Paragraph(string text) => new(new Run(new Text(text)));
}
