using LocalRag.Application;
using LocalRag.Application.Evaluation;
using Xunit;

namespace LocalRag.Tests;

public class EvaluationTests
{
    private static readonly Evidence A = new("a.md", "alpha  fact"), B = new("b.md", "beta fact");
    private static (string, string)[] Ranked(params string[] items) => [.. items.Select(i => ($"/docs/{i[0]}.md", i[2..]))];

    [Fact]
    public void Perfect_ranking_scores_one()
    {
        var s = Metrics.Score([A, B], Ranked("a:the Alpha fact here", "b:beta fact"));
        Assert.Equal(new RetrievalScore(1, 1, 1, 1), s);
    }

    [Fact]
    public void Later_and_missing_evidence_scores_lower()
    {
        var s = Metrics.Score([A, B], Ranked("c:other", "a:alpha fact"));
        Assert.Equal(0.5, s.Recall5);
        Assert.Equal(0.5, s.ReciprocalRank);
        Assert.Equal((1 / Math.Log2(3)) / (1 + 1 / Math.Log2(3)), s.Ndcg10, 6);
    }

    [Fact]
    public void Recall_respects_the_cutoff()
    {
        var s = Metrics.Score([A], Ranked([.. Enumerable.Repeat("c:other", 11), "a:alpha fact"]));
        Assert.Equal((0, 1, 0), (s.Recall5, s.Recall20, s.Ndcg10));
    }

    [Fact]
    public void One_passage_with_both_facts_is_a_perfect_result() =>
        Assert.Equal(1, Metrics.Score([A, new("a.md", "second")], Ranked("a:alpha fact and second")).Ndcg10);

    [Fact]
    public void The_right_words_in_the_wrong_file_do_not_count() =>
        Assert.Equal(0, Metrics.Score([A], Ranked("b:alpha fact")).Recall20);

    [Theory]
    [InlineData("It costs 2,480 euros [S1].", "2480", true)]
    [InlineData("It takes six months [S1].", "6 months|six months", true)]
    [InlineData("See source [S14].", "14", false)]  // a citation label is not a fact
    [InlineData("It is 114 characters.", "14", false)]
    [InlineData("It is 5.4 euros.", "5", false)]
    [InlineData("The KG-50 does.", "kg-50", true)]
    [InlineData("It is 8 km/h.", "8 km/h", true)]
    public void Finds_required_facts(string answer, string fact, bool expected) => Assert.Equal(expected, Metrics.HasFacts(answer, [fact]));

    [Fact]
    public async Task Question_sets_survive_saving()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var set = new EvalSet("work", [new EvalQuestion { Id = "q1", Type = QuestionType.FollowUp, Question = "Why?", History = [new("a", "b")], Evidence = [A], MustContain = ["x"], Approved = true }]);
            await set.SaveAsync(path, TestContext.Current.CancellationToken);
            var loaded = await EvalSet.LoadAsync(path, TestContext.Current.CancellationToken);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(set, EvalSet.Json), System.Text.Json.JsonSerializer.Serialize(loaded, EvalSet.Json));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
        finally { File.Delete(path); }
    }
}
