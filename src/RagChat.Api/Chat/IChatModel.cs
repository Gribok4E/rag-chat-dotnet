namespace RagChat.Api.Chat;

/// <summary>A piece of the model answer. <see cref="StopReason"/> is set only on the last update.</summary>
public readonly record struct ChatModelUpdate(string? Text, string? StopReason);

/// <summary>A chat model that streams its answer.</summary>
public interface IChatModel
{
    /// <summary>Streams the answer to the last user turn.</summary>
    /// <exception cref="ChatModelException">The model call failed. The message is safe to show to the user.</exception>
    IAsyncEnumerable<ChatModelUpdate> StreamAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> turns,
        CancellationToken cancellationToken);
}

/// <summary>The model call failed. The message is safe to show to the user.</summary>
public sealed class ChatModelException(string message, Exception innerException)
    : Exception(message, innerException);
