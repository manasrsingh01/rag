using System.Text.RegularExpressions;

namespace LocalRag.Web;

/// <summary>Recognizes a pasted list of questions, so that each one gets its own search. One search cannot cover many unrelated topics.</summary>
public static partial class QuestionList
{
    /// <returns>The questions in order, or the whole text when it is not clearly a list of questions.</returns>
    public static IReadOnlyList<string> Split(string text)
    {
        text = text.Trim();
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // An opening line such as "About the Tern controller:" belongs to every question. "Answer these questions:" does not.
        var hasIntro = lines.Length > 2 && lines[0].TrimEnd('*', '_').EndsWith(':');
        var intro = hasIntro && !Instruction().IsMatch(lines[0]) ? lines[0] + " " : "";
        if (hasIntro) lines = lines[1..];
        if (lines.Length < 2) return [text];
        var isList = lines.All(l => Question().IsMatch(l)) || !hasIntro && lines.All(l => Number().IsMatch(l));
        return isList ? [.. lines.Select(l => intro + Marker().Replace(l, ""))] : [text];
    }

    /// <summary>Ends with a question mark, with an optional note in brackets after it.</summary>
    [GeneratedRegex(@"\w.*\?[""”*_]*(\s*[*_]*\([^()]*\)[*_.]*)?$")] private static partial Regex Question();
    [GeneratedRegex(@"\bquestions?\b|^\W*(please|choose|answer|ask|try|here)\b", RegexOptions.IgnoreCase)] private static partial Regex Instruction();
    [GeneratedRegex(@"^\d{1,3}[.)]\s+\S")] private static partial Regex Number();
    [GeneratedRegex(@"^(\d{1,3}[.)]|[-*•])\s+")] private static partial Regex Marker();
}
