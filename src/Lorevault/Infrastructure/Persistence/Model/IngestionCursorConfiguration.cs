using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lorevault.Infrastructure.Persistence.Model;

internal sealed class IngestionCursorConfiguration : IEntityTypeConfiguration<IngestionCursor>
{
    public void Configure(EntityTypeBuilder<IngestionCursor> builder)
    {
        builder.ToTable("ingestion_cursor");
        builder.HasKey(c => c.Name);
        builder.Property(c => c.Name).HasMaxLength(64);
        builder.Property(c => c.LastSortKey).HasMaxLength(256);
    }
}
