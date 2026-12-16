using Microsoft.EntityFrameworkCore;

namespace RagChat.Api.Data;

public sealed class RagDbContext(DbContextOptions<RagDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentChunk> Chunks => Set<DocumentChunk>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<Document>(entity =>
        {
            entity.ToTable("documents");
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(d => d.Title).HasColumnName("title").HasMaxLength(200);
            entity.Property(d => d.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(d => d.CreatedAt);
        });

        modelBuilder.Entity<DocumentChunk>(entity =>
        {
            entity.ToTable("document_chunks");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).HasColumnName("id");
            entity.Property(c => c.DocumentId).HasColumnName("document_id");
            entity.Property(c => c.Index).HasColumnName("chunk_index");
            entity.Property(c => c.Content).HasColumnName("content");
            entity.Property(c => c.Embedding)
                .HasColumnName("embedding")
                .HasColumnType($"vector({DocumentChunk.VectorSize})");

            entity.HasOne(c => c.Document)
                .WithMany(d => d.Chunks)
                .HasForeignKey(c => c.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(c => new { c.DocumentId, c.Index }).IsUnique();
            entity.HasIndex(c => c.Embedding)
                .HasMethod("hnsw")
                .HasOperators("vector_cosine_ops");
        });
    }
}
