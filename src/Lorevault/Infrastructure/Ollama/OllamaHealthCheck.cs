using System.Net.Http.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Lorevault.Infrastructure.Ollama;

/// <summary>
/// Healthy when Ollama answers and both configured models are pulled;
/// Unhealthy otherwise (chat and ingestion cannot work without them).
/// </summary>
internal sealed class OllamaHealthCheck(IHttpClientFactory httpClientFactory, IOptions<OllamaOptions> options) : IHealthCheck
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        TagsResponse? tags;
        try
        {
            var client = httpClientFactory.CreateClient(OllamaExtensions.HttpClientName);
            tags = await client.GetFromJsonAsync<TagsResponse>(new Uri("api/tags", UriKind.Relative), timeout.Token);
        }
        catch (Exception ex) when (
            (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            && !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Ollama is not reachable.", ex);
        }

        var installed = tags?.Models?.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var missing = new[] { options.Value.ChatModel, options.Value.EmbeddingModel }
            .Where(model => !IsInstalled(model, installed))
            .ToArray();

        return missing.Length == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"Ollama model(s) not pulled: {string.Join(", ", missing)}.");
    }

    /// <summary>Ollama lists untagged pulls as <c>name:latest</c>.</summary>
    internal static bool IsInstalled(string model, IReadOnlySet<string> installed) =>
        installed.Contains(model) || (!model.Contains(':', StringComparison.Ordinal) && installed.Contains($"{model}:latest"));

    private sealed record TagsResponse(IReadOnlyList<ModelEntry>? Models);

    private sealed record ModelEntry(string Name);
}
