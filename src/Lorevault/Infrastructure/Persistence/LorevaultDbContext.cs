using Microsoft.EntityFrameworkCore;

namespace Lorevault.Infrastructure.Persistence;

internal sealed class LorevaultDbContext(DbContextOptions<LorevaultDbContext> options) : DbContext(options)
{
    public const string Schema = "app";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // The extension is created in `public` by docker/postgres/01-init.sh (superuser);
        // IF NOT EXISTS keeps this a no-op for the non-superuser app role.
        modelBuilder.HasPostgresExtension("vector");
    }
}
