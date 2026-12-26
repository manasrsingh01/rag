using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace LocalRag.Application.Evaluation;

public sealed record QuestionResult(string Id, QuestionType Type, RetrievalScore? Retrieval, bool EvidenceInContext, float TopScore, string SearchedFor,
    string? Answer, bool Refused, bool? FactsCorrect, bool? JudgedCorrect, int? UnsupportedClaims, double? CitationPrecision, int Flags, long RetrievalMs, long? FirstTokenMs, long TotalMs,
    bool Revised = false)
{
    /// <summary>The fact check decides when there is one, because it is exact. Otherwise the judge does.</summary>
    public bool? Correct => Type == QuestionType.Unanswerable ? (Answer is null ? null : Refused) : FactsCorrect ?? JudgedCorrect;
}
public sealed record EvalRun(DateTimeOffset At, string Set, string ChatModel, string Embedder, double MinScore, IReadOnlyList<QuestionResult> Results);
public sealed record EmbedderResult(string Name, int Dimensions, int Chunks, RetrievalScore Average, IReadOnlyList<(string Id, RetrievalScore Score)> Questions, double IndexSeconds, double QueryMedianMs);

public sealed class Evaluator(AskService ask, LibraryService library, IDbContextFactory<RagDbContext> factory, IChatClient chat, IEmbedderFactory embedders, AnswerVerifier verifier, IOptions<RagOptions> options)
{
    private readonly RagOptions _options = options.Value;

    public async Task<EvalRun> RunAsync(string name, EvalSet set, bool retrievalOnly, bool judge, IProgress<int>? progress, CancellationToken ct)
    {
        var index = await library.ActiveIndexAsync(ct);
        var results = new List<QuestionResult>();
        foreach (var q in set.Questions.Where(q => q.Approved))
        {
            results.Add(await EvaluateAsync(q, set.Collection, retrievalOnly, judge, ct));
            progress?.Report(results.Count);
        }
        return new EvalRun(DateTimeOffset.UtcNow, name, _options.ChatModel, index.Embedder, _options.MinScore, results);
    }

    private async Task<QuestionResult> EvaluateAsync(EvalQuestion q, string collection, bool retrievalOnly, bool judge, CancellationToken ct)
    {
        var search = await ask.RewriteAsync(q.Question, q.History, ct);
        var watch = Stopwatch.StartNew();
        var ranked = await ask.RankAsync(search, collection, ct);
        var retrievalMs = watch.ElapsedMilliseconds;
        var score = q.Evidence.Count == 0 ? null : Metrics.Score(q.Evidence, [.. ranked.Select(r => (r.Path, r.Chunk.Text))]);

        AnswerDone? done = null;
        var empty = false;
        if (!retrievalOnly)
            try { await foreach (var item in ask.AskAsync(q.Question, collection, q.History, ct)) done = item as AnswerDone ?? done; }
            catch (RagException e) when (e.Code == "answer_empty") { empty = true; } // scored as wrong, so one such answer does not end the run
        var passages = done?.Retrieved ?? await ask.RetrieveAsync(search, collection, ct);
        var inContext = q.Evidence.Count > 0 && q.Evidence.All(e => passages.Any(p => Metrics.Contains(e, p.Path, p.Text)));

        bool? facts = null, judged = null;
        int? unsupported = null;
        double? precision = null;
        if (done is not null)
        {
            if (q.Type != QuestionType.Unanswerable)
            {
                if (q.MustContain.Count > 0) facts = !done.Refused && Metrics.HasFacts(done.Answer, q.MustContain);
                if (judge && q.Expected.Length > 0) judged = !done.Refused && await JudgeAsync(search, q.Expected, done.Answer, ct);
            }
            if (!done.Refused)
            {
                if (done.Cited.Count > 0 && q.Evidence.Count > 0)
                    precision = done.Cited.Count(p => q.Evidence.Any(e => Metrics.Contains(e, p.Path, p.Text))) / (double)done.Cited.Count;
                if (judge) unsupported = await UnsupportedAsync(done, ct);
            }
        }
        if (empty && q.Type != QuestionType.Unanswerable)
            (facts, judged) = (q.MustContain.Count > 0 ? false : null, judge && q.Expected.Length > 0 ? false : null);
        return new(q.Id, q.Type, score, inContext, ranked.FirstOrDefault()?.Score ?? 0, search, empty ? "" : done?.Answer, done?.Refused ?? false, facts, judged, unsupported, precision,
            done?.Problems.Count ?? 0, done?.RetrievalMs ?? retrievalMs, done?.FirstTokenMs, done?.TotalMs ?? retrievalMs, done?.Revised ?? false);
    }

    private sealed record Verdict(bool SameFacts);

    private async Task<bool> JudgeAsync(string question, string expected, string answer, CancellationToken ct) =>
        (await AskJsonAsync<Verdict>("You grade answers. sameFacts is true only if the answer gives every fact in the reference and contradicts none of them. Extra correct detail is fine. Wording does not matter.",
            $"QUESTION\n{question}\n\nREFERENCE\n{expected}\n\nANSWER TO GRADE\n{answer}", ct))?.SameFacts ?? false;

    /// <summary>The same check that the app shows below each answer.</summary>
    private async Task<int?> UnsupportedAsync(AnswerDone done, CancellationToken ct) =>
        (await verifier.CheckAsync(done.Answer, [.. (done.Cited.Count > 0 ? done.Cited : done.Retrieved).Select(p => (p.Label, AnswerVerifier.Dated(p.Title, p.Changed), p.HeadingPath, p.Text))], ct))?.Count(c => !c.Supported);

