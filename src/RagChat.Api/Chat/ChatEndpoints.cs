using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using RagChat.Api.Documents;

namespace RagChat.Api.Chat;

public static class ChatEndpoints
{
    public const string RateLimitPolicy = "chat";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/chat", ChatAsync)
            .WithTags("Chat")
            .WithSummary("Ask a question. The answer is a server-sent event stream: sources, delta, then done or error.")
            .RequireRateLimiting(RateLimitPolicy);

        return routes;
    }

    private static async Task<ServerSentEventsResult<string>> ChatAsync(
        ChatRequest request,
        DocumentService documents,
        ChatService chat,
        CancellationToken cancellationToken)
    {
        var chunks = await documents.SearchAsync(request.GetSearchText(), cancellationToken);

        var events = chat.StreamAnswerAsync(request, chunks, cancellationToken);

        return TypedResults.ServerSentEvents(ToSseItemsAsync(events, cancellationToken));
    }

    private static async IAsyncEnumerable<SseItem<string>> ToSseItemsAsync(
        IAsyncEnumerable<ChatStreamEvent> events,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var streamEvent in events.WithCancellation(cancellationToken))
        {
            yield return streamEvent switch
            {
                ChatStreamEvent.Sources sources => ToSseItem("sources", sources.Items),
                ChatStreamEvent.Delta delta => ToSseItem("delta", new { delta.Text }),
                ChatStreamEvent.Done done => ToSseItem("done", new { done.StopReason }),
                ChatStreamEvent.Error error => ToSseItem("error", new { error.Message }),
                _ => throw new InvalidOperationException($"Unknown event type {streamEvent.GetType().Name}."),
            };
        }
    }

    private static SseItem<string> ToSseItem<T>(string eventType, T data)
    {
        return new SseItem<string>(JsonSerializer.Serialize(data, JsonOptions), eventType);
    }
}
