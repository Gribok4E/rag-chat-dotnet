using System.ComponentModel.DataAnnotations;

namespace RagChat.Api.Chat;

public enum ChatRole
{
    User,
    Assistant,
}

public sealed class ChatTurn
{
    public ChatRole Role { get; init; }

    [Required]
    [StringLength(8000)]
    public string Content { get; init; } = "";
}

public sealed class ChatRequest : IValidatableObject
{
    public const int MaxHistoryTurns = 20;

    [Required]
    [StringLength(4000)]
    public string Question { get; init; } = "";

    /// <summary>Earlier turns of the conversation, the oldest first. The server keeps no chat state.</summary>
    [MaxLength(MaxHistoryTurns)]
    public IReadOnlyList<ChatTurn> History { get; init; } = [];

    /// <summary>Returns the text used for retrieval: the last user turn and the question.</summary>
    /// <remarks>A follow-up like "And for shoes?" finds nothing without the turn before it.</remarks>
    public string GetSearchText()
    {
        var lastUserTurn = History.LastOrDefault(turn => turn.Role == ChatRole.User);

        return lastUserTurn is null ? Question : $"{lastUserTurn.Content}\n{Question}";
    }

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (History is null || History.Any(turn => turn is null))
        {
            yield return new ValidationResult("History must be a list of non-null turns.", [nameof(History)]);
            yield break;
        }

        var alternates = History
            .Select((turn, index) => turn.Role == (index % 2 == 0 ? ChatRole.User : ChatRole.Assistant))
            .All(isExpectedRole => isExpectedRole);

        if (!alternates || History.Count % 2 != 0)
        {
            yield return new ValidationResult(
                "History must alternate user and assistant turns, start with a user turn and end with an assistant turn.",
                [nameof(History)]);
        }
    }
}

/// <summary>One document chunk the answer is based on. <see cref="Index"/> is the number used in citations like [1].</summary>
public sealed record ChatSource(int Index, Guid DocumentId, string Title, string Snippet, double Distance);

/// <summary>One event of the chat stream.</summary>
public abstract record ChatStreamEvent
{
    public sealed record Sources(IReadOnlyList<ChatSource> Items) : ChatStreamEvent;

    public sealed record Delta(string Text) : ChatStreamEvent;

    public sealed record Done(string StopReason) : ChatStreamEvent;

    public sealed record Error(string Message) : ChatStreamEvent;
}
