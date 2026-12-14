using System.Security.Claims;
using Lorevault.Features.Chat.Conversations;
using Lorevault.Features.Chat.Prompting;
using Lorevault.Features.Chat.Retrieval;
using Lorevault.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Chat.Ask;

internal static class AskEndpoint
{
    public static RouteGroupBuilder MapAskEndpoint(this RouteGroupBuilder chat)
    {
        chat.MapPost("/ask", HandleAsync)
            .WithName("AskQuestion")
            .RequireRateLimiting(ChatRateLimiting.AskPolicy)
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");
        return chat;
    }

    /// <summary>
    /// Everything that can be rejected is checked before the stream starts, so those failures are normal problem
    /// responses (400 / 404 / 500); after that the answer streams as SSE.
    /// </summary>
    internal static async Task<Results<ServerSentEventsResult<object>, ValidationProblem, ProblemHttpResult>> HandleAsync(
        AskRequest request,
        ClaimsPrincipal user,
        ConversationStore store,
        ChunkRetriever retriever,
        PromptBuilder promptBuilder,
        AnswerStreamer streamer,
        IOptions<ChatRagOptions> options,
        CancellationToken cancellationToken)
    {
        if (ChatUser.OwnerSub(user) is not { } ownerSub)
        {
            return ChatUser.MissingSub();
        }

        var settings = options.Value;
        var question = request.Question?.Trim();
        if (Validate(question, settings) is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var conversation = request.ConversationId is { } conversationId
            ? await store.LoadAsync(ownerSub, conversationId, settings.HistoryMaxMessages, cancellationToken)
            : ConversationState.New();
        if (conversation is null)
        {
            // Same answer for "missing" and "someone else's": no existence leak.
            return TypedResults.Problem(title: "Conversation not found.", statusCode: StatusCodes.Status404NotFound);
        }

        // Phase 5 seam: guardrail checks run here, before retrieval; a rejected question never reaches the store.

        var retrieval = await retriever.RetrieveAsync(RetrievalText(conversation, question!), cancellationToken);
        var prompt = promptBuilder.Build(question!, conversation.History, retrieval.Chunks);
        var plan = new AnswerPlan(ownerSub, conversation, question!, prompt, retrieval.BestScore);

        return TypedResults.ServerSentEvents(streamer.StreamAsync(plan, cancellationToken));
    }

    private static Dictionary<string, string[]>? Validate(string? question, ChatRagOptions settings)
    {
        if (string.IsNullOrEmpty(question))
        {
            return new() { ["question"] = ["Question is required."] };
        }

        if (question.Contains('\0', StringComparison.Ordinal))
        {
            // Postgres text cannot store NUL: reject before spending a generation on a question that cannot be saved.
            return new() { ["question"] = ["Question must not contain NUL characters."] };
        }

        if (question.Length > settings.MaxQuestionChars)
        {
            return new() { ["question"] = [$"Question must be at most {settings.MaxQuestionChars} characters."] };
        }

        return null;
    }

    /// <summary>
    /// A follow-up ("and its price?") alone rarely matches the right chunks; embedding it together with the previous
    /// question keeps the topic. The prompt still contains only the new question.
    /// </summary>
    internal static string RetrievalText(ConversationState conversation, string question) =>
        conversation.PreviousQuestion is { } previous ? $"{previous}\n{question}" : question;
}
