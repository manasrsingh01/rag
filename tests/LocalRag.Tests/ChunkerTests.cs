using LocalRag.Application;
using Xunit;

namespace LocalRag.Tests;

public class ChunkerTests
{
    private static ParsedBlock Block(string text, string[]? path = null, int? page = null, string type = "paragraph", ParsedTable? table = null) =>
        new(0, type, text, path ?? [], null, new ParsedLocation(page, null, null), table);
    private static IReadOnlyList<SectionDraft> Split(int target, int overlap, params ParsedBlock[] blocks) =>
        Chunker.Split(blocks, [.. blocks.Select(b => b.Text.Split(' ', '\n').Length)], target, overlap);

    [Fact]
    public void Starts_a_new_section_at_each_heading()
    {
        var sections = Split(100, 0, Block("Doc", type: "title"), Block("Intro", ["Doc"], type: "heading"), Block("one", ["Doc", "Intro"], 1), Block("two", ["Doc", "Intro"], 2), Block("three", ["Doc", "Next"], 3));
        Assert.Equal(["Doc > Intro", "Doc > Next"], sections.Select(s => s.HeadingPath));
        Assert.Equal("one\ntwo", sections[0].Text);
        Assert.Equal((1, 2), (sections[0].PageStart, sections[0].PageEnd));
    }

    [Fact]
    public void Keeps_every_word_of_long_text_and_overlaps_neighbours()
    {
        var text = string.Join(" ", Enumerable.Range(0, 400).Select(i => $"word{i} ends."));
        var chunks = Split(50, 10, Block(text)).Single().Chunks;
        Assert.True(chunks.Count > 10);
        Assert.All(chunks, c => Assert.True(c.Tokens <= 62, $"{c.Tokens} tokens"));
        foreach (var i in Enumerable.Range(0, 400)) Assert.Contains(chunks, c => c.Text.Contains($"word{i} "));
        Assert.All(chunks.Zip(chunks.Skip(1)), pair => Assert.Contains(pair.Second.Text.Split('.')[0], pair.First.Text));
    }

    [Fact]
    public void Splits_text_that_has_no_sentences()
    {
        var chunks = Chunker.Split([Block(new string('x', 10_000))], [2500], 500, 60).Single().Chunks;
        Assert.Equal(10_000, chunks.Sum(c => c.Text.Count(ch => ch == 'x')));
        Assert.All(chunks, c => Assert.True(c.Tokens <= 560));
    }

    [Fact]
    public void Repeats_the_header_when_a_table_is_split()
    {
        var rows = new[] { "Part | Hours" }.Concat(Enumerable.Range(0, 100).Select(i => $"part{i} | {i}"));
        var table = new ParsedTable(101, 2, [new(0, 0, "Part", true), new(0, 1, "Hours", true)]);
        var chunks = Split(40, 10, Block(string.Join("\n", rows), type: "table", table: table)).Single().Chunks;
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.StartsWith("Part | Hours\n", c.Text));
        foreach (var i in Enumerable.Range(0, 100)) Assert.Single(chunks, c => c.Text.Split('\n').Contains($"part{i} | {i}"));
    }

    [Fact]
    public void Returns_nothing_for_a_document_without_text() => Assert.Empty(Split(100, 10, Block("Only a heading", type: "heading")));
}
