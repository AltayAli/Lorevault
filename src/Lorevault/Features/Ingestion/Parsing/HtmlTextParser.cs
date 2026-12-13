using System.Collections.Frozen;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Lorevault.Features.Ingestion.Parsing;

/// <summary>
/// Strips markup: keeps the title and body text, drops scripts/styles, turns block elements into paragraph breaks.
/// Walks the DOM with an explicit stack: recursion over a deeply nested document (crafted &lt;div&gt; towers) would
/// overflow the thread stack, which cannot be caught and would take the whole API down.
/// </summary>
internal static class HtmlTextParser
{
    private static readonly FrozenSet<string> Skipped = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase, "script", "style", "noscript", "template", "head", "svg", "iframe", "object");

    private static readonly FrozenSet<string> Blocks = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "p", "div", "section", "article", "main", "header", "footer", "aside", "nav", "blockquote", "pre",
        "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "dl", "dt", "dd", "table", "tr", "figure", "figcaption",
        "hr", "address", "details", "summary");

    public static string Parse(byte[] content, ParseLimits limits)
    {
        var parser = new HtmlParser();
        using var document = parser.ParseDocument(new MemoryStream(content));
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(document.Title))
        {
            builder.Append(document.Title).Append("\n\n");
        }

        Walk(document.Body ?? (INode)document.DocumentElement, builder, limits);
        return builder.ToString();
    }

    private static void Walk(INode root, StringBuilder builder, ParseLimits limits)
    {
        // Entries are either a node to visit or a pending text to emit after its element's children (closing marker).
        var stack = new Stack<(INode? Node, string? Text, bool InPre)>();
        stack.Push((root, null, false));
        while (stack.Count > 0)
        {
            var (node, text, inPre) = stack.Pop();
            if (node is null)
            {
                builder.Append(text);
                continue;
            }

            Visit(node, inPre, builder, stack);
            TextExtractor.EnsureWithin(builder.Length, limits);
        }
    }

    private static void Visit(INode node, bool inPre, StringBuilder builder, Stack<(INode? Node, string? Text, bool InPre)> stack)
    {
        switch (node)
        {
            case IText text:
                builder.Append(inPre ? text.Data : CollapseWhitespace(text.Data));
                return;
            case IElement element when Skipped.Contains(element.LocalName):
                return;
            case IElement element when element.LocalName is "br":
                builder.Append('\n');
                return;
            case IElement element when element.LocalName is "td" or "th":
                stack.Push((null, "\t", inPre));
                PushChildren(element, inPre, stack);
                return;
            case IElement element when Blocks.Contains(element.LocalName):
                builder.Append("\n\n");
                stack.Push((null, "\n\n", inPre));
                PushChildren(element, inPre || element.LocalName is "pre", stack);
                return;
            default:
                PushChildren(node, inPre, stack);
                return;
        }
    }

    private static void PushChildren(INode node, bool inPre, Stack<(INode? Node, string? Text, bool InPre)> stack)
    {
        for (var i = node.ChildNodes.Length - 1; i >= 0; i--)
        {
            stack.Push((node.ChildNodes[i], null, inPre));
        }
    }

    private static string CollapseWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        var previousWasSpace = false;
        foreach (var c in text)
        {
            var isSpace = char.IsWhiteSpace(c);
            if (!isSpace || !previousWasSpace)
            {
                builder.Append(isSpace ? ' ' : c);
            }

            previousWasSpace = isSpace;
        }

        return builder.ToString();
    }
}
