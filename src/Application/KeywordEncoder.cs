using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalRag.Application;

/// <summary>Word weights, sorted by word ID. The words themselves are not stored, but short ones can be guessed, so this is as sensitive as text.</summary>
public sealed record KeywordVector(uint[] Words, float[] Weights)
{
    public static readonly KeywordVector Empty = new([], []);
}

/// <summary>
/// BM25 keyword search. Word rarity is added by the search engine, because it changes as documents are added.
/// Codes such as "HX-4002" are kept whole and also split, so either form finds them.
/// </summary>
public static partial class KeywordEncoder
{
    public const string Version = "bm25-1";
    private const float K1 = 1.2f, B = 0.75f;
    /// <summary>A fixed typical length, because the real average would change with every import.</summary>
    private const float TypicalLength = 120;

    // Question words are rare in documents, so without this list they would count as important.
    private static readonly HashSet<string> Ignored = [.. """
        a about am an and any are as at be been being but by can could did do does for from get had has have he her his how i if in into is it its
        many may me might much must my no not of on or our shall she should so some than that the their them then there these they this those to too
        us was we were what when where which who whom whose why will with would you your
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    public static KeywordVector Document(string text)
    {
        var counts = Words(text).GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        var length = counts.Values.Sum();
        return Build(counts.Select(c => (Id(c.Key), c.Value * (K1 + 1) / (c.Value + K1 * (1 - B + B * length / TypicalLength)))));
    }

    public static KeywordVector Query(string text) => Build(Words(text).Distinct().Select(w => (Id(w), 1f)));

    internal static IEnumerable<string> Words(string text)
    {
        foreach (Match match in Token().Matches(Plain(text)))
        {
            var word = match.Value;
            var parts = word.Split(['-', '.', '_', '/', ',', ':', '\''], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1) yield return word;
            foreach (var part in parts)
                if (!Ignored.Contains(part) && (part.Length > 1 || parts.Length == 1)) yield return Stem(part);
        }
    }

    /// <summary>Lower case without accents, so "Müller" and "muller" match.</summary>
    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c == '’' ? '\'' : c));
        return plain.ToString();
    }

    /// <summary>Joins common English endings: "bolts" and "bolt", "installed" and "installing". Mistakes are harmless if both sides make them.</summary>
    internal static string Stem(string word)
    {
        if (word.Length < 4 || word.Any(char.IsDigit)) return word;
        if (word.EndsWith("ies", StringComparison.Ordinal)) word = word[..^3] + "y";
        else if (word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) && !word.EndsWith("us", StringComparison.Ordinal) && !word.EndsWith("is", StringComparison.Ordinal)) word = word[..^1];
        foreach (var ending in new[] { "ing", "ed" })
        {
            if (!word.EndsWith(ending, StringComparison.Ordinal) || word.Length < ending.Length + 3 || !word[..^ending.Length].Any(c => "aeiouy".Contains(c))) continue;
            word = word[..^ending.Length];
            if (word[^1] == word[^2] && !"lsz".Contains(word[^1])) word = word[..^1];
            break;
        }
        return word.Length > 3 && word.EndsWith('e') ? word[..^1] : word;
    }

    private static KeywordVector Build(IEnumerable<(uint Id, float Weight)> items)
    {
        var sorted = items.GroupBy(i => i.Id).Select(g => (g.Key, g.Max(i => i.Weight))).OrderBy(i => i.Key).ToList();
        return sorted.Count == 0 ? KeywordVector.Empty : new([.. sorted.Select(i => i.Key)], [.. sorted.Select(i => i.Item2)]);
    }

    /// <summary>FNV-1a. Must never change without a new <see cref="Version"/>, because IDs are stored.</summary>
    private static uint Id(string word)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(word)) hash = (hash ^ b) * 16777619u;
        return hash;
    }

    [GeneratedRegex(@"[\p{L}\p{Nd}]+(?:[-._/,:'][\p{L}\p{Nd}]+)*")] private static partial Regex Token();
}

public static class Fusion
{
    /// <summary>Reciprocal rank fusion. Uses only positions, so the two kinds of score need no common scale.</summary>
    public static IReadOnlyList<T> Combine<T>(IReadOnlyList<IReadOnlyList<T>> rankings, int limit, int k = 60) where T : notnull
    {
        var scores = new Dictionary<T, double>();
        var order = new List<T>();
        foreach (var ranking in rankings)
            for (var i = 0; i < ranking.Count; i++)
            {
                if (!scores.TryGetValue(ranking[i], out var score)) order.Add(ranking[i]);
                scores[ranking[i]] = score + 1.0 / (k + i + 1);
            }
        return [.. order.OrderByDescending(x => scores[x]).Take(limit)]; // stable: ties keep the first ranking's order
    }
}
