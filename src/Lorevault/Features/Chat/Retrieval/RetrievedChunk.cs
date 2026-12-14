namespace Lorevault.Features.Chat.Retrieval;

/// <summary>A context chunk with its cosine similarity to the question (1 = same direction).</summary>
internal sealed record RetrievedChunk(long Id, string Text, double Score);

/// <param name="Chunks">Chunks at or above the score threshold, best first.</param>
/// <param name="BestScore">Best similarity among all candidates, including rejected ones; null when the index is empty.</param>
internal sealed record RetrievalResult(IReadOnlyList<RetrievedChunk> Chunks, double? BestScore);
