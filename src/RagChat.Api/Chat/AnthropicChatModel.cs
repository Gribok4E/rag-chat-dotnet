using System.Runtime.CompilerServices;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;

namespace RagChat.Api.Chat;

/// <summary>Chat model that uses the streaming Messages API of Anthropic.</summary>
internal sealed class AnthropicChatModel(AnthropicClient client, IOptions<AnthropicOptions> options) : IChatModel
{
    private readonly AnthropicOptions _options = options.Value;

    /// <inheritdoc />
    /// <remarks>The SDK retries short network and rate limit errors itself.</remarks>
    public async IAsyncEnumerable<ChatModelUpdate> StreamAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> turns,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var parameters = new MessageCreateParams
        {
            Model = _options.Model,
            MaxTokens = _options.MaxTokens,
            System = systemPrompt,
            Messages = [.. turns.Select(ToMessage)],
        };

        await using var events = client.Messages
            .CreateStreaming(parameters, cancellationToken: cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            RawMessageStreamEvent streamEvent;
            try
            {
                if (!await events.MoveNextAsync())
                {
                    break;
                }

                streamEvent = events.Current;
            }
            catch (AnthropicUnauthorizedException exception)
            {
                throw new ChatModelException("The Anthropic API key is not valid.", exception);
            }
            catch (AnthropicNotFoundException exception)
            {
                throw new ChatModelException($"The model '{_options.Model}' was not found.", exception);
            }
            catch (AnthropicRateLimitException exception)
            {
                throw new ChatModelException("The model is rate limited. Try again in a moment.", exception);
            }
            catch (AnthropicIOException exception)
            {
                throw new ChatModelException("The model service is not reachable.", exception);
            }
            catch (AnthropicException exception)
            {
                throw new ChatModelException("The model service returned an error.", exception);
            }
            catch (HttpRequestException exception)
            {
                throw new ChatModelException("The model service is not reachable.", exception);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ChatModelException("The model service did not answer in time.", exception);
            }

            if (streamEvent.TryPickContentBlockDelta(out var blockDelta) &&
                blockDelta.Delta.TryPickText(out var text))
            {
                yield return new ChatModelUpdate(text.Text, null);
            }
            else if (streamEvent.TryPickDelta(out var messageDelta) &&
                     messageDelta.Delta.StopReason is { } stopReason)
            {
                yield return new ChatModelUpdate(null, stopReason.Raw());
            }
        }
    }

    private static MessageParam ToMessage(ChatTurn turn)
    {
        return turn.Role == ChatRole.Assistant
            ? new AssistantMessageParam { Content = turn.Content }
            : new UserMessageParam { Content = turn.Content };
    }
}
