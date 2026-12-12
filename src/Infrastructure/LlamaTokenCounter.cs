using System.Net.Http.Json;
using LocalRag.Application;

namespace LocalRag.Infrastructure;

/// <summary>Asks the embedding model's own tokenizer, so counts always match the model.</summary>
public sealed class LlamaTokenCounter(HttpClient http, Uri endpoint) : ITokenCounter
{
    private sealed record Response(int[] Tokens);

    public async Task<int[]> CountAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var counts = new int[texts.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, texts.Count), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (i, token) =>
        {
            using var response = await http.PostAsJsonAsync(endpoint, new { content = texts[i] }, token);
            response.EnsureSuccessStatusCode();
            counts[i] = (await response.Content.ReadFromJsonAsync<Response>(token))!.Tokens.Length;
        });
        return counts;
    }
}
