using System.Net.Http.Json;
using System.Text.Json.Serialization;
using LocalRag.Application;

namespace LocalRag.Infrastructure;

public sealed class LlamaReranker(HttpClient http, Uri endpoint) : IReranker
{
    private sealed record Item(int Index, [property: JsonPropertyName("relevance_score")] float Score);
    private sealed record Response(Item[] Results);

    public async Task<float[]> ScoreAsync(string question, IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return [];
        using var response = await http.PostAsJsonAsync(endpoint, new { query = question, documents = texts }, ct);
        response.EnsureSuccessStatusCode();
        var items = (await response.Content.ReadFromJsonAsync<Response>(ct))!.Results;
        if (items.Length != texts.Count || items.Any(i => i.Index < 0 || i.Index >= texts.Count || !float.IsFinite(i.Score)) || items.DistinctBy(i => i.Index).Count() != texts.Count)
            throw new RagException("reranker_output_wrong");
        var scores = new float[texts.Count];
        foreach (var item in items) scores[item.Index] = item.Score;
        return scores;
    }
}
