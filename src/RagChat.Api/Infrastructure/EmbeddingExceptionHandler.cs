using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using RagChat.Api.Embeddings;

namespace RagChat.Api.Infrastructure;

/// <summary>Turns an <see cref="EmbeddingException"/> into a 503 problem response.</summary>
internal sealed class EmbeddingExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<EmbeddingExceptionHandler> logger) : IExceptionHandler
{
    /// <inheritdoc />
    /// <remarks>The exception message goes to the log only. It can hold internal addresses.</remarks>
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not EmbeddingException)
        {
            return false;
        }

        logger.LogError(exception, "The embedding service failed.");
        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "The embedding service is not available.",
                Detail = "Try again in a moment.",
            },
        });
    }
}
