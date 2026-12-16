using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using RagChat.Api.Data;
using RagChat.Api.Embeddings;

namespace RagChat.Api.Documents;

/// <summary>Stores documents as embedded chunks and finds the chunks that match a question.</summary>
public sealed class DocumentService(
    RagDbContext dbContext,
    IEmbeddingClient embeddingClient,
    TextChunker chunker,
    IOptions<RagOptions> options,
    TimeProvider timeProvider)
{
    public const int MaxPageSize = 200;

    private readonly RagOptions _options = options.Value;

    /// <summary>Splits the content into chunks, embeds them and saves all in one transaction.</summary>
    /// <remarks>The creation time is cut to microseconds, the precision PostgreSQL keeps.</remarks>
    public async Task<DocumentResponse> AddAsync(AddDocumentRequest request, CancellationToken cancellationToken)
    {
        var chunks = chunker.Split(request.Content);
        var vectors = await embeddingClient.EmbedAsync(chunks, EmbeddingKind.Document, cancellationToken);

        var document = new Document
        {
            Id = Guid.CreateVersion7(),
            Title = request.Title.Trim(),
            CreatedAt = TruncateToMicroseconds(timeProvider.GetUtcNow()),
        };

        for (var index = 0; index < chunks.Count; index++)
        {
            document.Chunks.Add(new DocumentChunk
            {
                Index = index,
                Content = chunks[index],
                Embedding = new Vector(vectors[index]),
            });
        }

        dbContext.Documents.Add(document);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new DocumentResponse(document.Id, document.Title, document.Chunks.Count, document.CreatedAt);
    }

    /// <summary>Returns one document, or null when it does not exist.</summary>
    public async Task<DocumentResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        return await dbContext.Documents
            .AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new DocumentResponse(d.Id, d.Title, d.Chunks.Count, d.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Returns documents from the newest to the oldest.</summary>
    public async Task<IReadOnlyList<DocumentResponse>> ListAsync(int skip, int take, CancellationToken cancellationToken)
    {
        return await dbContext.Documents
            .AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .ThenByDescending(d => d.Id)
            .Skip(skip)
            .Take(take)
            .Select(d => new DocumentResponse(d.Id, d.Title, d.Chunks.Count, d.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Deletes a document with its chunks. Returns false when the document does not exist.</summary>
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await dbContext.Documents
            .Where(d => d.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted > 0;
    }

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value)
    {
        return value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    /// <summary>Returns the closest chunks for the question, the best match first.</summary>
    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(string question, CancellationToken cancellationToken)
    {
        var vectors = await embeddingClient.EmbedAsync([question], EmbeddingKind.Query, cancellationToken);
        var queryVector = new Vector(vectors[0]);

        return await dbContext.Chunks
            .AsNoTracking()
            .Select(c => new
            {
                c.DocumentId,
                c.Document.Title,
                c.Index,
                c.Content,
                Distance = c.Embedding.CosineDistance(queryVector),
            })
            .Where(c => c.Distance <= _options.MaxDistance)
            .OrderBy(c => c.Distance)
            .Take(_options.TopK)
            .Select(c => new RetrievedChunk(c.DocumentId, c.Title, c.Index, c.Content, c.Distance))
            .ToListAsync(cancellationToken);
    }
}
