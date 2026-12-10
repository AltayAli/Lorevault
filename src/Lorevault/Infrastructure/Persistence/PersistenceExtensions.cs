using Microsoft.EntityFrameworkCore;

namespace Lorevault.Infrastructure.Persistence;

internal static class PersistenceExtensions
{
    public const string ConnectionStringName = "Lorevault";
    public const string MigrateOnStartupKey = "Database:MigrateOnStartup";

    public static IServiceCollection AddLorevaultPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not configured.");
        }

        services.AddDbContext<LorevaultDbContext>(options => Configure(options, connectionString));

        if (configuration.GetValue(MigrateOnStartupKey, defaultValue: true))
        {
            services.AddHostedService<DatabaseMigrationService>();
        }

        return services;
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql
                .UseVector()
                .MigrationsHistoryTable(LorevaultDbContext.MigrationsHistoryTable, LorevaultDbContext.Schema))
            .UseSnakeCaseNamingConvention();
}
