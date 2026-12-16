using RagChat.Api.Documents;

namespace RagChat.UnitTests;

public sealed class TextChunkerTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void Split_returns_no_chunks_for_empty_text(string text)
    {
        var chunker = new TextChunker(chunkSize: 100, overlap: 10);

        Assert.Empty(chunker.Split(text));
    }

    [Fact]
    public void Split_returns_one_trimmed_chunk_for_short_text()
    {
        var chunker = new TextChunker(chunkSize: 100, overlap: 10);

        var chunks = chunker.Split("  A short text.  ");

        Assert.Equal(["A short text."], chunks);
    }

    [Fact]
    public void Split_keeps_every_chunk_within_the_size_limit()
    {
        var chunker = new TextChunker(chunkSize: 80, overlap: 20);
        var text = string.Join(' ', Enumerable.Range(1, 200).Select(number => $"word{number}"));

        var chunks = chunker.Split(text);

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 80));
    }

    [Fact]
    public void Split_does_not_lose_or_cut_words()
    {
        var chunker = new TextChunker(chunkSize: 80, overlap: 20);
        var words = Enumerable.Range(1, 200).Select(number => $"word{number}").ToArray();

        var chunks = chunker.Split(string.Join(' ', words));

        var chunkWords = chunks.SelectMany(chunk => chunk.Split(' ')).ToHashSet();
        Assert.Equal(words.ToHashSet(), chunkWords);
    }

    [Fact]
    public void Split_repeats_the_end_of_a_chunk_at_the_start_of_the_next_one()
    {
        var chunker = new TextChunker(chunkSize: 80, overlap: 20);
        var text = string.Join(' ', Enumerable.Range(1, 60).Select(number => $"word{number}"));

        var chunks = chunker.Split(text);

        for (var index = 1; index < chunks.Count; index++)
        {
            var firstWord = chunks[index].Split(' ')[0];
            Assert.Contains(firstWord, chunks[index - 1].Split(' '));
        }
    }

    [Fact]
    public void Split_prefers_a_paragraph_end_over_a_sentence_end()
    {
        var chunker = new TextChunker(chunkSize: 60, overlap: 0);
        var text = "First paragraph. It has two sentences.\n\nSecond paragraph starts here and goes on.";

        var chunks = chunker.Split(text);

        Assert.Equal("First paragraph. It has two sentences.", chunks[0]);
    }

    [Fact]
    public void Split_cuts_a_text_without_spaces_at_the_size_limit()
    {
        var chunker = new TextChunker(chunkSize: 10, overlap: 2);

        var chunks = chunker.Split(new string('a', 25));

        Assert.Equal([10, 10, 5], chunks.Select(chunk => chunk.Length));
    }

    [Fact]
    public void Split_does_not_cut_a_surrogate_pair_in_two()
    {
        var chunker = new TextChunker(chunkSize: 5, overlap: 0);
        var text = string.Concat(Enumerable.Repeat("\U0001F600", 6));

        var chunks = chunker.Split(text);

        Assert.Equal(text, string.Concat(chunks));
        Assert.All(chunks, chunk => Assert.False(char.IsHighSurrogate(chunk[^1])));
        Assert.All(chunks, chunk => Assert.False(char.IsLowSurrogate(chunk[0])));
    }

    [Fact]
    public void Split_treats_windows_and_unix_line_ends_the_same_way()
    {
        var chunker = new TextChunker(chunkSize: 40, overlap: 0);

        var unix = chunker.Split("Line one is here.\n\nLine two is here and it is longer.");
        var windows = chunker.Split("Line one is here.\r\n\r\nLine two is here and it is longer.");

        Assert.Equal(unix, windows);
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 51)]
    public void Constructor_rejects_invalid_sizes(int chunkSize, int overlap)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TextChunker(chunkSize, overlap));
    }
}
