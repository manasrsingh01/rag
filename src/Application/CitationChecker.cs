using System.Text.RegularExpressions;

namespace LocalRag.Application;

/// <summary>
/// Mechanical checks on a finished answer. They catch missing or invented citations, and numbers or quotes that the
/// cited source does not contain. They cannot prove that a source supports a claim.
/// </summary>
public static partial class CitationChecker
{
    public static IEnumerable<string> Labels(string text) => Label().Matches(text).Select(m => m.Value);

    public static IEnumerable<string> Check(string answer, string question, IReadOnlyList<Passage> passages)
    {
        var sources = passages.ToDictionary(p => p.Label, p => Normalize($"{p.Title} {p.HeadingPath} {p.Text} {p.Changed:yyyy-MM-dd}"));
        foreach (var unknown in Labels(answer).Where(l => !sources.ContainsKey(l)).Distinct())
            yield return $"Cites {unknown}, which was not retrieved.";

        var asked = Normalize(question);
        foreach (var sentence in Sentences(answer))
        {
            var cited = Labels(sentence).Where(sources.ContainsKey).Select(l => sources[l]).ToList();
            var claim = Bracket().Replace(sentence, "").Trim();
            if (!claim.Any(char.IsLetterOrDigit)) continue;
            if (cited.Count == 0)
            {
                if (!claim.EndsWith(':')) yield return $"No citation: \"{Shorten(claim)}\"";
                continue;
            }
            foreach (var number in Number().Matches(Normalize(claim)).Select(m => m.Value).Distinct())
                if (!cited.Any(s => ContainsNumber(s, number)) && !ContainsNumber(asked, number))
                    yield return $"The number {number} is not in the cited source: \"{Shorten(claim)}\"";
            foreach (var quote in Quote().Matches(claim).Select(m => m.Groups[1].Value))
                if (!cited.Any(s => s.Contains(Normalize(quote), StringComparison.Ordinal)))
                    yield return $"The quote is not in the cited source: \"{Shorten(quote)}\"";
        }
    }

    /// <summary>Splits into sentences, keeping labels that follow the full stop with the sentence they belong to.</summary>
    private static IEnumerable<string> Sentences(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).SelectMany(line => SentenceBreak().Split(line)).Where(s => s.Trim().Length > 0);

    private static bool ContainsNumber(string text, string number) => Regex.IsMatch(text, $@"(?<![\d.]){Regex.Escape(number)}(?!\.?\d)");
    private static string Normalize(string text) => Space().Replace(ThousandsComma().Replace(text, ""), " ").ToLowerInvariant();
    private static string Shorten(string text) => text.Length <= 80 ? text : text[..80] + "...";

    [GeneratedRegex(@"(?<=\[[^\]]*)S\d+(?=[^\[]*\])")] private static partial Regex Label();
    [GeneratedRegex(@"\[[^\]]*\]")] private static partial Regex Bracket();
    [GeneratedRegex(@"(?<=[.!?](?:\s*\[[^\]]*\])*)\s+(?!\[S)")] private static partial Regex SentenceBreak();
    [GeneratedRegex(@"(?<![\w.])\d+(?:\.\d+)?")] private static partial Regex Number();
    [GeneratedRegex("[\"“]([^\"”]{4,})[\"”]")] private static partial Regex Quote();
    [GeneratedRegex(@"(?<=\d),(?=\d{3}\b)")] private static partial Regex ThousandsComma();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
