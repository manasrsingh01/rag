using System.Text;
using System.Text.RegularExpressions;

namespace LocalRag.Application;

public sealed record SectionDraft(string HeadingPath, string Text, int Tokens, int? PageStart, int? PageEnd, IReadOnlyList<ChunkDraft> Chunks);
public sealed record ChunkDraft(string Text, int Tokens, int? PageStart, int? PageEnd);

/// <summary>Splits by document structure first, then by size.</summary>
public static partial class Chunker
{
    public const string Version = "structure-1";

    private sealed record Piece(string Text, int Tokens, int? Page, bool IsTable);

    public static IReadOnlyList<SectionDraft> Split(IReadOnlyList<ParsedBlock> blocks, int[] tokens, int target, int overlap)
    {
        if (blocks.Count != tokens.Length) throw new ArgumentException("One token count is needed per block.");
        var sections = new List<SectionDraft>();
        var pieces = new List<Piece>();
        var path = "";

        void Flush()
        {
            if (pieces.Count > 0) sections.Add(Build(path, pieces, target, overlap));
            pieces.Clear();
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (block.Type is "heading" or "title") { Flush(); continue; } // headings appear in the path of what follows
            var blockPath = string.Join(" > ", block.HeadingPath);
            if (blockPath != path) { Flush(); path = blockPath; }
            pieces.AddRange(SplitBlock(block, tokens[i], target));
        }
        Flush();
        return sections;
    }

    private static SectionDraft Build(string path, List<Piece> pieces, int target, int overlap)
    {
        var chunks = new List<ChunkDraft>();
        var current = new List<Piece>();

        foreach (var piece in pieces)
        {
            var size = current.Sum(p => p.Tokens);
            if (current.Count > 0 && size + piece.Tokens > target)
            {
                chunks.Add(ToChunk(current));
                var last = current[^1];
                current.Clear();
                // Tables already repeat their header, so only prose needs overlap.
                if (overlap > 0 && !last.IsTable && !piece.IsTable && Tail(last, overlap) is { } tail) current.Add(tail);
            }
            current.Add(piece);
        }
        if (current.Count > 0) chunks.Add(ToChunk(current));

        return new SectionDraft(path, Join(pieces), pieces.Sum(p => p.Tokens),
            pieces.Min(p => p.Page), pieces.Max(p => p.Page), chunks);
    }

    private static ChunkDraft ToChunk(List<Piece> pieces) =>
        new(Join(pieces), pieces.Sum(p => p.Tokens), pieces.Min(p => p.Page), pieces.Max(p => p.Page));

    private static string Join(IEnumerable<Piece> pieces) => string.Join("\n", pieces.Select(p => p.Text));

    private static IEnumerable<Piece> SplitBlock(ParsedBlock block, int tokens, int target)
    {
        var page = block.Location.Page ?? block.Location.Slide;
        if (tokens <= target) return [new Piece(block.Text, tokens, page, block.Table is not null)];
        return block.Table is not null ? SplitTable(block, tokens, target) : Pack(Units(block.Text, tokens, target), " ", target, page, false);
    }

    private static IEnumerable<Piece> SplitTable(ParsedBlock block, int tokens, int target)
    {
        var rows = block.Text.Split('\n');
        var headerRows = Math.Min(rows.Length - 1, block.Table!.Cells.Where(c => c.IsHeader).Select(c => c.Row + 1).DefaultIfEmpty(0).Max());
        var header = string.Join("\n", rows.Take(headerRows));
        var headerTokens = Share(header, block.Text, tokens);
        if (headerTokens > target / 2) { header = ""; headerTokens = 0; headerRows = 0; } // an oversized header is not worth repeating
        var body = rows.Skip(headerRows).SelectMany(row => Units(row, Share(row, block.Text, tokens), target - headerTokens, keepWhole: true));
        return Pack(body, "\n", target - headerTokens, block.Location.Page ?? block.Location.Slide, true)
            .Select(p => header.Length == 0 ? p : p with { Text = $"{header}\n{p.Text}", Tokens = p.Tokens + headerTokens });
    }

    private static IEnumerable<Piece> Pack(IEnumerable<(string Text, int Tokens)> units, string separator, int target, int? page, bool isTable)
    {
        var text = new StringBuilder();
        var size = 0;
        foreach (var unit in units)
        {
            if (size > 0 && size + unit.Tokens > target)
            {
                yield return new Piece(text.ToString(), size, page, isTable);
                text.Clear();
                size = 0;
            }
            if (text.Length > 0) text.Append(separator);
            text.Append(unit.Text);
            size += unit.Tokens;
        }
        if (text.Length > 0) yield return new Piece(text.ToString(), size, page, isTable);
    }

    /// <summary>Sentences, or fixed-length slices when a sentence alone is too long.</summary>
    private static IEnumerable<(string Text, int Tokens)> Units(string text, int tokens, int target, bool keepWhole = false)
    {
        foreach (var sentence in keepWhole ? [text] : SentenceEnd().Split(text))
        {
            var size = Share(sentence, text, tokens);
            if (size <= target) { if (sentence.Length > 0) yield return (sentence, size); continue; }
            var length = Math.Max(1, sentence.Length / (size / target + 1));
            for (var start = 0; start < sentence.Length;)
            {
                var end = Math.Min(start + length, sentence.Length);
                if (end < sentence.Length && char.IsHighSurrogate(sentence[end - 1])) end++;
                var slice = sentence[start..end];
                yield return (slice, Share(slice, text, tokens));
                start = end;
            }
        }
    }

    private static Piece? Tail(Piece piece, int overlap)
    {
        var tail = "";
        foreach (var sentence in SentenceEnd().Split(piece.Text).Reverse())
        {
            var next = tail.Length == 0 ? sentence : $"{sentence} {tail}";
            if (Share(next, piece.Text, piece.Tokens) > overlap) break;
            tail = next;
        }
        return tail.Length == 0 ? null : piece with { Text = tail, Tokens = Share(tail, piece.Text, piece.Tokens) };
    }

    private static int Share(string part, string whole, int tokens) =>
        part.Length == 0 ? 0 : Math.Max(1, (int)Math.Ceiling((double)tokens * part.Length / Math.Max(1, whole.Length)));

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceEnd();
}
