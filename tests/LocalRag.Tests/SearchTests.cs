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
    [InlineData("""{"results":[{"index":1,"relevance_score":0.9},{"index":0,"relevance_score":0.1}]}""", true)]
    [InlineData("""{"results":[{"index":1,"relevance_score":0.9}]}""", false)]
    [InlineData("""{"results":[{"index":1,"relevance_score":0.9},{"index":1,"relevance_score":0.1}]}""", false)]
    [InlineData("""{"results":[{"index":0,"relevance_score":0.9},{"index":7,"relevance_score":0.1}]}""", false)]
    public async Task Reranker_output_is_checked(string json, bool valid)
    {
        var reranker = new LlamaReranker(new HttpClient(new Canned(json)), new Uri("http://127.0.0.1:1/v1/rerank"));
        var call = reranker.ScoreAsync("q", ["a", "b"], TestContext.Current.CancellationToken);
        if (valid) { var scores = await call; Assert.Equal([0.1f, 0.9f], scores); }
        else await Assert.ThrowsAsync<RagException>(() => call);
    }

    private sealed class Canned(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
    }
}
