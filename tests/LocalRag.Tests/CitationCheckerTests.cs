using LocalRag.Application;
using Xunit;

namespace LocalRag.Tests;

public class CitationCheckerTests
{
    private static readonly Passage[] Sources =
    [
        new("S1", "Guide", "/g.pdf", "Torque", 1, 1, "Tighten the bolts to 80 newton metres. Output was 1,250 units.", 10, 0.9f),
        new("S2", "Policy", "/p.pdf", "Leave", 2, 2, "Staff receive 25 days of leave.", 10, 0.8f),
    ];
    private static List<string> Check(string answer) => [.. CitationChecker.Check(answer, "What about revision 60?", Sources)];

    [Theory]
    [InlineData("Tighten to 80 newton metres [S1].")]
    [InlineData("Tighten to 80 newton metres. [S1] Staff get 25 days. [S2]")]
    [InlineData("Revision 60 uses 80 newton metres [S1].")] // 60 comes from the question
    [InlineData("Output was 1250 units [S1].")]
    [InlineData("Both apply: 80 and 25 [S1, S2].")]
    [InlineData("The guide says \"tighten the bolts\" [S1].")]
    public void Accepts_supported_answers(string answer) => Assert.Empty(Check(answer));

    [Theory]
    [InlineData("Tighten to 80 newton metres.", "No citation")]
    [InlineData("Tighten to 80 newton metres [S7].", "not retrieved")]
    [InlineData("Tighten to 90 newton metres [S1].", "number 90")]
    [InlineData("Tighten to 8 newton metres [S1].", "number 8")]
    [InlineData("Staff get 25 days [S1].", "number 25")] // right fact, wrong source
    [InlineData("It says \"use a hammer\" [S1].", "quote")]
    public void Flags_unsupported_answers(string answer, string expected) => Assert.Contains(Check(answer), p => p.Contains(expected));
}
