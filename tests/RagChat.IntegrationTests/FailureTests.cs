using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RagChat.Api.Embeddings;

namespace RagChat.IntegrationTests;

/// <summary>Each test starts its own host, so a broken dependency does not disturb the other tests.</summary>
public sealed class FailureTests(RagChatApp app)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upload_returns_503_without_internal_details_when_the_embedding_service_is_down()
    {
        using var client = CreateClientWithEmbeddingDown();

        var response = await client.PostAsJsonAsync(
            "/api/documents",
            new { title = "Down", content = "Some content." },
            Cancellation);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Cancellation);
        Assert.Equal("The embedding service is not available.", problem!.Title);
        Assert.DoesNotContain("Ollama", problem.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Chat_returns_503_before_the_stream_starts_when_the_embedding_service_is_down()
    {
        using var client = CreateClientWithEmbeddingDown();

        var response = await client.PostAsJsonAsync("/api/chat", new { question = "Anything?" }, Cancellation);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Chat_returns_429_after_the_limit_for_one_minute()
    {
        using var limitedApp = app.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimit:ChatRequestsPerMinute", "2"));
        using var client = limitedApp.CreateClient();

        var statusCodes = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/chat",
                new { question = "Zxqvotron flibbertigibbet?" },
                Cancellation);
            statusCodes.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statusCodes);
    }

    [Theory]
    [InlineData("RateLimit:ChatRequestsPerMinute", "0")]
    [InlineData("Rag:ChunkOverlap", "900")]
    [InlineData("Anthropic:Model", "")]
    [InlineData("Ollama:BaseUrl", "not-a-url")]
    public void Start_fails_when_a_setting_is_invalid(string key, string value)
    {
        using var brokenApp = app.WithWebHostBuilder(builder => builder.UseSetting(key, value));

        var exception = Record.Exception(() => brokenApp.CreateClient());

        Assert.NotNull(exception);
    }

    private HttpClient CreateClientWithEmbeddingDown()
    {
        return app
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmbeddingClient>();
                services.AddSingleton<IEmbeddingClient>(new FakeEmbeddingClient { IsDown = true });
            }))
            .CreateClient();
    }
}
