using System.Net;
using LocalRag.Application;
using LocalRag.Infrastructure;
using Xunit;

namespace LocalRag.Tests;

public class SearchTests
{
    private static float Match(string document, string query)
    {
        var d = KeywordEncoder.Document(document);
        var q = KeywordEncoder.Query(query);
        return q.Words.Sum(w => Array.IndexOf(d.Words, w) is >= 0 and var i ? d.Weights[i] : 0);
    }

    [Theory]
    [InlineData("Replace the HX-4002 valve", "hx-4002")]
    [InlineData("Replace the HX-4002 valve", "4002")]
    [InlineData("Tighten the base bolts", "bolt")]
    [InlineData("Batteries are stored dry", "battery")]
    [InlineData("It was installed on Monday", "installing")]
    [InlineData("Ask Jörg Müller", "muller")]
    [InlineData("The limit is 2.5 percent", "2.5")]
    [InlineData("Die Prüfung erfolgt jährlich", "prüfung")]
    public void Finds_words_in_other_forms(string document, string query) => Assert.True(Match(document, query) > 0);

    [Theory]
    [InlineData("Replace the HX-4002 valve", "HX-4003")] // only the "HX" part matches
    [InlineData("Replace the SP-7103 belt", "SP-9999")]
    public void A_wrong_code_matches_less_than_the_right_one(string document, string wrong) =>
        Assert.True(Match(document, wrong) < Match(document, document.Split(' ')[2]));

    [Fact]
    public void Question_words_are_ignored() => Assert.Empty(KeywordEncoder.Query("What is it and how do I do that?").Words);

    [Fact]
    public void Word_ids_are_stable_sorted_and_unique()
    {
        // Stored in the index. If this changes, KeywordEncoder.Version must change too.
        Assert.Equal([0x4F9F2CABu], KeywordEncoder.Query("hello").Words); // FNV-1a of "hello"
        var words = KeywordEncoder.Document("zeta alpha beta alpha").Words;
        Assert.Equal(words.Order().Distinct(), words);
        Assert.Equal(words, KeywordEncoder.Document("zeta alpha beta alpha").Words);
    }

    [Fact]
    public void Text_without_words_gives_an_empty_vector() => Assert.Empty(KeywordEncoder.Document(" -- !! ").Words);

    [Fact]
    public void Fusion_prefers_items_found_by_both()
    {
        Assert.Equal(["b", "a", "c"], Fusion.Combine<string>([["a", "b"], ["b", "c"]], 10));
        Assert.Equal(["a", "b"], Fusion.Combine<string>([["a", "b", "c"], []], 2));
    }

    [Theory]
    [InlineData("""{"results":[{"index":1,"relevance_score":5.3},{"index":0,"relevance_score":-11}]}""", true)]
    [InlineData("""{"results":[{"index":1,"relevance_score":0.9}]}""", false)]
    [InlineData("""{"results":[{"index":1,"relevance_score":0.9},{"index":1,"relevance_score":0.1}]}""", false)]
    [InlineData("""{"results":[{"index":0,"relevance_score":0.9},{"index":7,"relevance_score":0.1}]}""", false)]
    public async Task Reranker_output_is_checked(string json, bool valid)
    {
        var reranker = new LlamaReranker(new HttpClient(new Canned(json)), new Uri("http://127.0.0.1:1/v1/rerank"));
        var call = reranker.ScoreAsync("q", ["a", "b"], TestContext.Current.CancellationToken);
        if (valid) { var scores = await call; Assert.Equal(0.0000167, scores[0], 6); Assert.Equal(0.995, scores[1], 3); }
        else await Assert.ThrowsAsync<RagException>(() => call);
    }

    private sealed class Canned(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
    }

    [Fact]
    public void Long_passages_stop_at_the_usual_amount_unless_they_cover_another_part_of_the_question()
    {
        var options = new RagOptions { UsualContextTokens = 1500, ContextTokens = 2500, MaxSectionTokens = 1000 };
        Assert.Equal(["A-100", "A-200"], Codes("What did A-100 cost?"));
        Assert.Equal(["A-100", "A-200", "A-400"], Codes("Compare the cost of A-100 and A-400")); // A-300 adds nothing
        Assert.Equal(["A-100", "A-200", "A-300"], Codes("Compare the cost of A-100, A-300, and A-400")); // the hard limit stays

        // A short passage does not slip into the gap that a longer, better one left.
        Assert.Equal(["A-100", "A-200"], AskService.SelectPassages([Hit("A-100"), Hit("A-200"), Hit("A-300"), Hit("B-500", 50)], options, "What did A-100 cost?").Select(p => p.Text[..5]));

        List<string> Codes(string question) => [.. AskService.SelectPassages([.. new[] { "A-100", "A-200", "A-300", "A-400" }.Select(c => Hit(c))], options, question).Select(p => p.Text[..5])];
        static RankedChunk Hit(string code, int tokens = 700)
        {
            var section = new Domain.Section { HeadingPath = "Report", Text = $"{code} cost 5 euros", TokenCount = tokens };
            return new(new Domain.Chunk { Text = section.Text, TokenCount = tokens, SectionId = section.Id }, section, "Reports", "/r.md", 0.9f);
        }
    }
}
