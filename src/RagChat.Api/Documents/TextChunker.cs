using Microsoft.Extensions.Options;

namespace RagChat.Api.Documents;

/// <summary>Splits a text into overlapping chunks and prefers to cut at a paragraph, sentence or word end.</summary>
public sealed class TextChunker
{
    private static readonly string[] Separators = ["\n\n", "\n", ". ", "? ", "! ", " "];

    private readonly int _chunkSize;
    private readonly int _overlap;

    public TextChunker(IOptions<RagOptions> options)
        : this(options.Value.ChunkSize, options.Value.ChunkOverlap)
    {
    }

    public TextChunker(int chunkSize, int overlap)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 4);
        ArgumentOutOfRangeException.ThrowIfNegative(overlap);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(overlap, chunkSize / 2);

        _chunkSize = chunkSize;
        _overlap = overlap;
    }

    /// <summary>Returns the chunks in reading order. An empty or white-space text gives no chunks.</summary>
    public IReadOnlyList<string> Split(string text)
    {
        var normalized = text.ReplaceLineEndings("\n").Trim();
        var chunks = new List<string>();
        var start = 0;

        while (start < normalized.Length)
        {
            var end = Math.Min(start + _chunkSize, normalized.Length);
            if (end < normalized.Length)
            {
                end = FindBreak(normalized, start, end);
            }

            var chunk = normalized[start..end].Trim();
            if (chunk.Length > 0)
            {
                chunks.Add(chunk);
            }

            if (end == normalized.Length)
            {
                break;
            }

            start = MoveToWordStart(normalized, Math.Max(end - _overlap, start + 1), end);
        }

        return chunks;
    }

    private int FindBreak(string text, int start, int end)
    {
        var searchFrom = start + (_chunkSize / 2);

        foreach (var separator in Separators)
        {
            var index = text.LastIndexOf(separator, end - 1, end - searchFrom, StringComparison.Ordinal);
            if (index >= searchFrom)
            {
                return index + separator.Length;
            }
        }

        return char.IsHighSurrogate(text[end - 1]) ? end - 1 : end;
    }

    private static int MoveToWordStart(string text, int position, int limit)
    {
        while (position < limit && !char.IsWhiteSpace(text[position - 1]))
        {
            position++;
        }

        return position;
    }
}
