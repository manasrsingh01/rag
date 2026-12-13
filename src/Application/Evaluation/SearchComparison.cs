using System.Diagnostics;
using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace LocalRag.Application.Evaluation;

public sealed record SearchScore(string Set, string Question, RetrievalScore Retrieval, bool InContext);
/// <param name="TopScores">The best reranker score per question, to see whether it separates answerable from unanswerable ones.</param>
public sealed record SearchResult(int ChunkTokens, int Chunks, string Method, IReadOnlyList<SearchScore> Scores, IReadOnlyList<(string Id, bool Answerable, float Score)> TopScores, double ScoredPerSecond);

/// <summary>Compares search methods and passage sizes in memory, from saved parser output. The library is not changed.</summary>
public sealed class SearchComparison(AskService ask, FileStore files, ITokenCounter tokens, IDbContextFactory<RagDbContext> factory,
    IEmbeddingGenerator<string, Embedding<float>> embedder, IRerankerFactory rerankers, IOptions<RagOptions> options)
{
    private const int Depth = 50;
    private readonly RagOptions _options = options.Value;
    private sealed record Item(RankedChunk Hit, string Text, float[] Vector, Dictionary<uint, float> Words);

    public async IAsyncEnumerable<SearchResult> RunAsync(IReadOnlyList<(string Name, EvalSet Set)> sets, IReadOnlyList<int> sizes, bool useRerankers, Action<string> progress,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var questions = sets.SelectMany(s => s.Set.Questions.Where(q => q.Approved).Select(q => (s.Name, Question: q))).ToList();
        var searches = new List<(string Text, float[] Vector, KeywordVector Words)>();
        foreach (var (_, q) in questions)
        {
            var text = await ask.RewriteAsync(q.Question, q.History, ct); // the same text for every method
            searches.Add((text, (await embedder.GenerateVectorAsync(text, cancellationToken: ct)).ToArray(), KeywordEncoder.Query(text)));
        }

        var documents = await LoadAsync(sets.Select(s => s.Set.Collection).Distinct().Single(), ct);
        foreach (var size in sizes)
        {
            progress($"{size} tokens: embedding");
            var items = await BuildAsync(documents, size, ct);
            var rarity = items.SelectMany(i => i.Words.Keys).GroupBy(w => w).ToDictionary(g => g.Key, g => MathF.Log((items.Count - g.Count() + 0.5f) / (g.Count() + 0.5f) + 1));

            var dense = searches.Select(s => Top(items, i => Evaluator.Cosine(i.Vector, s.Vector), Depth)).ToList();
            var keyword = searches.Select(s => Top(items, i => s.Words.Words.Sum(w => i.Words.GetValueOrDefault(w) * rarity.GetValueOrDefault(w)), Depth, positive: true)).ToList();
            var hybrid = dense.Zip(keyword, (d, k) => Fusion.Combine([d, k], Depth)).ToList();
            yield return Result("dense", dense);
            yield return Result("keyword", keyword);
            yield return Result("hybrid", hybrid);
            if (!useRerankers) continue;

            foreach (var profile in _options.Rerankers)
            {
                progress($"{size} tokens: {profile.Name}");
                var reranker = rerankers.Create(profile.Port);
                await reranker.ScoreAsync("warm up", ["warm up"], ct);
                var scores = new List<Dictionary<Item, float>>();
                var watch = Stopwatch.StartNew();
                for (var q = 0; q < questions.Count; q++)
                {
                    var pool = dense[q].Take(_options.SearchLimit).Union(hybrid[q].Take(_options.SearchLimit)).ToList();
                    var values = await reranker.ScoreAsync(searches[q].Text, [.. pool.Select(i => i.Text)], ct);
                    scores.Add(pool.Zip(values).ToDictionary(x => x.First, x => x.Second));
                }
                var speed = scores.Sum(s => s.Count) / watch.Elapsed.TotalSeconds;
                foreach (var (name, source) in new[] { ("dense", dense), ("hybrid", hybrid) })
                {
                    var ranked = source.Select((list, q) => (IReadOnlyList<Item>)[.. list.Take(_options.SearchLimit).OrderByDescending(i => scores[q][i])]).ToList();
                    yield return Result($"{name} + {profile.Name}", ranked, [.. ranked.Select((list, q) => (questions[q].Question.Id, questions[q].Question.Evidence.Count > 0, scores[q][list[0]]))], speed);
                }
            }

            SearchResult Result(string method, List<IReadOnlyList<Item>> rankings, IReadOnlyList<(string, bool, float)>? top = null, double speed = 0) => new(size, items.Count, method,
                [.. questions.Zip(rankings).Where(x => x.First.Question.Evidence.Count > 0).Select(x =>
                {
                    var evidence = x.First.Question.Evidence;
                    var hits = x.Second.Take(_options.SearchLimit).Select(i => i.Hit).ToList();
                    var passages = AskService.SelectPassages(hits, _options, x.First.Question.Question);
                    return new SearchScore(x.First.Name, x.First.Question.Id, Metrics.Score(evidence, [.. hits.Select(h => (h.Path, h.Chunk.Text))]),
                        evidence.All(e => passages.Any(p => Metrics.Contains(e, p.Path, p.Text))));
                })], top ?? [], speed);
        }
    }

    private static IReadOnlyList<Item> Top(List<Item> items, Func<Item, float> score, int limit, bool positive = false) =>
        [.. items.Select(i => (Item: i, Score: score(i))).Where(x => !positive || x.Score > 0).OrderByDescending(x => x.Score).Take(limit).Select(x => x.Item)];

    private async Task<List<(string? Title, string Path, ParsedDocument Parsed, int[] Counts)>> LoadAsync(string collection, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await (from d in db.Documents.AsNoTracking()
                          join s in db.Sources on (Guid?)d.Id equals s.DocumentId
                          join c in db.Collections on s.CollectionId equals c.Id
                          where c.Name == collection && d.ActiveGenerationId != null && !d.Deleting
                          orderby s.Path
                          select new { d.Id, d.Sha256, d.Title, s.Path }).ToListAsync(ct);
        if (rows.Count == 0) throw new RagException("unknown_collection");
        var documents = new List<(string?, string, ParsedDocument, int[])>();
        foreach (var row in rows.DistinctBy(r => r.Id))
        {
            var parsed = await files.LoadParsedAsync(row.Sha256, ct);
            documents.Add((row.Title, row.Path, parsed, await tokens.CountAsync([.. parsed.Blocks.Select(b => b.Text)], ct)));
        }
        return documents;
    }

    private async Task<List<Item>> BuildAsync(List<(string? Title, string Path, ParsedDocument Parsed, int[] Counts)> documents, int size, CancellationToken ct)
    {
        var hits = new List<(RankedChunk Hit, string Text)>();
        foreach (var d in documents)
            foreach (var draft in Chunker.Split(d.Parsed.Blocks, d.Counts, size, Math.Min(_options.OverlapTokens, size / 5)))
            {
                var section = new Section { HeadingPath = draft.HeadingPath, Text = draft.Text, TokenCount = draft.Tokens, PageStart = draft.PageStart, PageEnd = draft.PageEnd };
                foreach (var c in draft.Chunks)
                    hits.Add((new(new Chunk { Id = Guid.NewGuid(), SectionId = section.Id, Text = c.Text, TokenCount = c.Tokens, PageStart = c.PageStart, PageEnd = c.PageEnd }, section, d.Title, d.Path, 1),
                        JobProcessor.EmbeddingText(d.Title, draft.HeadingPath, c.Text)));
            }
        var items = new List<Item>(hits.Count);
        foreach (var batch in hits.Chunk(_options.EmbeddingBatch))
        {
            var vectors = await embedder.GenerateAsync(batch.Select(b => b.Text), cancellationToken: ct);
            items.AddRange(batch.Zip(vectors, (b, v) =>
            {
                var words = KeywordEncoder.Document(b.Text);
                return new Item(b.Hit, b.Text, v.Vector.ToArray(), words.Words.Zip(words.Weights).ToDictionary(w => w.First, w => w.Second));
            }));
        }
        return items;
    }
}
