using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace RagChat.Api.Documents;

public static class DocumentEndpoints
{
    public const string UploadRateLimitPolicy = "document-upload";

    private const long MaxUploadBytes = 1_000_000;

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/documents").WithTags("Documents");

        group.MapPost("/", AddAsync)
            .WithSummary("Upload a text document.")
            .WithMetadata(new RequestSizeLimitAttribute(MaxUploadBytes))
            .RequireRateLimiting(UploadRateLimitPolicy);
        group.MapGet("/", ListAsync).WithSummary("List documents, the newest first.");
        group.MapGet("/{id:guid}", GetAsync).WithSummary("Get one document.");
        group.MapDelete("/{id:guid}", DeleteAsync).WithSummary("Delete a document and its chunks.");

        return routes;
    }

    private static async Task<Created<DocumentResponse>> AddAsync(
        AddDocumentRequest request,
        DocumentService documents,
        CancellationToken cancellationToken)
    {
        var document = await documents.AddAsync(request, cancellationToken);

        return TypedResults.Created($"/api/documents/{document.Id}", document);
    }

    private static async Task<Ok<IReadOnlyList<DocumentResponse>>> ListAsync(
        DocumentService documents,
        CancellationToken cancellationToken,
        [Range(0, int.MaxValue)] int skip = 0,
        [Range(1, DocumentService.MaxPageSize)] int take = 50)
    {
        return TypedResults.Ok(await documents.ListAsync(skip, take, cancellationToken));
    }

    private static async Task<Results<Ok<DocumentResponse>, NotFound>> GetAsync(
        Guid id,
        DocumentService documents,
        CancellationToken cancellationToken)
    {
        return await documents.GetAsync(id, cancellationToken) is { } document
            ? TypedResults.Ok(document)
            : TypedResults.NotFound();
    }

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(
        Guid id,
        DocumentService documents,
        CancellationToken cancellationToken)
    {
        return await documents.DeleteAsync(id, cancellationToken)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
    }
}
