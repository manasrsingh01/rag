using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace LocalRag.Application;

/// <summary>What the checks found in one answer: problems found by code, and the model's verdict on each statement.</summary>
/// <param name="Claims">Null when the model gave no usable verdict; the code checks still count then.</param>
public sealed record Review(IReadOnlyList<string> Problems, IReadOnlyList<CheckedClaim>? Claims)
{
    public IEnumerable<CheckedClaim> Unsupported => Claims?.Where(c => !c.Supported) ?? [];
    public int Count => Problems.Count + Unsupported.Count();
    /// <summary>True unless the model checked the answer and found no statement backed by the sources.</summary>
    public bool AnySupported => Claims is null || Claims.Any(c => c.Supported);
}

/// <param name="Revised">True when a rewrite replaced the first answer.</param>
public sealed record Reviewed(string Answer, bool Refused, Review Review, bool Revised);

/// <summary>
/// Reviews every answer before it is final. Code checks citations, numbers and quotes; the model checks each statement
/// against the sources. If either finds a problem, the model rewrites the answer once with the problems in hand. The
/// rewrite is checked the same way and kept only if fewer problems remain, so a review never makes an answer worse by
/// its own count. A rewrite that refuses is kept only when nothing in the first answer was backed by the sources.
/// </summary>
public sealed class AnswerReviewer(IChatClient chat, AnswerVerifier verifier, IOptions<RagOptions> options)
{
    private const string ReviseInstructions = """

        You are now correcting a draft answer that a check found problems in. Rewrite it so that every statement is
        stated in the cited source, with the source's own numbers and words. Remove a statement that no source supports
        instead of guessing. Keep everything in the draft that was right. Reply with the corrected answer only.
        """;

    public bool Enabled => options.Value.ReviewAnswers;

    public async Task<Review> CheckAsync(string answer, string question, IReadOnlyList<Passage> passages, bool cutOff, CancellationToken ct)
    {
        var problems = CitationChecker.Check(answer, question, passages).ToList();
        if (cutOff) problems.Add("The answer was cut off at the length limit.");
        var labels = CitationChecker.Labels(answer).ToHashSet();
        var cited = passages.Where(p => labels.Contains(p.Label)).ToList();
        var claims = await verifier.CheckAsync(answer, [.. (cited.Count > 0 ? cited : passages).Select(p => (p.Label, AnswerVerifier.Dated(p.Title, p.Changed), p.HeadingPath, p.Text))], ct);
        return new(problems, claims);
    }

    /// <summary>Checks the answer and, if needed, tries one rewrite. Refusals are not reviewed: there is nothing to check.</summary>
    public async Task<Reviewed> ReviewAsync(string answer, string question, IReadOnlyList<Passage> passages, bool cutOff, CancellationToken ct)
    {
        using var timing = Telemetry.Answer("review");
        var first = await CheckAsync(answer, question, passages, cutOff, ct);
        if (first.Count == 0) return new(answer, false, first, false);
        var rewrite = await ReviseAsync(answer, question, passages, first, ct);
        if (rewrite is null) return new(answer, false, first, false);
        if (rewrite.StartsWith(AskService.Refusal, StringComparison.OrdinalIgnoreCase))
            return first.AnySupported ? new(answer, false, first, false) : new(AskService.Refusal, true, new([], []), true);
        var second = await CheckAsync(rewrite, question, passages, false, ct);
        return second.Count < first.Count ? new(rewrite, false, second, true) : new(answer, false, first, false);
    }

    /// <returns>The rewrite, or null when the model gave none or ran out of room.</returns>
    private async Task<string?> ReviseAsync(string answer, string question, IReadOnlyList<Passage> passages, Review review, CancellationToken ct)
    {
        var found = review.Problems.Concat(review.Unsupported.Select(c => $"Not supported by the sources: \"{c.Text}\""));
        var response = await chat.GetResponseAsync(
        [
            new(ChatRole.System, AskService.Instructions + ReviseInstructions),
            new(ChatRole.User, $"{AskService.Prompt(question, passages)}\n\nDRAFT ANSWER\n{answer}\n\nPROBLEMS FOUND\n{string.Join("\n", found.Select(f => $"- {f}"))}"),
        ], new ChatOptions { ModelId = options.Value.ChatModel, Temperature = options.Value.AnswerTemperature, MaxOutputTokens = options.Value.MaxAnswerTokens }, ct);
        var text = response.Text.Trim();
        return response.FinishReason == ChatFinishReason.Length || text.Length == 0 ? null : text;
    }
}
