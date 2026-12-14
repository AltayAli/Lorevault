using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using Lorevault.Features.Chat.Conversations;
using Lorevault.Features.Chat.Prompting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Chat.Ask;

/// <summary>Everything decided before the stream starts.</summary>
internal sealed record AnswerPlan(
    string OwnerSub,
    ConversationState Conversation,
    string Question,
    Prompt Prompt,
    double? BestScore);

/// <summary>
/// Streams the model answer as SSE events and stores the exchange once the answer is complete.
/// Failures after the first event become an <c>error</c> event (the 200 status is already sent); nothing is stored then.
/// A client disconnect cancels generation and propagates, so nothing is stored either.
/// </summary>
internal sealed class AnswerStreamer(
    IChatClient chatClient,
    PromptBuilder promptBuilder,
    ConversationStore store,
    IOptions<ChatRagOptions> options,
    ILogger<AnswerStreamer> logger)
{
    public async IAsyncEnumerable<SseItem<object>> StreamAsync(
        AnswerPlan plan,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var answerId = Guid.CreateVersion7();
        yield return new SseItem<object>(new AskMetaEvent(plan.Conversation.Id, answerId), AskEvents.Meta);

        var answer = new StringBuilder();
        UsageDetails? usage = null;
        string? errorCode = null;

        // Timeout cancels only generation; it surfaces as an error event (the filter below checks the request token).
        using var generation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        generation.CancelAfter(options.Value.AnswerTimeout);

        await using (var updates = chatClient
            .GetStreamingResponseAsync(plan.Prompt.Messages, promptBuilder.CreateChatOptions(), generation.Token)
            .GetAsyncEnumerator(generation.Token))
        {
            while (true)
            {
                ChatResponseUpdate update;
                try
                {
                    if (!await updates.MoveNextAsync())
                    {
                        break;
                    }

                    update = updates.Current;
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    ChatLog.GenerationFailed(logger, ex, plan.Conversation.Id);
                    errorCode = generation.IsCancellationRequested ? AskErrorCodes.Timeout : AskErrorCodes.GenerationFailed;
                    break;
                }

                usage = MergeUsage(usage, update);
                // Postgres text cannot hold NUL; drop it here so the streamed and the stored answer stay identical.
                var text = update.Text.Replace("\0", string.Empty, StringComparison.Ordinal);
                if (text.Length > 0)
                {
                    answer.Append(text);
                    yield return new SseItem<object>(new AskDeltaEvent(text), AskEvents.Delta);
                }
            }
        }

        errorCode ??= await SaveAsync(plan, answerId, answer.ToString(), cancellationToken);
        if (errorCode is not null)
        {
            yield return new SseItem<object>(new AskErrorEvent(errorCode), AskEvents.Error);
            yield break;
        }

        var elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        ChatLog.Answered(
            logger,
            plan.Conversation.Id,
            plan.Question.Length,
            plan.Prompt.UsedChunks.Count,
            plan.BestScore,
            usage?.InputTokenCount,
            usage?.OutputTokenCount,
            elapsedMs);
        yield return new SseItem<object>(new AskDoneEvent(), AskEvents.Done);
    }

    /// <returns>An error code, or <see langword="null"/> when the exchange was stored.</returns>
    private async Task<string?> SaveAsync(AnswerPlan plan, Guid answerId, string answer, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(answer))
        {
            ChatLog.EmptyAnswer(logger, plan.Conversation.Id);
            return AskErrorCodes.EmptyAnswer;
        }

        var exchange = new Exchange(
            plan.OwnerSub,
            plan.Conversation,
            plan.Question,
            answerId,
            answer,
            [.. plan.Prompt.UsedChunks.Select(c => c.Id)]);

        SaveOutcome outcome;
        try
        {
            outcome = await store.SaveExchangeAsync(exchange, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            ChatLog.SaveFailed(logger, ex, plan.Conversation.Id);
            return AskErrorCodes.SaveFailed;
        }

        switch (outcome)
        {
            case SaveOutcome.Saved:
                return null;
            case SaveOutcome.ConversationGone:
                ChatLog.ConversationGone(logger, plan.Conversation.Id);
                return AskErrorCodes.ConversationGone;
            default:
                ChatLog.SaveConflict(logger, plan.Conversation.Id);
                return AskErrorCodes.Conflict;
        }
    }

    private static UsageDetails? MergeUsage(UsageDetails? current, ChatResponseUpdate update)
    {
        foreach (var content in update.Contents.OfType<UsageContent>())
        {
            current ??= new UsageDetails();
            current.Add(content.Details);
        }

        return current;
    }
}
