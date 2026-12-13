using Hangfire;
using Hangfire.PostgreSql;
using Lorevault.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace Lorevault.Infrastructure.Jobs;

internal static class HangfireExtensions
{
    /// <summary>Owned by the app database role (docker/postgres/01-init.sh).</summary>
    public const string Schema = "hangfire";

    /// <summary>
    /// Hangfire client + server on PostgreSQL storage (schema <see cref="Schema"/>, same database as the app).
    /// Hangfire creates/updates its own tables on first use; they are not part of the EF migrations.
    /// </summary>
    public static IServiceCollection AddLorevaultHangfire(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HangfireOptions>()
            .Bind(configuration.GetSection(HangfireOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var connectionString = configuration.GetConnectionString(PersistenceExtensions.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string 'ConnectionStrings:{PersistenceExtensions.ConnectionStringName}' is not configured.");
        }

        services.AddHangfire((provider, config) =>
        {
            var options = provider.GetRequiredService<IOptions<HangfireOptions>>().Value;
            config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UsePostgreSqlStorage(
                    bootstrapper => bootstrapper.UseNpgsqlConnection(connectionString),
                    new PostgreSqlStorageOptions
                    {
                        SchemaName = Schema,
                        PrepareSchemaIfNecessary = true,
                        QueuePollInterval = options.QueuePollInterval,
                    });

            // Filters are process-global (GlobalJobFilters); register once even if several hosts start.
            if (!GlobalJobFilters.Filters.Any(filter => filter.Instance is JobCorrelationFilter))
            {
                config.UseFilter(new JobCorrelationFilter());
            }
        });

        services.AddHangfireServer((provider, server) =>
            server.WorkerCount = provider.GetRequiredService<IOptions<HangfireOptions>>().Value.WorkerCount);

        return services;
    }
}
