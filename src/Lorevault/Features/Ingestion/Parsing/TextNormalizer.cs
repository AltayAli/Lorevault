using System.Text;
using System.Text.RegularExpressions;

namespace Lorevault.Features.Ingestion.Parsing;

/// <summary>
/// Canonical text shape for the chunker: <c>\n</c> line ends, no control characters, spaces collapsed and trimmed
/// per line, paragraphs separated by exactly one blank line.
/// </summary>
internal static partial class TextNormalizer
{
    public static string Normalize(string text)
    {
        var cleaned = ControlCharacters().Replace(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), " ");

        var builder = new StringBuilder(cleaned.Length);
        var pendingBlankLine = false;
        foreach (var rawLine in cleaned.Split('\n'))
        {
            var line = HorizontalWhitespace().Replace(rawLine, " ").Trim();
            if (line.Length == 0)
            {
                pendingBlankLine = builder.Length > 0;
                continue;
            }

            if (builder.Length > 0)
            {
                builder.Append(pendingBlankLine ? "\n\n" : "\n");
            }

            builder.Append(line);
            pendingBlankLine = false;
        }

        return builder.ToString();
    }

    // Everything in Cc except \n and \t, plus zero-width / BOM characters.
    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F​﻿]")]
    private static partial Regex ControlCharacters();

    [GeneratedRegex(@"[\t   -   　]+")]
    private static partial Regex HorizontalWhitespace();
}
