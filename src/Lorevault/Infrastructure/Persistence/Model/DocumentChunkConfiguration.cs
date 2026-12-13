using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lorevault.Infrastructure.Persistence.Model;

internal sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    // pgvector defaults, stated so tuning is a visible decision. Retrieval sets hnsw.ef_search >= top-k.
    public const int HnswM = 16;
    public const int HnswEfConstruction = 64;

    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("document_chunks", table =>
        {
            table.HasCheckConstraint("ck_document_chunks_ordinal", "ordinal >= 0");
            table.HasCheckConstraint("ck_document_chunks_token_count", "token_count > 0");
        });

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).UseIdentityAlwaysColumn();
        builder.HasIndex(c => new { c.DocumentId, c.Ordinal }).IsUnique();
        builder.Property(c => c.Embedding).HasColumnType($"vector({DocumentChunk.EmbeddingDimensions})");

        // Cosine distance (<=>) for retrieval; bge-m3 vectors are compared by angle.
        builder.HasIndex(c => c.Embedding)
            .HasMethod("hnsw")
            .HasOperators("vector_cosine_ops")
            .HasStorageParameter("m", HnswM)
            .HasStorageParameter("ef_construction", HnswEfConstruction);
    }
}
