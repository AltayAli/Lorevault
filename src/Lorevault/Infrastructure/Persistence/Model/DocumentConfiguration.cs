using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lorevault.Infrastructure.Persistence.Model;

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    /// <summary>S3 object keys are at most 1024 bytes (UTF-8); a character limit would let multi-byte keys exceed it.</summary>
    public const int S3KeyMaxBytes = 1024;
    public const int ErrorMaxLength = 2048;

    public void Configure(EntityTypeBuilder<Document> builder)
    {
        var statuses = string.Join(", ", Enum.GetValues<DocumentStatus>().Select(s => $"'{ToColumn(s)}'"));
        builder.ToTable("documents", table =>
        {
            table.HasCheckConstraint("ck_documents_status", $"status IN ({statuses})");
            table.HasCheckConstraint("ck_documents_size_bytes", "size_bytes >= 0");
            table.HasCheckConstraint("ck_documents_s3_key_length", $"octet_length(s3_key) BETWEEN 1 AND {S3KeyMaxBytes}");
        });

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.S3Key).HasColumnName("s3_key");
        builder.HasIndex(d => d.S3Key).IsUnique();
        builder.Property(d => d.ETag).HasColumnName("etag").HasMaxLength(128);
        builder.Property(d => d.ContentType).HasMaxLength(255);
        builder.Property(d => d.Status)
            .HasMaxLength(16)
            .HasConversion(s => ToColumn(s), s => Enum.Parse<DocumentStatus>(s, ignoreCase: true));
        builder.Property(d => d.LastSequencer).HasMaxLength(64);
        builder.Property(d => d.PendingSequencer).HasMaxLength(64);
        builder.Property(d => d.Error).HasMaxLength(ErrorMaxLength);
        builder.Property(d => d.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(d => d.UpdatedAt).HasDefaultValueSql("now()");
        builder.Property(d => d.Version).IsRowVersion();

        builder.HasMany(d => d.Chunks)
            .WithOne()
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }

#pragma warning disable CA1308 // lower-case is the stored representation, not a comparison
    private static string ToColumn(DocumentStatus status) => status.ToString().ToLowerInvariant();
#pragma warning restore CA1308
}
