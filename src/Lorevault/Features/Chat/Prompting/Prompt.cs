using Lorevault.Features.Chat.Retrieval;
using Microsoft.Extensions.AI;

namespace Lorevault.Features.Chat.Prompting;

/// <param name="Messages">Model input: system rules, history, context + question.</param>
/// <param name="UsedChunks">Chunks that fit the context budget; their ids are stored with the answer.</param>
internal sealed record Prompt(IReadOnlyList<ChatMessage> Messages, IReadOnlyList<RetrievedChunk> UsedChunks);
