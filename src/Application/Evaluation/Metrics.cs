using System.Globalization;
using System.Text.RegularExpressions;

namespace LocalRag.Application.Evaluation;

public sealed record RetrievalScore(double Recall5, double Recall20, double ReciprocalRank, double Ndcg10);

public static partial class Metrics
{
    /// <summary>Scores a ranking by where each piece of evidence first appears.</summary>
    public static RetrievalScore Score(IReadOnlyList<Evidence> evidence, IReadOnlyList<(string Path, string Text)> ranked)
    {
        if (evidence.Count == 0) throw new ArgumentException("Evidence is needed to score retrieval.");
        var ranks = evidence.Select(e => Rank(e, ranked)).ToList(); // 0 means not found
        double Recall(int k) => ranks.Count(r => r > 0 && r <= k) / (double)ranks.Count;
        var first = ranks.Where(r => r > 0).DefaultIfEmpty(0).Min();
        // Two pieces of evidence in one passage share a rank and count once.
        var gain = ranks.Where(r => r is > 0 and <= 10).Distinct().Sum(Discount);
        var missing = ranks.Count(r => r is 0 or > 10);
        var ideal = Enumerable.Range(1, Math.Min(10, ranks.Where(r => r is > 0 and <= 10).Distinct().Count() + missing)).Sum(Discount);
        return new(Recall(5), Recall(20), first == 0 ? 0 : 1.0 / first, gain / ideal);
    }

    private static double Discount(int rank) => 1 / Math.Log2(rank + 1);

    private static int Rank(Evidence evidence, IReadOnlyList<(string Path, string Text)> ranked)
    {
        for (var i = 0; i < ranked.Count; i++) if (Contains(evidence, ranked[i].Path, ranked[i].Text)) return i + 1;
        return 0;
    }

    public static bool Contains(Evidence evidence, string path, string text) =>
        (path == evidence.File || path.EndsWith("/" + evidence.File, StringComparison.Ordinal)) && Normalize(text).Contains(Normalize(evidence.Quote), StringComparison.Ordinal);

    /// <summary>True when every required fact is present. Digits must match as whole numbers.</summary>
    public static bool HasFacts(string answer, IReadOnlyList<string> facts)
    {
        var text = Normalize(Labels().Replace(answer, " "));
        return facts.All(fact => fact.Split('|').Any(option =>
            Regex.IsMatch(text, $@"(?<![\w]|\d[.,]){Regex.Escape(Normalize(option))}(?![\w]|[.,]\d)")));
    }

    public static string Normalize(string text) =>
        Space().Replace(Thousands().Replace(text, "").Replace('’', '\'').Replace('–', '-'), " ").Trim().ToLower(CultureInfo.InvariantCulture);

    public static double Percentile(IEnumerable<long> values, double p)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * p) - 1)];
    }

    [GeneratedRegex(@"\[[^\]]*\]")] private static partial Regex Labels();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"(?<=\d),(?=\d{3}\b)")] private static partial Regex Thousands();
}
