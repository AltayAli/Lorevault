using System.Text;
using System.Text.RegularExpressions;

namespace Lorevault.Features.Ingestion.Chunking;

internal sealed record TextChunk(string Text, int TokenCount);

/// <summary>
/// Greedy packer over normalized text (<see cref="Parsing.TextNormalizer"/>): whole paragraphs where they fit, else
/// sentences, else word windows. Each new chunk starts with the tail of the previous one, up to the overlap budget.
/// </summary>
internal sealed partial class TextChunker
{
    private const string ParagraphSeparator = "\n\n";

    private readonly int maxTokens;
    private readonly int overlapTokens;

    public TextChunker(int maxTokens, int overlapTokens)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTokens, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(overlapTokens);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(overlapTokens * 2, maxTokens, nameof(overlapTokens));
        this.maxTokens = maxTokens;
        this.overlapTokens = overlapTokens;
    }

    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        var chunks = new List<TextChunk>();
        var current = new List<Unit>();
        var currentTokens = 0;

        foreach (var unit in Units(text))
        {
            if (current.Count > 0 && currentTokens + unit.Tokens > maxTokens)
            {
                chunks.Add(Join(current));
                current = OverlapTail(current);
                currentTokens = current.Sum(u => u.Tokens);
                while (current.Count > 0 && currentTokens + unit.Tokens > maxTokens)
                {
                    currentTokens -= current[0].Tokens;
                    current.RemoveAt(0);
                }
            }

            current.Add(unit);
            currentTokens += unit.Tokens;
        }

        if (current.Count > 0)
        {
            chunks.Add(Join(current));
        }

        return chunks;
    }

    private List<Unit> OverlapTail(List<Unit> chunk)
    {
        var tail = new List<Unit>();
        var tokens = 0;
        for (var i = chunk.Count - 1; i >= 0 && tokens + chunk[i].Tokens <= overlapTokens; i--)
        {
            tail.Insert(0, chunk[i]);
            tokens += chunk[i].Tokens;
        }

        return tail;
    }

    private static TextChunk Join(List<Unit> units)
    {
        var builder = new StringBuilder();
        foreach (var unit in units)
        {
            if (builder.Length > 0)
            {
                builder.Append(unit.StartsParagraph ? ParagraphSeparator : " ");
            }

            builder.Append(unit.Text);
        }

        var text = builder.ToString();
        return new TextChunk(text, Math.Max(1, TokenEstimator.Count(text)));
    }

    private IEnumerable<Unit> Units(string text)
    {
        foreach (var paragraph in text.Split(ParagraphSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tokens = TokenEstimator.Count(paragraph);
            if (tokens <= maxTokens)
            {
                yield return new Unit(paragraph, tokens, StartsParagraph: true);
                continue;
            }

            var first = true;
            foreach (var piece in SplitOversized(paragraph))
            {
                yield return piece with { StartsParagraph = first };
                first = false;
            }
        }
    }

    private IEnumerable<Unit> SplitOversized(string paragraph)
    {
        foreach (var sentence in SentenceBoundary().Split(paragraph))
        {
            if (sentence.Length == 0)
            {
                continue;
            }

            var tokens = TokenEstimator.Count(sentence);
            if (tokens <= maxTokens)
            {
                yield return new Unit(sentence, tokens, StartsParagraph: false);
                continue;
            }

            foreach (var window in WordWindows(sentence))
            {
                yield return window;
            }
        }
    }

    private IEnumerable<Unit> WordWindows(string sentence)
    {
        var words = new List<string>();
        var tokens = 0;
        foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(HardSplit))
        {
            var wordTokens = TokenEstimator.Count(word);
            if (words.Count > 0 && tokens + wordTokens > maxTokens)
            {
                yield return new Unit(string.Join(' ', words), tokens, StartsParagraph: false);
                words.Clear();
                tokens = 0;
            }

            words.Add(word);
            tokens += wordTokens;
        }

        if (words.Count > 0)
        {
            yield return new Unit(string.Join(' ', words), tokens, StartsParagraph: false);
        }
    }

    /// <summary>A single "word" over the limit (base64, long URLs) is cut into fixed-size pieces.</summary>
    private IEnumerable<string> HardSplit(string word)
    {
        if (TokenEstimator.Count(word) <= maxTokens)
        {
            yield return word;
            yield break;
        }

        // One token per character is the worst case of the estimate, so maxTokens characters always fit.
        var size = maxTokens;
        for (var start = 0; start < word.Length; start += size)
        {
            yield return word.Substring(start, Math.Min(size, word.Length - start));
        }
    }

    [GeneratedRegex(@"(?<=[.!?…])\s+|\n")]
    private static partial Regex SentenceBoundary();

    private sealed record Unit(string Text, int Tokens, bool StartsParagraph);
}
