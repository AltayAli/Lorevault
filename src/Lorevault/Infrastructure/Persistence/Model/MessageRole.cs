namespace Lorevault.Infrastructure.Persistence.Model;

/// <summary>Author of a chat message. Stored as lower-case text (<c>messages.role</c>).</summary>
internal enum MessageRole
{
    User,
    Assistant,
}
