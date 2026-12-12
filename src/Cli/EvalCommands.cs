using System.CommandLine;
using System.Text.Json;
using LocalRag.Application;
using LocalRag.Application.Evaluation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// "rag eval ...". The screen shows only totals and question IDs, so it can be shared.
/// Questions and answers stay in files in the library's eval folder.
/// </summary>
internal static class EvalCommands
{
    public static Command Create(IServiceProvider services, Func<Func<Task<int>>, Task<int>> run)
    {
        var options = services.GetRequiredService<IOptions<RagOptions>>().Value;
        var set = new Option<string>("--set", "-s") { Description = "Name of the question set, or a path to a .json file", DefaultValueFactory = _ => "mine" };
        string PathOf(string name) => name.EndsWith(".json", StringComparison.Ordinal) ? Path.GetFullPath(name) : Path.Combine(options.EvalPath, name + ".json");

        var collection = new Option<string>("--collection", "-c") { DefaultValueFactory = _ => "default" };
        var count = new Option<int>("--count", "-n") { DefaultValueFactory = _ => 60 };
        var draft = new Command("draft", "Write draft questions from your documents with the local model") { set, collection, count };
        draft.SetAction((r, ct) => run(async () =>
        {
            var path = PathOf(r.GetValue(set)!);
            var old = File.Exists(path) ? await EvalSet.LoadAsync(path, ct) : new EvalSet(r.GetValue(collection)!, []);
            if (old.Collection != r.GetValue(collection)) { Console.Error.WriteLine($"Error: this set is for the collection \"{old.Collection}\"."); return 1; }
            var questions = old.Questions.ToList();
            var next = questions.Count;
            await foreach (var q in services.GetRequiredService<QuestionDrafter>().DraftAsync(old.Collection, r.GetValue(count), seed: next + 1, ct))
            {
                questions.Add(q with { Id = $"q{++next:000}" });
                await (old with { Questions = questions }).SaveAsync(path, ct); // an interrupted run keeps what it made
                Console.Write($"\r{next - old.Questions.Count} drafted ");
            }
            Console.WriteLine($"\nNext: ./rag eval review{(r.GetValue(set) == "mine" ? "" : $" -s {r.GetValue(set)}")}");
            return 0;
        }));

        var review = new Command("review", "Check draft questions one at a time") { set };
        review.SetAction((r, ct) => run(() => ReviewAsync(PathOf(r.GetValue(set)!), ct)));

        var retrievalOnly = new Option<bool>("--retrieval-only") { Description = "Skip answers. Much faster." };
        var judge = new Option<bool>("--judge") { Description = "Also grade answers with the local model" };
        var baseline = new Option<string?>("--baseline") { Description = "A result file to compare with. Fails if scores drop by more than 2 points." };
        var runCommand = new Command("run", "Measure search and answer quality") { set, retrievalOnly, judge, baseline };
        runCommand.SetAction((r, ct) => run(async () =>
        {
            var path = PathOf(r.GetValue(set)!);
            var questions = await EvalSet.LoadAsync(path, ct);
            var total = questions.Questions.Count(q => q.Approved);
            if (total == 0) { Console.Error.WriteLine("No approved questions. Run './rag eval review' first."); return 1; }
            var progress = new InlineProgress(n => { if (!Console.IsErrorRedirected) Console.Error.Write($"\r{n}/{total} "); });
            var result = await services.GetRequiredService<Evaluator>().RunAsync(Path.GetFileNameWithoutExtension(path), questions, r.GetValue(retrievalOnly), r.GetValue(judge), progress, ct);
            Console.Error.WriteLine();
            Print(result);
            var file = Path.Combine(options.EvalPath, "results", $"{result.Set}-{result.At:yyyyMMdd-HHmmss}.json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result, EvalSet.Json), ct);
            Console.WriteLine($"\nDetails (contain document text): {file}");
            if (r.GetValue(baseline) is not { } before) return 0;
            return Compare(JsonSerializer.Deserialize<EvalRun>(await File.ReadAllTextAsync(before, ct), EvalSet.Json)!, result);
        }));

        var max = new Option<int>("--max-passages") { Description = "Sample large libraries down to this many passages", DefaultValueFactory = _ => 5000 };
        var embedders = new Command("embedders", "Compare embedding models without changing your library") { set, max };
        embedders.SetAction((r, ct) => run(async () =>
        {
            var questions = await EvalSet.LoadAsync(PathOf(r.GetValue(set)!), ct);
            Console.WriteLine($"{"Model",-12} {"Recall@5",9} {"Recall@20",10} {"MRR",6} {"nDCG@10",8} {"Passages/s",11} {"Query ms",9}");
            EmbedderResult? first = null;
            await foreach (var e in services.GetRequiredService<Evaluator>().CompareEmbeddersAsync(questions, r.GetValue(max), ct))
            {
                Console.WriteLine($"{e.Name,-12} {e.Average.Recall5,9:P1} {e.Average.Recall20,10:P1} {e.Average.ReciprocalRank,6:F3} {e.Average.Ndcg10,8:F3} {e.Chunks / e.IndexSeconds,11:F0} {e.QueryMedianMs,9:F0}");
                if (first is null) { first = e; continue; }
                var pairs = e.Questions.Zip(first.Questions, (a, b) => a.Score.Ndcg10 - b.Score.Ndcg10).ToList();
                var (low, high) = Bootstrap(pairs);
                Console.WriteLine($"{"",-12} better on {pairs.Count(d => d > 0.001)}, worse on {pairs.Count(d => d < -0.001)} of {pairs.Count}; nDCG difference {pairs.Average():+0.000;-0.000} (95% range {low:+0.000;-0.000} to {high:+0.000;-0.000})");
            }
            return 0;
        }));

        var sets = new Option<string[]>("--set", "-s") { Description = "One or more question sets", AllowMultipleArgumentsPerToken = true, DefaultValueFactory = _ => ["mine"] };
        var sizes = new Option<int[]>("--sizes") { Description = "Passage sizes in tokens", AllowMultipleArgumentsPerToken = true, DefaultValueFactory = _ => [options.ChunkTokens] };
        var noRerank = new Option<bool>("--no-rerank") { Description = "Skip the rerankers. Much faster." };
        var search = new Command("search", "Compare search methods and passage sizes without changing your library") { sets, sizes, noRerank };
        search.SetAction((r, ct) => run(async () =>
        {
            var loaded = new List<(string, EvalSet)>();
            foreach (var name in r.GetValue(sets)!) loaded.Add((Path.GetFileNameWithoutExtension(name), await EvalSet.LoadAsync(PathOf(name), ct)));
            var all = new List<SearchResult>();
            await foreach (var result in services.GetRequiredService<SearchComparison>().RunAsync(loaded, r.GetValue(sizes)!, !r.GetValue(noRerank), s => Console.Error.WriteLine($"  {s}"), ct)) all.Add(result);
            foreach (var (name, _) in loaded)
            {
                var first = all[0].Scores.Where(s => s.Set == name).ToList();
                Console.WriteLine($"\n{name} ({first.Count} questions with evidence)\n{"Size",5} {"Method",-16} {"Recall@5",9} {"Recall@20",10} {"MRR",6} {"nDCG@10",8} {"In context",11}   nDCG against the first row (95% range)");
                foreach (var result in all)
                {
                    var scores = result.Scores.Where(s => s.Set == name).ToList();
                    var a = Evaluator.Average(scores.Select(s => s.Retrieval));
                    var (low, high) = Bootstrap([.. scores.Zip(first, (x, y) => x.Retrieval.Ndcg10 - y.Retrieval.Ndcg10)]);
                    Console.WriteLine($"{result.ChunkTokens,5} {result.Method,-16} {a.Recall5,9:P1} {a.Recall20,10:P1} {a.ReciprocalRank,6:F3} {a.Ndcg10,8:F3} {scores.Average(s => s.InContext ? 1.0 : 0),11:P1}   {a.Ndcg10 - Evaluator.Average(first.Select(s => s.Retrieval)).Ndcg10:+0.000;-0.000;0.000} ({low:+0.000;-0.000;0.000} to {high:+0.000;-0.000;0.000})");
                }
            }
            Console.WriteLine();
            foreach (var group in all.GroupBy(x => x.ChunkTokens)) Line($"{group.Key} tokens", $"{group.First().Chunks} passages");
            foreach (var result in all.Where(x => x.TopScores.Count > 0))
            {
                var yes = result.TopScores.Where(t => t.Answerable).Select(t => t.Score).Order().ToList();
                var no = result.TopScores.Where(t => !t.Answerable).Select(t => t.Score).Order().ToList();
                Line($"{result.ChunkTokens} {result.Method}", $"{result.ScoredPerSecond:F0} passages/s; best score answerable {yes[0]:F2} to {yes[^1]:F2} (5% below {yes[yes.Count / 20]:F2})" + (no.Count == 0 ? "" : $"; unanswerable {no[0]:F2} to {no[^1]:F2}"));
            }
            var file = Path.Combine(options.EvalPath, "results", $"search-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(all.Select(x => new { x.ChunkTokens, x.Chunks, x.Method, x.Scores }), EvalSet.Json), ct);
            return 0;
        }));

        var checkJudge = new Command("check-judge", "Test whether the local judge notices wrong numbers") { set };
        checkJudge.SetAction((r, ct) => run(async () =>
        {
            var (caught, total) = await services.GetRequiredService<Evaluator>().CheckJudgeAsync(await EvalSet.LoadAsync(PathOf(r.GetValue(set)!), ct), 20, ct);
            Console.WriteLine($"The judge noticed {caught} of {total} answers with a changed number.");
            return 0;
        }));

        return new Command("eval", "Measure quality with your own questions") { draft, review, runCommand, embedders, search, checkJudge };
    }

    private static async Task<int> ReviewAsync(string path, CancellationToken ct)
    {
        var set = await EvalSet.LoadAsync(path, ct);
        var questions = set.Questions.ToList();
        Console.WriteLine("a = approve, e = correct the answer, d = delete, s = skip, q = save and quit\n");
        for (var i = 0; i < questions.Count; i++)
        {
            var q = questions[i];
            if (q.Approved) continue;
            Console.WriteLine($"--- {q.Id} ({q.Type}), {questions.Count(x => x.Approved)} approved, {questions.Count(x => !x.Approved)} left");
            foreach (var turn in q.History) Console.WriteLine($"Earlier question: {turn.Question}\nEarlier answer:   {turn.Answer}");
            Console.WriteLine($"Question: {q.Question}\nAnswer:   {(q.Type == QuestionType.Unanswerable ? "(your documents should NOT answer this)" : q.Expected)}");
            foreach (var e in q.Evidence) Console.WriteLine($"Found in: {e.File}\n          \"{e.Quote}\"");
            Console.Write("> ");
            switch (Console.ReadLine()?.Trim().ToLowerInvariant())
            {
                case "a": questions[i] = q with { Approved = true }; break;
                case "e":
                    Console.Write("Correct answer: ");
                    if (Console.ReadLine()?.Trim() is { Length: > 0 } text) questions[i] = q with { Expected = text, MustContain = [], Approved = true };
                    break;
                case "d": questions.RemoveAt(i--); break;
                case "q" or null: i = questions.Count; break;
            }
            await (set with { Questions = questions }).SaveAsync(path, ct);
            Console.WriteLine();
        }
        Console.WriteLine($"{questions.Count(q => q.Approved)} approved. Next: ./rag eval run --judge");
        return 0;
    }

    private static void Print(EvalRun run)
    {
        Console.WriteLine($"{"Type",-14} {"Count",5} {"Recall@5",9} {"Recall@20",10} {"MRR",6} {"nDCG@10",8} {"In context",11} {"Correct",8}");
        foreach (var group in run.Results.GroupBy(r => r.Type).OrderBy(g => g.Key)) Row(group.Key.ToString(), [.. group]);
        Row("All", run.Results);

        var answered = run.Results.Where(r => r.Answer is not null).ToList();
        if (answered.Count > 0)
        {
            var answerable = answered.Where(r => r.Type != QuestionType.Unanswerable).ToList();
            Console.WriteLine();
            Line("Wrongly refused", $"{answerable.Count(r => r.Refused)} of {answerable.Count}");
            Line("Wrong answers", $"{answerable.Count(r => !r.Refused && r.Correct == false)} of {answerable.Count}");
            Line("Answered without evidence", $"{answered.Count(r => r.Type == QuestionType.Unanswerable && !r.Refused)} of {answered.Count - answerable.Count}");
            var precision = answered.Where(r => r.CitationPrecision is not null).Select(r => r.CitationPrecision!.Value).ToList();
            if (precision.Count > 0) Line("Citation precision", $"{precision.Average():P1}");
            Line("Flagged by citation check", $"{answered.Count(r => r.Flags > 0)}");
            var checkedClaims = answered.Where(r => r.UnsupportedClaims is not null).ToList();
            if (checkedClaims.Count > 0) Line("Fully supported (judge)", $"{checkedClaims.Count(r => r.UnsupportedClaims == 0)} of {checkedClaims.Count}");
            var both = answered.Where(r => r is { FactsCorrect: not null, JudgedCorrect: not null }).ToList();
            if (both.Count > 0) Line("Judge agrees with fact check", $"{both.Count(r => r.FactsCorrect == r.JudgedCorrect)} of {both.Count}");
            Line("First token", $"median {Metrics.Percentile(answered.Where(r => r.FirstTokenMs != null).Select(r => r.FirstTokenMs!.Value), 0.5)} ms, p95 {Metrics.Percentile(answered.Where(r => r.FirstTokenMs != null).Select(r => r.FirstTokenMs!.Value), 0.95)} ms");
            Line("Full answer", $"median {Metrics.Percentile(answered.Select(r => r.TotalMs), 0.5)} ms, p95 {Metrics.Percentile(answered.Select(r => r.TotalMs), 0.95)} ms");
            var wrong = run.Results.Where(r => r.Correct == false).Select(r => r.Id).ToList();
            if (wrong.Count > 0) Line("Incorrect", string.Join(", ", wrong));
        }
        var yes = run.Results.Where(r => r.Type != QuestionType.Unanswerable).Select(r => r.TopScore).ToList();
        var no = run.Results.Where(r => r.Type == QuestionType.Unanswerable).Select(r => r.TopScore).ToList();
        if (yes.Count > 0 && no.Count > 0)
            Line("Best match score", $"answerable {yes.Min():F2} to {yes.Max():F2}; unanswerable {no.Min():F2} to {no.Max():F2}; limit is {run.MinScore:F2}");
    }

    private static void Line(string name, string value) => Console.WriteLine($"{name,-30}{value}");

    private static void Row(string name, IReadOnlyList<QuestionResult> results)
    {
        var scored = results.Where(r => r.Retrieval is not null).ToList();
        var s = Evaluator.Average(scored.Select(r => r.Retrieval!));
        var graded = results.Where(r => r.Correct is not null).ToList();
        var search = scored.Count == 0 ? $"{"-",9} {"-",10} {"-",6} {"-",8} {"-",11}"
            : $"{s.Recall5,9:P1} {s.Recall20,10:P1} {s.ReciprocalRank,6:F3} {s.Ndcg10,8:F3} {scored.Average(r => r.EvidenceInContext ? 1.0 : 0),11:P1}";
        Console.WriteLine($"{name,-14} {results.Count,5} {search} {(graded.Count == 0 ? "-" : $"{graded.Average(r => r.Correct == true ? 1.0 : 0):P1}"),8}");
    }

    private static int Compare(EvalRun before, EvalRun after)
    {
        var old = before.Results.ToDictionary(r => r.Id);
        var shared = after.Results.Where(r => old.ContainsKey(r.Id)).ToList();
        double Ndcg(IEnumerable<QuestionResult> r) => Evaluator.Average(r.Where(x => x.Retrieval is not null).Select(x => x.Retrieval!)).Ndcg10;
        var graded = shared.Where(r => r.Correct is not null && old[r.Id].Correct is not null).ToList();
        var search = Ndcg(shared) - Ndcg(shared.Select(r => old[r.Id]));
        var answers = graded.Count == 0 ? 0 : graded.Average(r => (r.Correct == true ? 1.0 : 0) - (old[r.Id].Correct == true ? 1.0 : 0));
        Console.WriteLine($"\nAgainst the baseline ({shared.Count} shared questions): nDCG@10 {search:+0.000;-0.000;0.000}, correct {answers * 100:+0.0;-0.0;0.0} points");
        Console.WriteLine($"Now right: {Ids(graded.Where(r => r.Correct == true && old[r.Id].Correct == false))}\nNow wrong: {Ids(graded.Where(r => r.Correct == false && old[r.Id].Correct == true))}");
        return search < -0.02 || answers < -0.02 ? 3 : 0;
        static string Ids(IEnumerable<QuestionResult> r) => string.Join(", ", r.Select(x => x.Id).DefaultIfEmpty("none"));
    }

    /// <summary>How much the average difference could vary with a different choice of questions.</summary>
    private static (double Low, double High) Bootstrap(List<double> values)
    {
        var random = new Random(7);
        var means = Enumerable.Range(0, 5000).Select(_ => Enumerable.Range(0, values.Count).Average(_ => values[random.Next(values.Count)])).Order().ToList();
        return (means[125], means[4874]);
    }

    private sealed class InlineProgress(Action<int> report) : IProgress<int> { public void Report(int value) => report(value); }
}
