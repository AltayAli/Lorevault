namespace Lorevault.Features.Chat.Ask;

/// <summary>Body of <c>POST /api/chat/ask</c>. Without a conversation id a new conversation is started.</summary>
internal sealed record AskRequest(Guid? ConversationId, string? Question);

/// <summary>SSE event names of the answer stream.</summary>
internal static class AskEvents
{
    /// <summary>First event: where the answer will be stored.</summary>
    public const string Meta = "meta";

    /// <summary>Next piece of answer text.</summary>
    public const string Delta = "delta";

    /// <summary>Answer complete and stored.</summary>
    public const string Done = "done";

    /// <summary>Generation or storage failed after the stream started; nothing was stored.</summary>
    public const string Error = "error";
}

internal sealed record AskMetaEvent(Guid ConversationId, Guid MessageId);

internal sealed record AskDeltaEvent(string Text);

internal sealed record AskDoneEvent;

internal sealed record AskErrorEvent(string Code);

/// <summary>Machine-readable codes of the <c>error</c> event (the UI maps them to localized text).</summary>
internal static class AskErrorCodes
{
    public const string GenerationFailed = "generation_failed";
    public const string Timeout = "answer_timeout";
    public const string EmptyAnswer = "empty_answer";
    public const string ConversationGone = "conversation_not_found";
    public const string Conflict = "conversation_busy";
    public const string SaveFailed = "save_failed";
}
