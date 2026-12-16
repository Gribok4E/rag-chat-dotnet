using System.ComponentModel.DataAnnotations;

namespace RagChat.Api.Documents;

public sealed class RagOptions : IValidatableObject
{
    public const string SectionName = "Rag";

    /// <summary>Largest size of one chunk, in characters.</summary>
    [Range(200, 8000)]
    public int ChunkSize { get; set; } = 1000;

    /// <summary>How many characters two neighbour chunks share.</summary>
    [Range(0, 2000)]
    public int ChunkOverlap { get; set; } = 150;

    /// <summary>How many chunks are sent to the model for one question.</summary>
    [Range(1, 20)]
    public int TopK { get; set; } = 5;

    /// <summary>Chunks with a larger cosine distance to the question are ignored.</summary>
    [Range(0.0, 2.0)]
    public double MaxDistance { get; set; } = 0.4;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ChunkOverlap * 2 > ChunkSize)
        {
            yield return new ValidationResult(
                $"{nameof(ChunkOverlap)} must be at most half of {nameof(ChunkSize)}.",
                [nameof(ChunkOverlap)]);
        }
    }
}
