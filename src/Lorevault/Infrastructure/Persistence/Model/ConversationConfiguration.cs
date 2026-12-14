using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lorevault.Infrastructure.Persistence.Model;

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public const int OwnerSubMaxLength = 255;
    public const int TitleMaxLength = 200;

    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations", table =>
        {
            table.HasCheckConstraint("ck_conversations_owner_sub", "length(owner_sub) > 0");
            table.HasCheckConstraint("ck_conversations_title", "length(title) > 0");
        });

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.OwnerSub).HasMaxLength(OwnerSubMaxLength);
        builder.Property(c => c.Title).HasMaxLength(TitleMaxLength);
        builder.Property(c => c.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(c => c.UpdatedAt).HasDefaultValueSql("now()");

        // Serves the owner's list, newest first, keyset-paged by (updated_at, id).
        builder.HasIndex(c => new { c.OwnerSub, c.UpdatedAt, c.Id })
            .IsDescending(false, true, true);

        builder.HasMany(c => c.Messages)
            .WithOne()
            .HasForeignKey(m => m.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
