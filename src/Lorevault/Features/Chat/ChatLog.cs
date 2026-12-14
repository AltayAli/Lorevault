namespace Lorevault.Features.Chat;

internal static partial class ChatLog
{
    [LoggerMessage(EventId = 4001, Level = LogLevel.Debug, Message = "Retrieved {CandidateCount} chunks, {AcceptedCount} at or above {MinScore}, best score {BestScore}")]
    public static partial void Retrieved(ILogger logger, int candidateCount, int acceptedCount, double minScore, double? bestScore);

    // Question text is never logged at Information level or above (user content); only its length.
    [LoggerMessage(EventId = 4002, Level = LogLevel.Information, Message = "Answered question of {QuestionLength} chars in conversation {ConversationId}: {ChunkCount} chunks, best score {BestScore}, {InputTokens} input / {OutputTokens} output tokens, {ElapsedMs} ms")]
    public static partial void Answered(ILogger logger, Guid conversationId, int questionLength, int chunkCount, double? bestScore, long? inputTokens, long? outputTokens, long elapsedMs);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Error, Message = "Answer generation failed in conversation {ConversationId}; nothing stored")]
    public static partial void GenerationFailed(ILogger logger, Exception exception, Guid conversationId);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Warning, Message = "Model returned an empty answer in conversation {ConversationId}; nothing stored")]
    public static partial void EmptyAnswer(ILogger logger, Guid conversationId);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Warning, Message = "Conversation {ConversationId} was deleted while the answer was generated; nothing stored")]
    public static partial void ConversationGone(ILogger logger, Guid conversationId);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Warning, Message = "Another request appended to conversation {ConversationId} first; answer not stored")]
    public static partial void SaveConflict(ILogger logger, Guid conversationId);

    [LoggerMessage(EventId = 4007, Level = LogLevel.Error, Message = "Storing the answer in conversation {ConversationId} failed")]
    public static partial void SaveFailed(ILogger logger, Exception exception, Guid conversationId);

    [LoggerMessage(EventId = 4008, Level = LogLevel.Information, Message = "Conversation {ConversationId} deleted by its owner")]
    public static partial void ConversationDeleted(ILogger logger, Guid conversationId);

    [LoggerMessage(EventId = 4009, Level = LogLevel.Warning, Message = "Question rate limit reached for {OwnerSub}; retry after {RetryAfterSeconds} s")]
    public static partial void QuestionRateLimited(ILogger logger, string ownerSub, int retryAfterSeconds);
}
