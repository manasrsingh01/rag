using System.Text.RegularExpressions;

namespace LocalRag.Web;

public enum BlockKind { Paragraph, Heading, Bullet, Numbered, Code, Table }
public enum SpanKind { Text, Bold, Code, Citation }
public sealed record Span(SpanKind Kind, string Text, int Number = 0);
public sealed record Block(BlockKind Kind, IReadOnlyList<Span> Spans, IReadOnlyList<IReadOnlyList<IReadOnlyList<Span>>> Rows);

/// <summary>
/// Understands the little Markdown that answers use. It only produces plain pieces of text that the page shows as text,
/// so nothing a model or a document writes can become HTML, a link, or an image.
/// </summary>
public static partial class TextFormat
{
    /// <param name="document">Document text: only tables are recognized, and nothing is treated as formatting.</param>
    public static IReadOnlyList<Block> Parse(string text, bool document = false)
    {
        var blocks = new List<Block>();
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('|') && line.IndexOf('|', 1) > 0 || document && Columns(line) is var columns and > 1 && (columns > 2 || i + 1 < lines.Length && Columns(lines[i + 1]) == 2))
            {
                var rows = new List<IReadOnlyList<IReadOnlyList<Span>>>();
                for (; i < lines.Length && lines[i].Contains('|'); i++)
                {
                    if (Divider().IsMatch(lines[i])) continue;
                    var cells = lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim());
                    // Long column names such as average_downtime may break after an underscore, so the table stays narrow.
                    if (document && rows.Count == 0) cells = cells.Select(c => c.Replace("_", "_\u200B"));
                    rows.Add([.. cells.Select(c => Spans(c, document))]);
                }
                i--;
                blocks.Add(new(BlockKind.Table, [], rows));
            }
            else if (document) blocks.Add(new(BlockKind.Paragraph, Spans(line, true), []));
            else if (line.StartsWith("```", StringComparison.Ordinal))
            {
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal); i++) code.Add(lines[i]);
                blocks.Add(new(BlockKind.Code, [new(SpanKind.Text, string.Join('\n', code))], []));
            }
            else if (Heading().Match(line) is { Success: true } h) blocks.Add(new(BlockKind.Heading, Spans(h.Groups[1].Value), []));
            else if (Bullet().Match(line) is { Success: true } b) blocks.Add(new(BlockKind.Bullet, Spans(b.Groups[1].Value), []));
            else if (Numbered().Match(line) is { Success: true } n) blocks.Add(new(BlockKind.Numbered, Spans(n.Groups[1].Value), []));
            else blocks.Add(new(BlockKind.Paragraph, Spans(line), []));
        }
        return blocks;
    }

    /// <summary>One separator alone can be part of a sentence, so two columns count as a table only over several lines.</summary>
    private static int Columns(string line) => line.Split(" | ").Length;

    private static List<Span> Spans(string text, bool document = false)
    {
        if (document) return [new(SpanKind.Text, text)];
        var spans = new List<Span>();
        var last = 0;
        text = BeforePunctuation().Replace(text, "$2$1");
        foreach (Match m in Inline().Matches(text))
        {
            if (m.Index > last) spans.Add(new(SpanKind.Text, text[last..m.Index]));
            if (m.Groups["cite"].Success)
                foreach (Match label in Label().Matches(m.Value)) spans.Add(new(SpanKind.Citation, label.Value, int.Parse(label.Groups[1].Value)));
            else if (m.Groups["bold"].Success) spans.AddRange(Spans(m.Groups["bold"].Value).Select(s => s.Kind == SpanKind.Text ? s with { Kind = SpanKind.Bold } : s));
            else spans.Add(new(SpanKind.Code, m.Groups["code"].Value));
            last = m.Index + m.Length;
        }
        if (last < text.Length) spans.Add(new(SpanKind.Text, text[last..]));
        return spans;
    }

    [GeneratedRegex(@"\s*(?<cite>\[S\d{1,3}(?:[,;\s]+S\d{1,3})*\])|\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`")] private static partial Regex Inline();
    /// <summary>"40 bar [S1]." reads better as "40 bar. [S1]".</summary>
    [GeneratedRegex(@"((?:\s*\[S\d{1,3}(?:[,;\s]+S\d{1,3})*\])+)([.,;:!?]+)(?=\s|$)")] private static partial Regex BeforePunctuation();
    [GeneratedRegex(@"S(\d{1,3})")] private static partial Regex Label();
    [GeneratedRegex(@"^\s*\|?[\s:|-]*-{2,}[\s:|-]*$")] private static partial Regex Divider();
    [GeneratedRegex(@"^#{1,6}\s+(.+)$")] private static partial Regex Heading();
    [GeneratedRegex(@"^[-*•]\s+(.+)$")] private static partial Regex Bullet();
    [GeneratedRegex(@"^\d{1,3}[.)]\s+(.+)$")] private static partial Regex Numbered();
}
