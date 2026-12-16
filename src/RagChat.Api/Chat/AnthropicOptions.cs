using System.ComponentModel.DataAnnotations;

namespace RagChat.Api.Chat;

public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    /// <summary>API key. When it is empty, the <c>ANTHROPIC_API_KEY</c> environment variable is used.</summary>
    [Required(ErrorMessage = "Set Anthropic:ApiKey or the ANTHROPIC_API_KEY environment variable.")]
    public string ApiKey { get; set; } = "";

    [Required]
    public string Model { get; set; } = "claude-opus-5-5";

    [Range(256, 64000)]
    public int MaxTokens { get; set; } = 4096;
}
