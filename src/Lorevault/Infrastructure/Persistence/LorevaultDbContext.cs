using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.EntityFrameworkCore;

namespace Lorevault.Infrastructure.Persistence;

internal sealed class LorevaultDbContext(DbContextOptions<LorevaultDbContext> options) : DbContext(options)
{
    public const string Schema = "app";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();

    public DbSet<IngestionCursor> IngestionCursors => Set<IngestionCursor>();

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // The extension is created in `public` by docker/postgres/01-init.sh (superuser);
        // IF NOT EXISTS keeps this a no-op for the non-superuser app role.
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(LorevaultDbContext).Assembly);
    }
}
