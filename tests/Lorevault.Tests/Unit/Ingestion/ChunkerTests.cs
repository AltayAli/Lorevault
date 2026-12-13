using Lorevault.Features.Ingestion.Chunking;

namespace Lorevault.Tests.Unit.Ingestion;

public sealed class ChunkerTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("abcd", 1)]
    [InlineData("abcde", 2)]
    [InlineData("Salam, dünya!", 2 + 1 + 2 + 1)]
    [InlineData("12345", 2)]
    [InlineData("şəhərlərimizdən", 4)]
    public void Token_estimate_counts_word_pieces_digits_and_punctuation(string text, int expected)
    {
        TokenEstimator.Count(text).Should().Be(expected);
    }

    [Fact]
    public void Empty_text_has_no_chunks()
    {
        new TextChunker(64, 8).Chunk(string.Empty).Should().BeEmpty();
    }

    [Fact]
    public void Short_text_is_one_chunk_with_paragraphs_kept()
    {
        var chunks = new TextChunker(64, 8).Chunk("First paragraph.\n\nSecond paragraph.");

        chunks.Should().ContainSingle().Which.Text.Should().Be("First paragraph.\n\nSecond paragraph.");
    }

    [Fact]
    public void Paragraphs_are_packed_without_splitting_and_never_exceed_the_limit()
    {
        var paragraphs = Enumerable.Range(1, 12).Select(i => $"Paragraph {i} has a few words in it.").ToList();

        var chunks = new TextChunker(40, 0).Chunk(string.Join("\n\n", paragraphs));

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().AllSatisfy(c => c.TokenCount.Should().BeLessThanOrEqualTo(40));
        // No overlap: every paragraph appears exactly once and whole.
        string.Join("\n\n", chunks.Select(c => c.Text)).Should().Be(string.Join("\n\n", paragraphs));
    }

    [Fact]
    public void Next_chunk_starts_with_the_tail_of_the_previous_one()
    {
        var paragraphs = Enumerable.Range(1, 8).Select(i => $"Paragraph number {i} here.").ToList();

        var chunks = new TextChunker(30, 10).Chunk(string.Join("\n\n", paragraphs));

        chunks.Should().HaveCountGreaterThan(1);
        for (var i = 1; i < chunks.Count; i++)
        {
            var previousLast = chunks[i - 1].Text.Split("\n\n")[^1];
            chunks[i].Text.Should().StartWith(previousLast);
        }
    }

    [Fact]
    public void Oversized_paragraph_is_split_at_sentence_boundaries()
    {
        var sentences = Enumerable.Range(1, 10).Select(i => $"Sentence {i} talks about something.").ToList();

        var chunks = new TextChunker(30, 0).Chunk(string.Join(' ', sentences));

        chunks.Should().AllSatisfy(c =>
        {
            c.TokenCount.Should().BeLessThanOrEqualTo(30);
            c.Text.Should().EndWith(".");
        });
        string.Join(' ', chunks.Select(c => c.Text)).Should().Be(string.Join(' ', sentences));
    }

    [Fact]
    public void Sentence_longer_than_the_limit_is_split_into_word_windows()
    {
        var sentence = string.Join(' ', Enumerable.Repeat("word", 100));

        var chunks = new TextChunker(20, 0).Chunk(sentence);

        chunks.Should().HaveCount(5);
        chunks.Should().AllSatisfy(c => c.TokenCount.Should().Be(20));
    }

    [Fact]
    public void Single_huge_token_run_is_hard_split()
    {
        var blob = new string('a', 1000);

        var chunks = new TextChunker(64, 0).Chunk(blob);

        chunks.Should().AllSatisfy(c => c.TokenCount.Should().BeLessThanOrEqualTo(64));
        string.Concat(chunks.Select(c => c.Text.Replace(" ", string.Empty, StringComparison.Ordinal))).Should().Be(blob);
    }

    [Fact]
    public void Punctuation_run_never_exceeds_the_limit()
    {
        var chunks = new TextChunker(64, 0).Chunk(new string('!', 500));

        chunks.Should().AllSatisfy(c => c.TokenCount.Should().BeLessThanOrEqualTo(64));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(64, -1)]
    [InlineData(64, 33)]
    public void Invalid_sizes_are_rejected(int maxTokens, int overlapTokens)
    {
        var act = () => new TextChunker(maxTokens, overlapTokens);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
