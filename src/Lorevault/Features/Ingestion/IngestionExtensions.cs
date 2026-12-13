using Lorevault.Features.Ingestion.Events;
using Lorevault.Features.Ingestion.Jobs;
using Lorevault.Features.Ingestion.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lorevault.Features.Ingestion;

internal static class IngestionExtensions
{
    /// <summary>S3 → DynamoDB → poller → per-object job pipeline. Needs <c>AddLorevaultInfrastructure</c> (AWS, Hangfire, Ollama, DB).</summary>
    public static IServiceCollection AddIngestion(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IngestionOptions>()
            .Bind(configuration.GetSection(IngestionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<UploadOptions>()
            .Bind(configuration.GetSection(UploadOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IS3EventSource, DynamoDbS3EventSource>();
        services.AddSingleton<IObjectStore, S3ObjectStore>();

        // Hangfire activates jobs from a DI scope per execution.
        services.AddScoped<DocumentProcessor>();
        services.AddScoped<DocumentIndexWriter>();
        services.AddScoped<DocumentIngestionJob>();
        services.AddScoped<IngestionPollerJob>();
        services.AddScoped<ReconcileJob>();
        services.AddHostedService<IngestionScheduler>();

        return services;
    }
}
