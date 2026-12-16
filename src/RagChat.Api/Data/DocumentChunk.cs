using Pgvector;

namespace RagChat.Api.Data;

/// <summary>One piece of a document together with its embedding vector.</summary>
public sealed class DocumentChunk
{
    /// <summary>Size of the embedding vector. It must match the embedding model.</summary>
    /// <remarks>Changing this value needs a new migration and a re-import of all documents.</remarks>
    public const int VectorSize = 768;

    public long Id { get; init; }

    public Guid DocumentId { get; init; }

    public Document Document { get; init; } = null!;

    public int Index { get; init; }

    public required string Content { get; init; }

    public required Vector Embedding { get; init; }
}
