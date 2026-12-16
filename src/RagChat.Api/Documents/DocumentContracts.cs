using System.ComponentModel.DataAnnotations;

namespace RagChat.Api.Documents;

public sealed class AddDocumentRequest : IValidatableObject
{
    public const int MaxContentLength = 50_000;

    [Required]
    [StringLength(200)]
    public string Title { get; init; } = "";

    [Required]
    [StringLength(MaxContentLength)]
    public string Content { get; init; } = "";

    /// <inheritdoc />
    /// <remarks>PostgreSQL cannot store the NUL character in a text column.</remarks>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Title.Contains('\0', StringComparison.Ordinal))
        {
            yield return new ValidationResult("Title must not contain the NUL character.", [nameof(Title)]);
        }

        if (Content.Contains('\0', StringComparison.Ordinal))
        {
            yield return new ValidationResult("Content must not contain the NUL character.", [nameof(Content)]);
        }
    }
}

public sealed record DocumentResponse(Guid Id, string Title, int ChunkCount, DateTimeOffset CreatedAt);

/// <summary>A chunk that was found for a question. A smaller cosine distance means a closer match.</summary>
public sealed record RetrievedChunk(Guid DocumentId, string Title, int ChunkIndex, string Content, double Distance);
