namespace RagChat.Api.Embeddings;

/// <summary>Says what a text is used for. Some models embed documents and queries in a different way.</summary>
public enum EmbeddingKind
{
    Document,
    Query,
}

/// <summary>Turns texts into embedding vectors.</summary>
public interface IEmbeddingClient
{
    /// <summary>Returns one vector for each text, in the same order.</summary>
    /// <exception cref="EmbeddingException">The embedding service failed or returned an unexpected answer.</exception>
    Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingKind kind,
        CancellationToken cancellationToken);
}

/// <summary>The embedding service failed or returned an unexpected answer.</summary>
public sealed class EmbeddingException(string message, Exception? innerException = null)
    : Exception(message, innerException);
