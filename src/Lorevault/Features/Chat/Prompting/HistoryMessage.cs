using Lorevault.Infrastructure.Persistence.Model;

namespace Lorevault.Features.Chat.Prompting;

/// <summary>A stored prior message of the conversation, oldest first when passed to <see cref="PromptBuilder"/>.</summary>
internal sealed record HistoryMessage(MessageRole Role, string Content);
