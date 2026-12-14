using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Lorevault.Features.Chat.Conversations;

/// <summary>
/// The caller's own conversations. Anything not owned by the caller's <c>sub</c> is 404, never 403: whether someone
/// else's conversation exists is not revealed.
/// </summary>
internal static class ConversationEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>Cap on messages returned by GET; a UI shows the newest ones (rate limit keeps threads short anyway).</summary>
    public const int MaxMessages = 500;

    public static RouteGroupBuilder MapConversationEndpoints(this RouteGroupBuilder chat)
    {
        var conversations = chat.MapGroup("/conversations");
        conversations.MapGet("/", ListAsync).WithName("ListConversations");
        conversations.MapGet("/{id:guid}", GetAsync).WithName("GetConversation");
        conversations.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteConversation");
        return chat;
    }

    internal static async Task<Results<Ok<ConversationPage>, ValidationProblem, ProblemHttpResult>> ListAsync(
        string? cursor,
        int? limit,
        ClaimsPrincipal user,
        ConversationStore store,
        CancellationToken cancellationToken)
    {
        if (ChatUser.OwnerSub(user) is not { } ownerSub)
        {
            return ChatUser.MissingSub();
        }

        var errors = new Dictionary<string, string[]>();
        var pageSize = limit ?? DefaultPageSize;
        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["limit"] = [$"Limit must be between 1 and {MaxPageSize}."];
        }

        ConversationCursor? after = null;
        if (cursor is not null && !ConversationCursor.TryDecode(cursor, out after))
        {
            errors["cursor"] = ["Cursor is invalid."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        return TypedResults.Ok(await store.ListAsync(ownerSub, after, pageSize, cancellationToken));
    }

    internal static async Task<Results<Ok<ConversationDetail>, ProblemHttpResult>> GetAsync(
        Guid id,
        ClaimsPrincipal user,
        ConversationStore store,
        CancellationToken cancellationToken)
    {
        if (ChatUser.OwnerSub(user) is not { } ownerSub)
        {
            return ChatUser.MissingSub();
        }

        return await store.GetAsync(ownerSub, id, MaxMessages, cancellationToken) is { } detail
            ? TypedResults.Ok(detail)
            : NotFound();
    }

    internal static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id,
        ClaimsPrincipal user,
        ConversationStore store,
        ILogger<ConversationStore> logger,
        CancellationToken cancellationToken)
    {
        if (ChatUser.OwnerSub(user) is not { } ownerSub)
        {
            return ChatUser.MissingSub();
        }

        if (!await store.DeleteAsync(ownerSub, id, cancellationToken))
        {
            return NotFound();
        }

        ChatLog.ConversationDeleted(logger, id);
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult NotFound() =>
        TypedResults.Problem(title: "Conversation not found.", statusCode: StatusCodes.Status404NotFound);
}
