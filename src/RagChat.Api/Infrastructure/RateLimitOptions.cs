using System.ComponentModel.DataAnnotations;

namespace RagChat.Api.Infrastructure;

/// <summary>Request limits for one client address in one minute.</summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimit";

    [Range(1, 10_000)]
    public int ChatRequestsPerMinute { get; set; } = 20;

    [Range(1, 10_000)]
    public int DocumentUploadsPerMinute { get; set; } = 30;
}
