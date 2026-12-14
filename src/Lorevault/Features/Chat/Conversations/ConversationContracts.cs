namespace Lorevault.Features.Chat.Conversations;

/// <summary>One row of the conversation list, newest activity first.</summary>
internal sealed record ConversationSummary(Guid Id, string Title, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <param name="NextCursor">Opaque; pass as <c>cursor</c> for the next page. <see langword="null"/> on the last page.</param>
internal sealed record ConversationPage(IReadOnlyList<ConversationSummary> Items, string? NextCursor);

/// <param name="Role"><c>user</c> or <c>assistant</c>.</param>
internal sealed record ConversationMessage(Guid Id, string Role, string Content, DateTimeOffset CreatedAt);

/// <summary>A conversation with its newest messages in order. Retrieved chunk ids stay server-side (debug data only).</summary>
/// <param name="HasEarlierMessages">More messages exist before the first one returned (read is capped).</param>
internal sealed record ConversationDetail(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ConversationMessage> Messages,
    bool HasEarlierMessages);
