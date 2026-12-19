using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Polly;
using RagChat.Api.Data;

namespace RagChat.Api.Embeddings;

/// <summary>Embedding client for the <c>POST /api/embed</c> endpoint of Ollama.</summary>
internal sealed class OllamaEmbeddingClient(HttpClient httpClient, IOptions<OllamaOptions> options)
    : IEmbeddingClient
{
    private readonly OllamaOptions _options = options.Value;

    /// <inheritdoc />
    /// <remarks>The texts are sent in batches of <see cref="OllamaOptions.BatchSize"/>.</remarks>
    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingKind kind,
        CancellationToken cancellationToken)
    {
        var prefix = kind == EmbeddingKind.Query ? _options.QueryPrefix : _options.DocumentPrefix;
        var vectors = new List<float[]>(texts.Count);

        foreach (var batch in texts.Chunk(_options.BatchSize))
        {
            var input = batch.Select(text => prefix + text).ToArray();
            vectors.AddRange(await EmbedBatchAsync(input, cancellationToken));
        }

        return vectors;
    }

    private async Task<float[][]> EmbedBatchAsync(string[] input, CancellationToken cancellationToken)
    {
        EmbedResponse? body;
        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                "api/embed",
                new EmbedRequest(_options.Model, input),
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new EmbeddingException(
                    $"Ollama returned {(int)response.StatusCode} for model '{_options.Model}': {error}");
            }

            body = await response.Content.ReadFromJsonAsync<EmbedResponse>(cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new EmbeddingException($"Ollama is not reachable at {httpClient.BaseAddress}.", exception);
        }
        catch (ExecutionRejectedException exception)
        {
            throw new EmbeddingException("Ollama is not available right now.", exception);
        }
        catch (JsonException exception)
        {
            throw new EmbeddingException("Ollama returned a response that is not valid JSON.", exception);
        }

        var embeddings = body?.Embeddings;
        if (embeddings is null || embeddings.Length != input.Length)
        {
            throw new EmbeddingException(
                $"Ollama returned {embeddings?.Length ?? 0} vectors for {input.Length} texts.");
        }

        if (embeddings.Any(vector => vector is null || vector.Length != DocumentChunk.VectorSize))
        {
            throw new EmbeddingException(
                $"Model '{_options.Model}' does not return vectors of size {DocumentChunk.VectorSize}.");
        }

        return embeddings;
    }

    private sealed record EmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] string[] Input);

    private sealed record EmbedResponse(
        [property: JsonPropertyName("embeddings")] float[][]? Embeddings);
}
