namespace Lorevault.Infrastructure.Persistence.Model;

/// <summary>Position of the DynamoDB events poller. One row per events source (bucket).</summary>
internal sealed class IngestionCursor
{
    public required string Name { get; init; }

    /// <summary>Last processed DynamoDB sort key (<c>eventTime#sequencer</c>).</summary>
    public required string LastSortKey { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
