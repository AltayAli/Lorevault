using System.ComponentModel.DataAnnotations;

namespace Lorevault.Features.Chat;

/// <summary>
/// Retrieval and generation settings (<c>Chat:</c> section). Named apart from
/// <see cref="Microsoft.Extensions.AI.ChatOptions"/>, which carries the per-request model options.
/// </summary>
internal sealed class ChatRagOptions : IValidatableObject
{
    public const string SectionName = "Chat";

    /// <summary>Chunks fetched by vector search before the score threshold is applied.</summary>
    [Range(1, 50)]
    public int TopK { get; init; } = 5;

    /// <summary>Minimum cosine similarity (1 − cosine distance) for a chunk to be used as context. Tune on real documents.</summary>
    [Range(0.0, 1.0)]
    public double MinScore { get; init; } = 0.45;

    /// <summary>
    /// HNSW candidate list size (recall); raised to <see cref="TopK"/> when lower. With <c>hnsw.iterative_scan = off</c> a scan
    /// returns at most <c>ef_search</c> rows; pgvector 1.0 defaults to <c>strict_order</c>, which keeps scanning, but a
    /// candidate list smaller than k still lowers recall.
    /// </summary>
    [Range(10, 1000)]
    public int HnswEfSearch { get; init; } = 40;

    /// <summary>Prior messages (user + assistant) sent with a question.</summary>
    [Range(0, 50)]
    public int HistoryMaxMessages { get; init; } = 6;

    /// <summary>Character budget for prior messages; the newest messages are kept.</summary>
    [Range(0, 32_000)]
    public int HistoryMaxChars { get; init; } = 4_000;

    /// <summary>Character budget for retrieved context; lower-ranked chunks that do not fit are dropped.</summary>
    [Range(1_000, 64_000)]
    public int MaxContextChars { get; init; } = 10_000;

    [Range(1, 8_000)]
    public int MaxQuestionChars { get; init; } = 2_000;

    /// <summary>Ollama context window (<c>num_ctx</c>). The Ollama default of 4096 is smaller than the assembled prompt.</summary>
    [Range(2_048, 32_768)]
    public int NumCtx { get; init; } = 8_192;

    /// <summary>Answer length limit (<c>num_predict</c>).</summary>
    [Range(64, 4_096)]
    public int MaxAnswerTokens { get; init; } = 1_024;

    [Range(0.0, 2.0)]
    public float Temperature { get; init; } = 0.2f;

    /// <summary>
    /// Wall-clock limit for one streamed answer. <see cref="MaxAnswerTokens"/> bounds length, but a stalled Ollama stream
    /// would otherwise only end when the client disconnects.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:15:00")]
    public TimeSpan AnswerTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Questions (<c>POST /api/chat/ask</c>) one user may send per fixed one-minute window.</summary>
    [Range(1, 1_000)]
    public int QuestionsPerMinute { get; init; } = 10;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MaxAnswerTokens * 2 > NumCtx)
        {
            yield return new ValidationResult(
                "Chat:MaxAnswerTokens must be at most half of Chat:NumCtx (the prompt needs the rest).",
                [nameof(MaxAnswerTokens)]);
        }
    }
}