    /// <summary>Tests the support check itself: each correct answer is graded again with one number changed. The check should object.</summary>
    public async Task<(int Caught, int Total)> CheckJudgeAsync(EvalSet set, int limit, CancellationToken ct)
    {
        int caught = 0, total = 0;
        foreach (var q in set.Questions.Where(q => q.Approved && q.Evidence.Count > 0))
        {
            if (total == limit) break;
            AnswerDone? done = null;
            await foreach (var item in ask.AskAsync(q.Question, set.Collection, q.History, ct)) done = item as AnswerDone ?? done;
            if (done is null || done.Refused) continue;
            var changed = System.Text.RegularExpressions.Regex.Replace(done.Answer, @"(?<![\w\[.,-])\d{1,3}(?![\w\].,-]*\])(?!\w)", m => (int.Parse(m.Value) + 3).ToString(), System.Text.RegularExpressions.RegexOptions.None);
            if (changed == done.Answer) continue;
            total++;
            if (await UnsupportedAsync(done with { Answer = changed }, ct) > 0) caught++;
        }
        return (caught, total);
    }

    private async Task<T?> AskJsonAsync<T>(string system, string user, CancellationToken ct) where T : class
    {
        var response = await chat.GetResponseAsync([new(ChatRole.System, system), new(ChatRole.User, user)],
            new ChatOptions { ModelId = _options.ChatModel, Temperature = 0, MaxOutputTokens = 900, ResponseFormat = ChatResponseFormat.ForJsonSchema<T>(EvalSet.Json) }, ct);
        try { return JsonSerializer.Deserialize<T>(response.Text, EvalSet.Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Compares embedding models with an exact in-memory search, beside the live index. Large libraries are sampled:
    /// every passage that holds evidence, plus random others up to the limit.
    /// </summary>
    public async IAsyncEnumerable<EmbedderResult> CompareEmbeddersAsync(EvalSet set, int maxChunks, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var questions = set.Questions.Where(q => q.Approved && q.Evidence.Count > 0).ToList();
        var searches = new List<string>();
        foreach (var q in questions) searches.Add(await ask.RewriteAsync(q.Question, q.History, ct)); // the same text for every model

        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await (from c in db.Chunks.AsNoTracking()
                          join s in db.Sections on c.SectionId equals s.Id
                          join d in db.Documents on (Guid?)c.GenerationId equals d.ActiveGenerationId
                          join o in db.Sources on (Guid?)d.Id equals o.DocumentId
                          join k in db.Collections on o.CollectionId equals k.Id
                          where k.Name == set.Collection
                          select new { c.Id, c.Text, s.HeadingPath, d.Title, o.Path }).ToListAsync(ct);
        var evidence = questions.SelectMany(q => q.Evidence).ToList();
        var random = new Random(7);
        var corpus = rows.DistinctBy(r => r.Id).Select(r => (Row: r, Needed: evidence.Any(e => Metrics.Contains(e, r.Path, r.Text)), Key: random.Next()))
            .OrderByDescending(r => r.Needed).ThenBy(r => r.Key).Take(maxChunks).Select(r => r.Row).ToList();
        if (corpus.Count == 0) throw new RagException("unknown_collection");

        foreach (var profile in _options.Embedders)
        {
            var embedder = embedders.Create(profile.Port);
            await embedder.GenerateVectorAsync("warm up", cancellationToken: ct);
            var watch = Stopwatch.StartNew();
            var matrix = new List<float[]>(corpus.Count);
            foreach (var batch in corpus.Chunk(_options.EmbeddingBatch))
                matrix.AddRange((await embedder.GenerateAsync(batch.Select(r => JobProcessor.EmbeddingText(r.Title, r.HeadingPath, r.Text)), cancellationToken: ct)).Select(e => e.Vector.ToArray()));
            var indexSeconds = watch.Elapsed.TotalSeconds;

            var scores = new List<(string, RetrievalScore)>();
            var times = new List<long>();
            for (var i = 0; i < questions.Count; i++)
            {
                watch.Restart();
                var query = (await embedder.GenerateVectorAsync(profile.QueryPrefix + searches[i], cancellationToken: ct)).ToArray();
                times.Add(watch.ElapsedMilliseconds);
                var top = matrix.Select((v, n) => (Score: Cosine(v, query), Index: n)).OrderByDescending(x => x.Score).Take(20);
                scores.Add((questions[i].Id, Metrics.Score(questions[i].Evidence, [.. top.Select(x => (corpus[x.Index].Path, corpus[x.Index].Text))])));
            }
            yield return new(profile.Name, matrix[0].Length, corpus.Count, Average(scores.Select(s => s.Item2)), scores, indexSeconds, Metrics.Percentile(times, 0.5));
        }
    }

    internal static float Cosine(float[] a, float[] b)
    {
        float dot = 0, x = 0, y = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; x += a[i] * a[i]; y += b[i] * b[i]; }
        return dot / MathF.Sqrt(x * y);
    }

    public static RetrievalScore Average(IEnumerable<RetrievalScore> scores)
    {
        var all = scores.ToList();
        return all.Count == 0 ? new(0, 0, 0, 0) : new(all.Average(s => s.Recall5), all.Average(s => s.Recall20), all.Average(s => s.ReciprocalRank), all.Average(s => s.Ndcg10));
    }
}
