using System.Diagnostics;
using System.Text.Json;
using LocalRag.Application;
using LocalRag.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NJsonSchema;

namespace LocalRag.Infrastructure;

/// <summary>Hands one file at a time to the isolated parser through the job folder, and distrusts what comes back.</summary>
public sealed class ContainerParser(FileStore files, IOptions<RagOptions> options, ILogger<ContainerParser> log) : IDocumentParser, IDisposable
{
    private static readonly Task<JsonSchema> Schema = LoadSchemaAsync();
    private readonly RagOptions _options = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _lastUsed = Environment.TickCount64;
    private bool _mayBeRunning = true;

    public async Task<ParsedDocument> ParseAsync(Document document, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            ClearJobs();
            if (await RunScriptAsync("parser-up.sh", TimeSpan.FromMinutes(5), ct) != 0) throw new RagException("parser_unavailable", retry: true);
            _mayBeRunning = true;

            var id = Guid.NewGuid().ToString();
            var folder = Path.Combine(_options.JobsPath, id);
            var staging = Path.Combine(_options.Home, "staging", id);
            try
            {
                // Prepared where the container cannot reach it, then moved into place in one step.
                Directory.CreateDirectory(staging);
                File.Copy(files.PathOf(document.Sha256), Path.Combine(staging, "input.bin"));
                await File.WriteAllTextAsync(Path.Combine(staging, "manifest.json"), JsonSerializer.Serialize(new
                {
                    jobId = id, sourceSha256 = document.Sha256, expectedMediaType = document.MediaType,
                    maxPages = _options.MaxPages, timeoutSeconds = _options.ParseTimeoutSeconds,
                }), ct);
                Directory.Move(staging, folder);
                return await ReadAsync(await WaitAsync(folder, ct), id, document.Sha256, _options.MaxParserOutputBytes, ct);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
        finally
        {
            _lastUsed = Environment.TickCount64;
            _gate.Release();
        }
    }

    private async Task<string> WaitAsync(string folder, CancellationToken ct)
    {
        var result = Path.Combine(folder, "result.json");
        // The parser enforces the time limit itself. This catches a parser that is stuck or gone.
        var deadline = Stopwatch.StartNew();
        while (!File.Exists(result))
        {
            if (deadline.Elapsed.TotalSeconds > _options.ParseTimeoutSeconds + 60)
            {
                await RunScriptAsync("parser-up.sh", TimeSpan.FromMinutes(5), ct, "--restart");
                throw new RagException("parser_unresponsive", retry: true);
            }
            await Task.Delay(100, ct);
        }
        return result;
    }

    /// <summary>Parser output is untrusted: a hostile document may have taken over the parser.</summary>
    public static async Task<ParsedDocument> ReadAsync(string path, string jobId, string sha, long maxBytes, CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is not null || (info.Attributes & (FileAttributes.Device | FileAttributes.Directory)) != 0) throw new RagException("parser_output_invalid");
        if (info.Length > maxBytes) throw new RagException("parser_output_too_large");
        var json = await File.ReadAllTextAsync(path, ct);
        ParsedDocument parsed;
        try
        {
            if ((await Schema).Validate(json).Count > 0) throw new RagException("parser_output_invalid");
            parsed = JsonSerializer.Deserialize<ParsedDocument>(json, FileStore.Json) ?? throw new RagException("parser_output_invalid");
        }
        catch (Exception e) when (e is JsonException or Newtonsoft.Json.JsonException) { throw new RagException("parser_output_invalid"); }
        if (parsed.JobId != jobId || parsed.SourceSha256 != sha) throw new RagException("parser_output_mismatch");
        return parsed;
    }

    /// <summary>Stops the virtual machine after a quiet period, which frees its memory.</summary>
    public async Task StopWhenIdleAsync(TimeSpan idle, CancellationToken ct)
    {
        if (!_mayBeRunning || Environment.TickCount64 - _lastUsed < idle.TotalMilliseconds || !await _gate.WaitAsync(0, ct)) return;
        try
        {
            if (await RunScriptAsync("parser-down.sh", TimeSpan.FromMinutes(2), ct, "--idle") == 0)
            {
                _mayBeRunning = false;
                log.LogInformation("Parser stopped after being idle");
            }
            else _lastUsed = Environment.TickCount64; // a test is using it, so try again later
        }
        finally { _gate.Release(); }
    }

    private void ClearJobs()
    {
        foreach (var root in new[] { _options.JobsPath, Path.Combine(_options.Home, "staging") })
        {
            Directory.CreateDirectory(root);
            foreach (var orphan in Directory.EnumerateDirectories(root)) Directory.Delete(orphan, true);
        }
    }

    private async Task<int> RunScriptAsync(string name, TimeSpan timeout, CancellationToken ct, params string[] arguments)
    {
        var repository = Environment.GetEnvironmentVariable("RAG_REPO") ?? throw new RagException("rag_repo_not_set");
        using var process = Process.Start(new ProcessStartInfo("/bin/bash", [Path.Combine(repository, "scripts", name), .. arguments]))!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            ct.ThrowIfCancellationRequested();
            return -1;
        }
        return process.ExitCode;
    }

    private static async Task<JsonSchema> LoadSchemaAsync()
    {
        await using var stream = typeof(ContainerParser).Assembly.GetManifestResourceStream("parsed-document.schema.json")!;
        return await JsonSchema.FromJsonAsync(stream);
    }

    public void Dispose() => _gate.Dispose();
}
