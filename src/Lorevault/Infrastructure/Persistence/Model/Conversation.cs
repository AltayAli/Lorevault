namespace Lorevault.Infrastructure.Persistence.Model;

/// <summary>A chat thread owned by one Keycloak user (<c>sub</c>). Deleting it deletes its messages.</summary>
internal sealed class Conversation
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>Keycloak <c>sub</c> claim of the owner; every read and delete is filtered by it.</summary>
    public required string OwnerSub { get; init; }

    /// <summary>Derived from the first question (truncated); never sent to the model.</summary>
    public required string Title { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Time of the last stored exchange; drives the conversation list order.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    public List<Message> Messages { get; init; } = [];
}
