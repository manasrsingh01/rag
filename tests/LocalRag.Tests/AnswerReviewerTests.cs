using LocalRag.Application;
using Microsoft.Extensions.AI;
using Xunit;

namespace LocalRag.Tests;

public class AnswerReviewerTests
{
    /// <summary>Answers the claim check with the next verdict and a rewrite request with the next rewrite.</summary>
    private sealed class Model(Queue<string> verdicts, Queue<string> rewrites) : IChatClient
    {
        public List<string> Rewrites = [];
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
        {
            var check = options?.ResponseFormat is ChatResponseFormatJson;
            if (!check) Rewrites.Add(messages.Last().Text);
            var text = check ? verdicts.Dequeue() : rewrites.Dequeue();
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { FinishReason = ChatFinishReason.Stop });
        }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
        public object? GetService(Type type, object? key = null) => null;
        public void Dispose() { }
    }

    private static readonly Passage[] Sources = [new("S1", "Pump manual", "pump.pdf", "Pressure", 1, 1, "The pump needs 40 bar.", 6, 0.9f)];
    private static string Verdict(params (string Text, bool Supported)[] claims) =>
        System.Text.Json.JsonSerializer.Serialize(new { items = claims.Select(c => new { text = c.Text, supportingWords = c.Supported ? c.Text : "none", supported = c.Supported }) });

    private static async Task<(Reviewed Result, Model Model)> Review(string answer, string[] verdicts, string[] rewrites)
    {
        var model = new Model(new(verdicts), new(rewrites));
        var options = Microsoft.Extensions.Options.Options.Create(new RagOptions());
        var reviewer = new AnswerReviewer(model, new AnswerVerifier(model, options), options);
        var result = await reviewer.ReviewAsync(answer, "What pressure does the pump need?", Sources, false, TestContext.Current.CancellationToken);
        return (result, model);
    }

    [Fact]
    public async Task A_clean_answer_is_kept_without_a_rewrite()
    {
        var (result, model) = await Review("It needs 40 bar [S1].", [Verdict(("It needs 40 bar", true))], []);
        Assert.Equal("It needs 40 bar [S1].", result.Answer);
        Assert.False(result.Revised);
        Assert.Empty(model.Rewrites);
    }

    [Fact]
    public async Task An_unsupported_statement_is_rewritten_and_the_better_rewrite_kept()
    {
        var (result, model) = await Review("It needs 40 bar [S1]. It runs on diesel [S1].",
            [Verdict(("It needs 40 bar", true), ("It runs on diesel", false)), Verdict(("It needs 40 bar", true))],
            ["It needs 40 bar [S1]."]);
        Assert.True(result.Revised);
        Assert.Equal("It needs 40 bar [S1].", result.Answer);
        Assert.Contains("Not supported by the sources: \"It runs on diesel\"", model.Rewrites.Single());
    }

    [Fact]
    public async Task A_rewrite_that_is_not_better_is_dropped()
    {
        var (result, _) = await Review("It runs on diesel [S1].",
            [Verdict(("It runs on diesel", false)), Verdict(("It runs on petrol", false))],
            ["It runs on petrol [S1]."]);
        Assert.False(result.Revised);
        Assert.Equal("It runs on diesel [S1].", result.Answer);
    }

    [Fact]
    public async Task A_refusal_cannot_replace_an_answer_with_support()
    {
        var (result, _) = await Review("It needs 40 bar [S1]. It runs on diesel [S1].",
            [Verdict(("It needs 40 bar", true), ("It runs on diesel", false))],
            [AskService.Refusal]);
        Assert.False(result.Revised);
        Assert.False(result.Refused);
    }
}
