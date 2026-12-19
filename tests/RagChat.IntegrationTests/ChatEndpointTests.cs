using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using RagChat.Api.Chat;

namespace RagChat.IntegrationTests;

public sealed class ChatEndpointTests(RagChatApp app)
{
    private readonly HttpClient _client = app.CreateClient();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Chat_streams_sources_answer_and_done_for_a_matching_document()
    {
        await AddAsync("Warranty rules", "The warranty for a kettle lasts twentyfour months.");
        await AddAsync("Parking rules", "Visitors park bicycles behind the gate.");

        var events = await AskAsync(new { question = "How long does the kettle warranty last?" });

        Assert.Equal(["sources", "delta", "delta", "done"], events.Select(item => item.EventType));

        var sources = events[0].Data;
        Assert.Equal("Warranty rules", sources[0].GetProperty("title").GetString());
        Assert.Equal(1, sources[0].GetProperty("index").GetInt32());
        Assert.Equal("It takes ", events[1].Data.GetProperty("text").GetString());
        Assert.Equal("14 days [1].", events[2].Data.GetProperty("text").GetString());
        Assert.Equal("end_turn", events[3].Data.GetProperty("stopReason").GetString());

        var lastTurn = app.ChatModel.LastTurns[^1];
        Assert.Equal(ChatRole.User, lastTurn.Role);
        Assert.Contains("The warranty for a kettle lasts twentyfour months.", lastTurn.Content, StringComparison.Ordinal);
        Assert.EndsWith("Question: How long does the kettle warranty last?", lastTurn.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chat_delivers_the_first_delta_before_the_model_finishes()
    {
        await AddAsync("Ferry timetable", "The ferry departs from the harbor at noon.");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat")
        {
            Content = JsonContent.Create(new { question = "When does the ferry depart from the harbor?" }),
        };
        app.ChatModel.AfterFirstPart = gate;
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var parser = SseParser.Create(stream, (_, data) => JsonSerializer.Deserialize<JsonElement>(data));
            await using var events = parser.EnumerateAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);

            Assert.True(await events.MoveNextAsync());
            Assert.Equal("sources", events.Current.EventType);
            Assert.True(await events.MoveNextAsync());
            Assert.Equal("delta", events.Current.EventType);
            Assert.Equal("It takes ", events.Current.Data.GetProperty("text").GetString());

            gate.SetResult();
            Assert.True(await events.MoveNextAsync());
            Assert.Equal("delta", events.Current.EventType);
            Assert.True(await events.MoveNextAsync());
            Assert.Equal("done", events.Current.EventType);
        }
        finally
        {
            gate.TrySetResult();
            app.ChatModel.AfterFirstPart = null;
        }
    }

    [Fact]
    public async Task Chat_passes_the_history_to_the_model()
    {
        await AddAsync("Opening hours", "The library opens at nine on weekdays.");

        await AskAsync(new
        {
            question = "When does the library open on weekdays?",
            history = new[]
            {
                new { role = "user", content = "Hello" },
                new { role = "assistant", content = "Hi, how can I help?" },
            },
        });

        Assert.Equal(3, app.ChatModel.LastTurns.Count);
        Assert.Equal("Hello", app.ChatModel.LastTurns[0].Content);
        Assert.Equal(ChatRole.Assistant, app.ChatModel.LastTurns[1].Role);
    }

    [Fact]
    public async Task Chat_answers_without_the_model_when_no_document_matches()
    {
        var events = await AskAsync(new { question = "Zxqvotron flibbertigibbet?" });

        Assert.Equal(["sources", "delta", "done"], events.Select(item => item.EventType));
        Assert.Equal(0, events[0].Data.GetArrayLength());
        Assert.Equal(ChatService.NoContextAnswer, events[1].Data.GetProperty("text").GetString());
        Assert.Equal(ChatService.NoContextStopReason, events[2].Data.GetProperty("stopReason").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"question":""}""")]
    [InlineData("""{"question":"Hi","history":null}""")]
    [InlineData("""{"question":"Hi","history":[null]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":"assistant","content":"I start"}]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":"user","content":"No answer yet"}]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":"user","content":"One"},{"role":"user","content":"Two"}]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":"user","content":"One"},{"role":"assistant","content":"Two"},{"role":"user","content":"Three"}]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":1,"content":"Number"}]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":"user","content":""}]}""")]
    [InlineData("""{"question":"Hi","history":[{"role":"robot","content":"Hello"}]}""")]
    public async Task Chat_rejects_an_invalid_request(string json)
    {
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/api/chat", content, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_rejects_a_history_that_is_too_long()
    {
        var history = Enumerable.Range(0, ChatRequest.MaxHistoryTurns + 2)
            .Select(index => new { role = index % 2 == 0 ? "user" : "assistant", content = "Text" });

        var response = await _client.PostAsJsonAsync("/api/chat", new { question = "Hi", history }, Cancellation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task AddAsync(string title, string content)
    {
        var response = await _client.PostAsJsonAsync("/api/documents", new { title, content }, Cancellation);
        response.EnsureSuccessStatusCode();
    }

    private async Task<List<SseItem<JsonElement>>> AskAsync(object request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/chat")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        await using var stream = await response.Content.ReadAsStreamAsync(Cancellation);
        var parser = SseParser.Create(stream, (_, data) => JsonSerializer.Deserialize<JsonElement>(data));
        var events = new List<SseItem<JsonElement>>();

        await foreach (var item in parser.EnumerateAsync(Cancellation))
        {
            events.Add(item);
        }

        return events;
    }
}
