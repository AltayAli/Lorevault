using System.Text.RegularExpressions;

namespace Lorevault.Features.Ingestion.Chunking;

/// <summary>
/// Cheap, deterministic token estimate for sizing chunks. bge-m3 uses a SentencePiece (XLM-R) vocabulary; shipping it
/// is not worth it for sizing, so a word counts ~1 token per 4 letters (agglutinative TR/AZ words split into several
/// pieces), digits ~1 per 3, each punctuation mark 1. Errs on the high side, well below the model's 8192-token window.
/// </summary>
internal static partial class TokenEstimator
{
    public static int Count(string text)
    {
        var tokens = 0;
        foreach (var match in Pieces().EnumerateMatches(text))
        {
            var piece = text.AsSpan(match.Index, match.Length);
            tokens += char.IsLetter(piece[0]) ? Ceiling(piece.Length, 4)
                : char.IsDigit(piece[0]) ? Ceiling(piece.Length, 3)
                : 1;
        }

        return tokens;
    }

    private static int Ceiling(int length, int perToken) => (length + perToken - 1) / perToken;

    [GeneratedRegex(@"\p{L}[\p{L}\p{M}]*|\p{Nd}+|[^\s\p{L}\p{Nd}]")]
    private static partial Regex Pieces();
}
