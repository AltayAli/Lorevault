using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lorevault.Infrastructure.Persistence.Model;

internal sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        var roles = string.Join(", ", Enum.GetValues<MessageRole>().Select(r => $"'{ToColumn(r)}'"));
        builder.ToTable("messages", table =>
        {
            table.HasCheckConstraint("ck_messages_role", $"role IN ({roles})");
            table.HasCheckConstraint("ck_messages_ordinal", "ordinal >= 0");
            table.HasCheckConstraint("ck_messages_content", "length(content) > 0");
        });

        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Role)
            .HasMaxLength(16)
            .HasConversion(r => ToColumn(r), r => Enum.Parse<MessageRole>(r, ignoreCase: true));
        builder.Property(m => m.RetrievedChunkIds).HasDefaultValueSql("'{}'::bigint[]");
        builder.Property(m => m.CreatedAt).HasDefaultValueSql("now()");

        // History reads (conversation, ordinal); unique = one writer per position.
        builder.HasIndex(m => new { m.ConversationId, m.Ordinal }).IsUnique();
    }

#pragma warning disable CA1308 // lower-case is the stored representation, not a comparison
    private static string ToColumn(MessageRole role) => role.ToString().ToLowerInvariant();
#pragma warning restore CA1308
}
