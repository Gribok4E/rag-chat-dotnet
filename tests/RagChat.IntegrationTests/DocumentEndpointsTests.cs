using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RagChat.Api.Data;
using RagChat.Api.Documents;

namespace RagChat.IntegrationTests;

public sealed class DocumentEndpointsTests(RagChatApp app)
{
    private readonly HttpClient _client = app.CreateClient();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Post_stores_the_document_as_embedded_chunks()
    {
        var content = string.Join(' ', Enumerable.Range(1, 600).Select(number => $"token{number}"));

        var response = await _client.PostAsJsonAsync(
            "/api/documents",
            new { title = "  Long document  ", content },
            Cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var document = await response.Content.ReadFromJsonAsync<DocumentResponse>(Cancellation);
        Assert.NotNull(document);
        Assert.Equal("Long document", document.Title);
        Assert.True(document.ChunkCount > 1);
        Assert.Equal($"/api/documents/{document.Id}", response.Headers.Location?.ToString());

        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        var chunks = await dbContext.Chunks
            .Where(chunk => chunk.DocumentId == document.Id)
            .OrderBy(chunk => chunk.Index)
            .ToListAsync(Cancellation);

        Assert.Equal(document.ChunkCount, chunks.Count);
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(chunk => chunk.Index));
        Assert.All(chunks, chunk => Assert.Equal(DocumentChunk.VectorSize, chunk.Embedding.ToArray().Length));
    }

    [Fact]
    public async Task Get_lists_the_newest_document_first_and_respects_take()
    {
        var first = await AddAsync("List test one");
        var second = await AddAsync("List test two");

        var all = await _client.GetFromJsonAsync<List<DocumentResponse>>("/api/documents?take=200", Cancellation);
        var page = await _client.GetFromJsonAsync<List<DocumentResponse>>("/api/documents?take=1", Cancellation);

        Assert.NotNull(all);
        Assert.True(all.FindIndex(d => d.Id == second.Id) < all.FindIndex(d => d.Id == first.Id));
        Assert.Single(page!);
    }

    [Fact]
    public async Task Delete_removes_the_document_and_its_chunks()
    {
        var document = await AddAsync("Delete test");

        var deleted = await _client.DeleteAsync($"/api/documents/{document.Id}", Cancellation);
        var deletedAgain = await _client.DeleteAsync($"/api/documents/{document.Id}", Cancellation);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);

        await using var scope = app.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        Assert.False(await dbContext.Chunks.AnyAsync(chunk => chunk.DocumentId == document.Id, Cancellation));
    }

    [Theory]
    [InlineData("", "Some content.", "Title")]
    [InlineData("Title", "", "Content")]
    [InlineData("Title", "   ", "Content")]
    public async Task Post_rejects_missing_fields(string title, string content, string invalidField)
    {
        var response = await _client.PostAsJsonAsync("/api/documents", new { title, content }, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Cancellation);
        Assert.Contains(invalidField, problem!.Errors.Keys);
    }

    [Fact]
    public async Task Post_rejects_a_title_that_is_too_long()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/documents",
            new { title = new string('t', 201), content = "Some content." },
            Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/documents?take=0")]
    [InlineData("/api/documents?take=201")]
    [InlineData("/api/documents?skip=-1")]
    public async Task Get_rejects_a_page_out_of_range(string url)
    {
        var response = await _client.GetAsync(url, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_by_id_returns_the_document_at_the_location_of_the_upload()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/documents",
            new { title = "Get test", content = "Some content." },
            Cancellation);
        var created = await response.Content.ReadFromJsonAsync<DocumentResponse>(Cancellation);

        var loaded = await _client.GetFromJsonAsync<DocumentResponse>(response.Headers.Location, Cancellation);
        var missing = await _client.GetAsync($"/api/documents/{Guid.NewGuid()}", Cancellation);

        Assert.Equal(created, loaded);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Post_rejects_a_content_that_is_too_long()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/documents",
            new { title = "Too long", content = new string('x', AddDocumentRequest.MaxContentLength + 1) },
            Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_rejects_a_text_with_a_nul_character()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/documents",
            new { title = "Nul", content = "Before\0after." },
            Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_answer()
    {
        var live = await _client.GetAsync("/health/live", Cancellation);
        var ready = await _client.GetAsync("/health/ready", Cancellation);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Contains(ready.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable });
    }

    private async Task<DocumentResponse> AddAsync(string title)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/documents",
            new { title, content = $"Content of {title}." },
            Cancellation);
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<DocumentResponse>(Cancellation))!;
    }
}
