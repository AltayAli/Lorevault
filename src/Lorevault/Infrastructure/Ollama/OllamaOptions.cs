using System.ComponentModel.DataAnnotations;

namespace Lorevault.Infrastructure.Ollama;

internal sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    [Required]
    public Uri BaseUrl { get; init; } = null!;

    [Required(AllowEmptyStrings = false)]
    public string ChatModel { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string EmbeddingModel { get; init; } = string.Empty;

    /// <summary>Covers cold model loads into VRAM; streaming reads are not bounded by it.</summary>
    [Range(typeof(TimeSpan), "00:00:05", "00:30:00")]
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(5);
}
