using System.Runtime.CompilerServices;
using RagChat.Api.Chat;
using RagChat.Api.Data;
using RagChat.Api.Embeddings;

namespace RagChat.IntegrationTests;

/// <summary>Embeds a text as a bag of words. Texts that share words get close vectors.</summary>
public sealed class FakeEmbeddingClient : IEmbeddingClient
{
    private static readonly char[] WordSeparators = [' ', '\n', '.', ',', '?', '!'];

    public bool IsDown { get; init; }

    public Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> texts,
        EmbeddingKind kind,
        CancellationToken cancellationToken)
    {
        if (IsDown)
        {
            throw new EmbeddingException("Ollama is not reachable.");
        }

        return Task.FromResult<IReadOnlyList<float[]>>([.. texts.Select(Embed)]);
    }

    private static float[] Embed(string text)
    {
        var vector = new float[DocumentChunk.VectorSize];
        var words = text.ToLowerInvariant().Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);

        foreach (var word in words)
        {
            vector[StableHash(word) % DocumentChunk.VectorSize] += 1f;
        }

        return vector;
    }

    private static uint StableHash(string word)
    {
        var hash = 2166136261u;
        foreach (var character in word)
        {
            hash = (hash ^ character) * 16777619u;
        }

        return hash;
    }
}

/// <summary>Answers with a fixed text and records what it was asked.</summary>
public sealed class FakeChatModel : IChatModel
{
    public TaskCompletionSource? AfterFirstPart { get; set; }

    public IReadOnlyList<string> Answer { get; set; } = ["It takes ", "14 days [1]."];

    public IReadOnlyList<ChatTurn> LastTurns { get; private set; } = [];

    public async IAsyncEnumerable<ChatModelUpdate> StreamAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> turns,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        LastTurns = turns;

        for (var index = 0; index < Answer.Count; index++)
        {
            await Task.Yield();
            yield return new ChatModelUpdate(Answer[index], null);
            if (index == 0 && AfterFirstPart is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }
        }

        yield return new ChatModelUpdate(null, "end_turn");
    }
}
