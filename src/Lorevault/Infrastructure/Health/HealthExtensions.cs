using Lorevault.Infrastructure.Aws;
using Lorevault.Infrastructure.Ollama;
using Lorevault.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace Lorevault.Infrastructure.Health;

internal static class HealthExtensions
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";
    private const string ReadyTag = "ready";

    public static IServiceCollection AddLorevaultHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddDbContextCheck<LorevaultDbContext>("postgres", tags: [ReadyTag])
            .AddCheck<OllamaHealthCheck>("ollama", tags: [ReadyTag])
            .AddCheck<S3HealthCheck>("s3", tags: [ReadyTag]);
        return services;
    }

    /// <summary>
    /// live: process is up (no dependency checks). ready: Postgres + Ollama + S3 usable.
    /// Both anonymous; responses carry only status text, no exception details.
    /// </summary>
    public static IEndpointRouteBuilder MapLorevaultHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous();
        endpoints.MapHealthChecks(ReadyPath, new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) })
            .AllowAnonymous();
        return endpoints;
    }
}
