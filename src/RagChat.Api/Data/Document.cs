namespace RagChat.Api.Data;

/// <summary>A text document that was uploaded for retrieval.</summary>
public sealed class Document
{
    public Guid Id { get; init; }

    public required string Title { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public List<DocumentChunk> Chunks { get; init; } = [];
}
