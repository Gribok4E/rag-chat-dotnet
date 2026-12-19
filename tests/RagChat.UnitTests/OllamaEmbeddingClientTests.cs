using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RagChat.Api.Data;
using RagChat.Api.Embeddings;

namespace RagChat.UnitTests;

public sealed class OllamaEmbeddingClientTests
{
    [Fact]
    public async Task Embed_sends_the_model_and_the_document_prefix()
    {
        var handler = new StubHandler(request => VectorsFor(request, DocumentChunk.VectorSize));
        var client = CreateClient(handler);

        var vectors = await client.EmbedAsync(["first", "second"], EmbeddingKind.Document, TestContext.Current.CancellationToken);

        Assert.Equal(2, vectors.Count);
        var body = Assert.Single(handler.Bodies);
        Assert.Equal("nomic-embed-text", body.GetProperty("model").GetString());
        Assert.Equal(
            ["search_document: first", "search_document: second"],
            body.GetProperty("input").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("http://ollama.test/api/embed", handler.Urls[0]);
    }

    [Fact]
    public async Task Embed_uses_the_query_prefix_for_a_question()
    {
        var handler = new StubHandler(request => VectorsFor(request, DocumentChunk.VectorSize));
        var client = CreateClient(handler);

        await client.EmbedAsync(["question"], EmbeddingKind.Query, TestContext.Current.CancellationToken);

        Assert.Equal("search_query: question", handler.Bodies[0].GetProperty("input")[0].GetString());
    }

    [Fact]
    public async Task Embed_splits_many_texts_into_batches_and_keeps_the_order()
    {
        var handler = new StubHandler(request => VectorsFor(request, DocumentChunk.VectorSize));
        var client = CreateClient(handler, batchSize: 2);

        var vectors = await client.EmbedAsync(["a", "b", "c", "d", "e"], EmbeddingKind.Document, TestContext.Current.CancellationToken);

        Assert.Equal(3, handler.Bodies.Count);
        Assert.Equal([0f, 1f, 0f, 1f, 0f], vectors.Select(vector => vector[0]));
    }

    [Fact]
    public async Task Embed_fails_when_ollama_returns_an_error_status()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"error\":\"model not found\"}"),
        });
        var client = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<EmbeddingException>(
            () => client.EmbedAsync(["text"], EmbeddingKind.Document, TestContext.Current.CancellationToken));

        Assert.Contains("404", exception.Message, StringComparison.Ordinal);
        Assert.Contains("model not found", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Embed_fails_when_the_vector_size_is_wrong()
    {
        var handler = new StubHandler(request => VectorsFor(request, size: 3));
        var client = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<EmbeddingException>(
            () => client.EmbedAsync(["text"], EmbeddingKind.Document, TestContext.Current.CancellationToken));

        Assert.Contains("768", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Embed_fails_when_a_vector_is_null()
    {
        var handler = new StubHandler(_ => Json("""{"embeddings":[null]}"""));
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<EmbeddingException>(
            () => client.EmbedAsync(["text"], EmbeddingKind.Document, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Embed_fails_when_the_vector_count_is_wrong()
    {
        var handler = new StubHandler(_ => Json("{\"embeddings\":[]}"));
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<EmbeddingException>(
            () => client.EmbedAsync(["text"], EmbeddingKind.Document, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Embed_fails_when_ollama_is_not_reachable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("Connection refused"));
        var client = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<EmbeddingException>(
            () => client.EmbedAsync(["text"], EmbeddingKind.Document, TestContext.Current.CancellationToken));

        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    private static OllamaEmbeddingClient CreateClient(StubHandler handler, int batchSize = 8)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://ollama.test") };

        return new OllamaEmbeddingClient(httpClient, Options.Create(new OllamaOptions { BatchSize = batchSize }));
    }

    private static HttpResponseMessage VectorsFor(JsonElement request, int size)
    {
        var count = request.GetProperty("input").GetArrayLength();
        var vectors = Enumerable.Range(0, count)
            .Select(index => Enumerable.Repeat((float)index, size).ToArray());

        return Json(JsonSerializer.Serialize(new { embeddings = vectors }));
    }

    private static HttpResponseMessage Json(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class StubHandler(Func<JsonElement, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<JsonElement> Bodies { get; } = [];

        public List<string> Urls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Bodies.Add(body);
            Urls.Add(request.RequestUri!.ToString());

            return respond(body);
        }
    }
}
