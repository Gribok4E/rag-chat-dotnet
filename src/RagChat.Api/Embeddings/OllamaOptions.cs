using System.ComponentModel.DataAnnotations;

namespace RagChat.Api.Embeddings;

public sealed class OllamaOptions : IValidatableObject
{
    public const string SectionName = "Ollama";

    [Required]
    public Uri BaseUrl { get; set; } = new("http://localhost:11434");

    [Required]
    public string Model { get; set; } = "nomic-embed-text";

    /// <summary>Text put before each document chunk. The nomic model needs it.</summary>
    public string DocumentPrefix { get; set; } = "search_document: ";

    /// <summary>Text put before each search query. The nomic model needs it.</summary>
    public string QueryPrefix { get; set; } = "search_query: ";

    [Range(1, 256)]
    public int BatchSize { get; set; } = 8;

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!BaseUrl.IsAbsoluteUri)
        {
            yield return new ValidationResult($"{nameof(BaseUrl)} must be an absolute URL.", [nameof(BaseUrl)]);
        }
    }
}
