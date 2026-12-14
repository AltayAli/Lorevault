using Lorevault.Features.Chat.Prompting;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lorevault.Features.Chat.Conversations;

/// <summary>Conversation state a question is answered in: where the next messages go and what the model sees as history.</summary>
/// <param name="IsNew">No row yet; created together with the first exchange.</param>
/// <param name="PreviousQuestion">Latest stored user question, embedded with a follow-up so retrieval keeps the topic.</param>
internal sealed record ConversationState(
    Guid Id,
    bool IsNew,
    IReadOnlyList<HistoryMessage> History,
    string? PreviousQuestion)
{
    public static ConversationState New() => new(Guid.CreateVersion7(), IsNew: true, History: [], PreviousQuestion: null);
}

/// <summary>One answered question, written in a single transaction after the answer stream has completed.</summary>
internal sealed record Exchange(
    string OwnerSub,
    ConversationState Conversation,
    string Question,
    Guid AnswerId,
    string Answer,
    IReadOnlyList<long> ChunkIds);

internal enum SaveOutcome
{
    Saved,

    /// <summary>The conversation was deleted while the answer was generated.</summary>
    ConversationGone,

    /// <summary>Unique ordinal violated anyway (fallback; writers are serialized by the conversation row lock).</summary>
    Conflict,
}

/// <summary>Owner-scoped reads and writes of conversations. Every query filters by the owner's <c>sub</c>.</summary>
internal sealed class ConversationStore(LorevaultDbContext db)
{
    /// <summary>Returns <see langword="null"/> when the conversation does not exist or belongs to someone else.</summary>
    public async Task<ConversationState?> LoadAsync(string ownerSub, Guid conversationId, int historyMessages, CancellationToken cancellationToken)
    {
        var owned = await db.Conversations.AnyAsync(c => c.Id == conversationId && c.OwnerSub == ownerSub, cancellationToken);
        if (!owned)
        {
            return null;
        }

        // Bounded read of the newest messages (never the whole thread); at least two so the previous question is found.
        var recent = await db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.Ordinal)
            .Take(Math.Max(historyMessages, 2))
            .Select(m => new { m.Role, m.Content })
            .ToListAsync(cancellationToken);

