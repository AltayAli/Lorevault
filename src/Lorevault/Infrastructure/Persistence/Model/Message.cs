namespace Lorevault.Infrastructure.Persistence.Model;

/// <summary>One turn of a conversation. Messages are append-only.</summary>
internal sealed class Message
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid ConversationId { get; init; }

    /// <summary>
    /// Zero-based position inside the conversation. A user question and its answer are written in one transaction,
    /// so <c>created_at</c> (transaction time) ties; the ordinal gives the order, and its unique index rejects two
    /// concurrent writers appending to the same conversation.
    /// </summary>
    public int Ordinal { get; init; }

    public MessageRole Role { get; init; }

    public required string Content { get; init; }

    /// <summary>
    /// <c>document_chunks.id</c> values used as context for an assistant answer (empty for user messages).
    /// Debug data only: no foreign key, because re-ingestion replaces chunks and their ids.
    /// </summary>
    public long[] RetrievedChunkIds { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }
}
