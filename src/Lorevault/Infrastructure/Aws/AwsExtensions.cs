using Amazon;
using Amazon.DynamoDBv2;
using Amazon.S3;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Lorevault.Infrastructure.Aws;

internal static class AwsExtensions
{
    /// <summary>
    /// Registers S3 and DynamoDB clients (singletons, thread-safe) for the configured region.
    /// Clients are created lazily, so the API starts without AWS credentials; the ready check reports them.
    /// </summary>
    public static IServiceCollection AddLorevaultAws(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AwsOptions>()
            .Bind(configuration.GetSection(AwsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IAmazonS3>(sp => new AmazonS3Client(
            new EnvironmentAwsCredentials(),
            new AmazonS3Config { RegionEndpoint = GetRegion(sp) }));

        services.AddSingleton<IAmazonDynamoDB>(sp => new AmazonDynamoDBClient(
            new EnvironmentAwsCredentials(),
            new AmazonDynamoDBConfig { RegionEndpoint = GetRegion(sp) }));

        // Singleton so its result cache spans probes (see S3HealthCheck).
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<S3HealthCheck>();

        return services;
    }

    private static RegionEndpoint GetRegion(IServiceProvider sp) =>
        RegionEndpoint.GetBySystemName(sp.GetRequiredService<IOptions<AwsOptions>>().Value.Region);
}
