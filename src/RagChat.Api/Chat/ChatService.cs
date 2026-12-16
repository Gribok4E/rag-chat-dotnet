using System.Runtime.CompilerServices;
using RagChat.Api.Documents;

namespace RagChat.Api.Chat;

/// <summary>Answers a question from the retrieved chunks and streams the answer.</summary>
public sealed class ChatService(IChatModel chatModel, ILogger<ChatService> logger)
{
    public const string NoContextAnswer = "I could not find anything about this in the uploaded documents.";
    public const string RefusalMessage = "The model declined to answer this request.";
    public const string CutOffMessage = "The answer was cut off. Try again.";
    public const string UnexpectedErrorMessage = "The answer could not be completed. Try again.";
    public const string NoContextStopReason = "no_context";

    private const string RefusalStopReason = "refusal";
    private const int SnippetLength = 240;

    /// <summary>Streams the sources first, then the answer text, then one final done or error event.</summary>
    /// <remarks>The model is not called when <paramref name="chunks"/> is empty.</remarks>
    public async IAsyncEnumerable<ChatStreamEvent> StreamAnswerAsync(
        ChatRequest request,
        IReadOnlyList<RetrievedChunk> chunks,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new ChatStreamEvent.Sources([.. chunks.Select(ToSource)]);

        if (chunks.Count == 0)
        {
            yield return new ChatStreamEvent.Delta(NoContextAnswer);
            yield return new ChatStreamEvent.Done(NoContextStopReason);
            yield break;
        }

        IReadOnlyList<ChatTurn> turns =
        [
            .. request.History,
            new ChatTurn { Role = ChatRole.User, Content = PromptBuilder.BuildUserMessage(request.Question, chunks) },
        ];

        string? stopReason = null;
        string? error = null;

        await using var updates = chatModel
            .StreamAsync(PromptBuilder.SystemPrompt, turns, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            ChatModelUpdate update;
            try
            {
                if (!await updates.MoveNextAsync())
                {
                    break;
                }

                update = updates.Current;
            }
            catch (ChatModelException exception)
            {
                logger.LogWarning(
                    "The chat model call failed: {Reason} ({ErrorType})",
                    exception.Message,
                    exception.InnerException?.GetType().Name);
                error = exception.Message;
                break;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "The chat stream failed in an unexpected way.");
                error = UnexpectedErrorMessage;
                break;
            }

            if (!string.IsNullOrEmpty(update.Text))
            {
                yield return new ChatStreamEvent.Delta(update.Text);
            }

            stopReason = update.StopReason ?? stopReason;
        }

        error ??= stopReason switch
        {
            null => CutOffMessage,
            RefusalStopReason => RefusalMessage,
            _ => null,
        };

        yield return error is null
            ? new ChatStreamEvent.Done(stopReason!)
            : new ChatStreamEvent.Error(error);
    }

    private static ChatSource ToSource(RetrievedChunk chunk, int position)
    {
        var snippet = chunk.Content.Length <= SnippetLength
            ? chunk.Content
            : chunk.Content[..SnippetLength] + "…";

        return new ChatSource(position + 1, chunk.DocumentId, chunk.Title, snippet, Math.Round(chunk.Distance, 4));
    }
}