        var history = recent
            .Take(historyMessages)
            .Reverse()
            .Select(m => new HistoryMessage(m.Role, m.Content))
            .ToList();
        var previousQuestion = recent.FirstOrDefault(m => m.Role == MessageRole.User)?.Content;
        return new ConversationState(conversationId, IsNew: false, history, previousQuestion);
    }

    /// <summary>
    /// Stores the question and its answer together. Call only after the answer is complete: the transaction (and with it
    /// <c>now()</c> for <c>created_at</c> / <c>updated_at</c>) starts here, not when the question arrived.
    /// </summary>
    public async Task<SaveOutcome> SaveExchangeAsync(Exchange exchange, CancellationToken cancellationToken)
    {
        var conversation = exchange.Conversation;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var nextOrdinal = 0;
        if (conversation.IsNew)
        {
            db.Conversations.Add(new Conversation
            {
                Id = conversation.Id,
                OwnerSub = exchange.OwnerSub,
                Title = ConversationTitle.From(exchange.Question),
            });
        }
        else
        {
            // Database clock only, so list ordering never depends on API host clocks.
            var touched = await db.Database.ExecuteSqlAsync(
                $"UPDATE app.conversations SET updated_at = now() WHERE id = {conversation.Id} AND owner_sub = {exchange.OwnerSub}",
                cancellationToken);
            if (touched == 0)
            {
                return SaveOutcome.ConversationGone;
            }

            // The UPDATE above holds the conversation row lock until commit, so concurrent asks on one conversation
            // append one after the other here instead of colliding on an ordinal read before generation.
            nextOrdinal = await db.Messages
                .Where(m => m.ConversationId == conversation.Id)
                .MaxAsync(m => (int?)m.Ordinal, cancellationToken) + 1 ?? 0;
        }

        db.Messages.AddRange(
            new Message
            {
                ConversationId = conversation.Id,
                Ordinal = nextOrdinal,
                Role = MessageRole.User,
                Content = exchange.Question,
            },
            new Message
            {
                Id = exchange.AnswerId,
                ConversationId = conversation.Id,
                Ordinal = nextOrdinal + 1,
                Role = MessageRole.Assistant,
                Content = exchange.Answer,
                RetrievedChunkIds = [.. exchange.ChunkIds],
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return SaveOutcome.Conflict;
        }

        await transaction.CommitAsync(cancellationToken);
        return SaveOutcome.Saved;
    }

    /// <summary>
    /// One page of the owner's conversations, newest activity first. Keyset on <c>(updated_at, id)</c> as a row-value
    /// comparison, so the <c>(owner_sub, updated_at DESC, id DESC)</c> index serves both filter and order.
    /// </summary>
    public async Task<ConversationPage> ListAsync(string ownerSub, ConversationCursor? after, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Conversations.AsNoTracking().Where(c => c.OwnerSub == ownerSub);
        if (after is { } cursor)
        {
            var updatedAt = cursor.UpdatedAt;
            var id = cursor.Id;
            query = query.Where(c => EF.Functions.LessThan(
                ValueTuple.Create(c.UpdatedAt, c.Id),
                ValueTuple.Create(updatedAt, id)));
        }

        // One extra row tells whether another page exists without a COUNT.
        var rows = await query
            .OrderByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.Id)
            .Take(pageSize + 1)
            .Select(c => new ConversationSummary(c.Id, c.Title, c.CreatedAt, c.UpdatedAt))
            .ToListAsync(cancellationToken);

        if (rows.Count <= pageSize)
        {
            return new ConversationPage(rows, NextCursor: null);
        }

        var items = rows[..pageSize];
        var last = items[^1];
        return new ConversationPage(items, new ConversationCursor(last.UpdatedAt, last.Id).Encode());
    }

    /// <summary>
    /// The conversation with at most <paramref name="maxMessages"/> of its newest messages, oldest first. Returns
    /// <see langword="null"/> when the conversation does not exist or belongs to someone else.
    /// </summary>
    public async Task<ConversationDetail?> GetAsync(string ownerSub, Guid conversationId, int maxMessages, CancellationToken cancellationToken)
    {
        var conversation = await db.Conversations
            .AsNoTracking()
            .Where(c => c.Id == conversationId && c.OwnerSub == ownerSub)
            .Select(c => new { c.Id, c.Title, c.CreatedAt, c.UpdatedAt })
            .SingleOrDefaultAsync(cancellationToken);
        if (conversation is null)
        {
            return null;
        }

        // Bounded: newest first plus one probe row, then flipped to chronological order.
        var newest = await db.Messages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.Ordinal)
            .Take(maxMessages + 1)
            .Select(m => new { m.Id, m.Role, m.Content, m.CreatedAt })
            .ToListAsync(cancellationToken);
        var hasEarlier = newest.Count > maxMessages;
        var messages = newest.Take(maxMessages).Reverse();

        return new ConversationDetail(
            conversation.Id,
            conversation.Title,
            conversation.CreatedAt,
            conversation.UpdatedAt,
            [.. messages.Select(m => new ConversationMessage(m.Id, RoleName(m.Role), m.Content, m.CreatedAt))],
            hasEarlier);
    }

    /// <summary>Deletes the conversation and (cascade) its messages. <see langword="false"/> when not found or not owned.</summary>
    public async Task<bool> DeleteAsync(string ownerSub, Guid conversationId, CancellationToken cancellationToken)
    {
        var deleted = await db.Conversations
            .Where(c => c.Id == conversationId && c.OwnerSub == ownerSub)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    private static string RoleName(MessageRole role) => role switch
    {
        MessageRole.User => "user",
        MessageRole.Assistant => "assistant",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown message role."),
    };
}
