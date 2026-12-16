using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using RagChat.Api.Chat;
using RagChat.Api.Documents;

namespace RagChat.UnitTests;

public sealed class ChatServiceTests
{
    private static readonly RetrievedChunk[] OneChunk =
    [
        new(Guid.NewGuid(), "Refund policy", 0, "Refunds take 14 days.", 0.123456),
    ];

    [Fact]
    public async Task StreamAnswer_sends_sources_then_text_then_done()
    {
        var model = new StubChatModel(new("Refunds take ", null), new("14 days [1].", null), new(null, "end_turn"));

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk);

        var sources = Assert.IsType<ChatStreamEvent.Sources>(events[0]);
        var source = Assert.Single(sources.Items);
        Assert.Equal(1, source.Index);
        Assert.Equal("Refund policy", source.Title);
        Assert.Equal(0.1235, source.Distance);
        Assert.Equal(new ChatStreamEvent.Delta("Refunds take "), events[1]);
        Assert.Equal(new ChatStreamEvent.Delta("14 days [1]."), events[2]);
        Assert.Equal(new ChatStreamEvent.Done("end_turn"), events[3]);
        Assert.Equal(4, events.Count);
    }

    [Fact]
    public async Task StreamAnswer_sends_history_and_the_grounded_question_to_the_model()
    {
        var model = new StubChatModel(new ChatModelUpdate(null, "end_turn"));
        var request = new ChatRequest
        {
            Question = "And for shoes?",
            History =
            [
                new ChatTurn { Role = ChatRole.User, Content = "How long is a refund?" },
                new ChatTurn { Role = ChatRole.Assistant, Content = "14 days [1]." },
            ],
        };

        await RunAsync(model, request, OneChunk);

        Assert.Equal(PromptBuilder.SystemPrompt, model.SystemPrompt);
        Assert.Equal(3, model.Turns.Count);
        Assert.Equal("How long is a refund?", model.Turns[0].Content);
        Assert.Equal(ChatRole.Assistant, model.Turns[1].Role);
        Assert.Equal(ChatRole.User, model.Turns[2].Role);
        Assert.Equal(PromptBuilder.BuildUserMessage("And for shoes?", OneChunk), model.Turns[2].Content);
    }

    [Fact]
    public async Task StreamAnswer_does_not_call_the_model_when_nothing_was_found()
    {
        var model = new StubChatModel();

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, []);

        Assert.False(model.WasCalled);
        Assert.Empty(Assert.IsType<ChatStreamEvent.Sources>(events[0]).Items);
        Assert.Equal(new ChatStreamEvent.Delta(ChatService.NoContextAnswer), events[1]);
        Assert.Equal(new ChatStreamEvent.Done(ChatService.NoContextStopReason), events[2]);
    }

    [Fact]
    public async Task StreamAnswer_ends_with_an_error_event_when_the_model_fails_in_the_middle()
    {
        var model = new StubChatModel(new ChatModelUpdate("Partial", null))
        {
            Failure = new ChatModelException("The model is rate limited.", new InvalidOperationException()),
        };

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk);

        Assert.Equal(new ChatStreamEvent.Delta("Partial"), events[1]);
        Assert.Equal(new ChatStreamEvent.Error("The model is rate limited."), events[2]);
        Assert.Equal(3, events.Count);
    }

    [Fact]
    public async Task StreamAnswer_ends_with_a_generic_error_event_when_the_model_throws_an_unknown_error()
    {
        var model = new StubChatModel(new ChatModelUpdate("Partial", null))
        {
            Failure = new InvalidOperationException("internal detail"),
        };

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk);

        Assert.Equal(new ChatStreamEvent.Error(ChatService.UnexpectedErrorMessage), events[^1]);
    }

    [Fact]
    public async Task StreamAnswer_ends_with_an_error_event_when_the_stream_ends_without_a_stop_reason()
    {
        var model = new StubChatModel(new ChatModelUpdate("Partial", null));

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk);

        Assert.Equal(new ChatStreamEvent.Error(ChatService.CutOffMessage), events[^1]);
    }

    [Fact]
    public async Task StreamAnswer_stops_without_an_event_when_the_client_cancels()
    {
        var model = new StubChatModel(new ChatModelUpdate("Partial", null))
        {
            Failure = new OperationCanceledException(),
        };

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk));
    }

    [Fact]
    public async Task StreamAnswer_ends_with_an_error_event_when_the_model_refuses()
    {
        var model = new StubChatModel(new ChatModelUpdate(null, "refusal"));

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk);

        Assert.Equal(new ChatStreamEvent.Error(ChatService.RefusalMessage), events[^1]);
    }

    [Fact]
    public async Task StreamAnswer_reports_a_cut_answer_with_its_stop_reason()
    {
        var model = new StubChatModel(new("Long text", null), new(null, "max_tokens"));

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, OneChunk);

        Assert.Equal(new ChatStreamEvent.Done("max_tokens"), events[^1]);
    }

    [Fact]
    public async Task StreamAnswer_cuts_a_long_source_snippet()
    {
        RetrievedChunk[] chunks = [new(Guid.NewGuid(), "Long", 0, new string('x', 500), 0.1)];
        var model = new StubChatModel(new ChatModelUpdate(null, "end_turn"));

        var events = await RunAsync(model, new ChatRequest { Question = "How long?" }, chunks);

        var source = Assert.Single(Assert.IsType<ChatStreamEvent.Sources>(events[0]).Items);
        Assert.Equal(241, source.Snippet.Length);
        Assert.EndsWith("…", source.Snippet, StringComparison.Ordinal);
    }

    private static async Task<List<ChatStreamEvent>> RunAsync(
        IChatModel model,
        ChatRequest request,
        IReadOnlyList<RetrievedChunk> chunks)
    {
        var service = new ChatService(model, NullLogger<ChatService>.Instance);
        var events = new List<ChatStreamEvent>();

        await foreach (var streamEvent in service.StreamAnswerAsync(request, chunks, TestContext.Current.CancellationToken))
        {
            events.Add(streamEvent);
        }

        return events;
    }

    private sealed class StubChatModel(params ChatModelUpdate[] updates) : IChatModel
    {
        public Exception? Failure { get; init; }

        public bool WasCalled { get; private set; }

        public string? SystemPrompt { get; private set; }

        public IReadOnlyList<ChatTurn> Turns { get; private set; } = [];

        public async IAsyncEnumerable<ChatModelUpdate> StreamAsync(
            string systemPrompt,
            IReadOnlyList<ChatTurn> turns,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            WasCalled = true;
            SystemPrompt = systemPrompt;
            Turns = turns;

            foreach (var update in updates)
            {
                await Task.Yield();
                yield return update;
            }

            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
