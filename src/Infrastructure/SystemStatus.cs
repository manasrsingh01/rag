using System.Diagnostics;
using LocalRag.Application;
using Microsoft.Extensions.Options;

namespace LocalRag.Infrastructure;

/// <summary>Checks the local services. Health addresses need no key and return no content.</summary>
public sealed class SystemStatus(IHttpClientFactory http, IOptions<RagOptions> options, Machine machine) : ISystemStatus
{
    public async Task<IReadOnlyList<ServiceStatus>> GetAsync(CancellationToken ct)
    {
        var o = options.Value;
        var reranker = o.Rerankers.FirstOrDefault(r => r.Name == o.Reranker);
        var checks = new List<Task<ServiceStatus>>
        {
            Check("Answering model", "Writes the answers", $"http://127.0.0.1:{o.ChatPort}/health", ct),
            Check("Embedding model", "Finds passages by meaning", $"http://127.0.0.1:{o.EmbeddingPort}/health", ct),
            Check("Search index", "Stores and searches passages", $"http://127.0.0.1:{o.QdrantHttpPort}/healthz", ct),
        };
        if (reranker is not null) checks.Insert(2, Check("Reranking model", "Puts the best passages first", $"http://127.0.0.1:{reranker.Port}/health", ct));
        return [.. await Task.WhenAll(checks), new("Importer", "Reads and indexes new files", WorkerRuns(o)),
            new("Disk space", "Imports wait when less than 2 GB is free", Disk.Free(o.Home) >= Disk.Reserve, $"{Disk.Free(o.Home) / 1_000_000_000} GB free"),
            new("Memory", "Imports wait when macOS is very short of memory", !machine.MemoryLow, machine.MemoryLow ? "Very low" : "Enough")];
    }

    private async Task<ServiceStatus> Check(string name, string purpose, string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var response = await http.CreateClient(ServiceRegistration.HealthHttp).GetAsync(url, timeout.Token);
            return new(name, purpose, response.IsSuccessStatusCode);
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { return new(name, purpose, false); }
    }

    private static bool WorkerRuns(RagOptions options)
    {
        try
        {
            using var process = Process.GetProcessById(int.Parse(File.ReadAllText(Path.Combine(options.Home, "run/worker.pid")).Trim()));
            return !process.HasExited;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or InvalidOperationException) { return false; }
    }
}
