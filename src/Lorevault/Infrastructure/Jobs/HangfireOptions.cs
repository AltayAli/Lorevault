using System.ComponentModel.DataAnnotations;

namespace Lorevault.Infrastructure.Jobs;

internal sealed class HangfireOptions
{
    public const string SectionName = "Hangfire";

    /// <summary>
    /// Parallel jobs on this server. Kept low: ingestion jobs embed through the single local
    /// Ollama GPU, so more workers only queue up inside Ollama.
    /// </summary>
    [Range(1, 16)]
    public int WorkerCount { get; init; } = 2;

    /// <summary>How often idle workers poll the Postgres queue for new jobs.</summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:05:00")]
    public TimeSpan QueuePollInterval { get; init; } = TimeSpan.FromSeconds(15);
}
