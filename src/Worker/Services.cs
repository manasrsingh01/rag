using LocalRag.Application;
using LocalRag.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// The namespace matters: messages from other sources are logged without their text.
namespace LocalRag.Worker;

internal sealed class IngestionWorker(IDbContextFactory<RagDbContext> factory, JobProcessor processor, LibraryService library, ContainerParser parser,
    IOptions<RagOptions> options, ILogger<IngestionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Only one worker may run, or two would compete for the parser.
        await using var single = new FileStream(Path.Combine(options.Value.Home, "run/worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        await using (var db = await factory.CreateDbContextAsync(ct)) await db.Database.MigrateAsync(ct);

        var reconciled = false;
        string? problem = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!reconciled)
                {
                    var repaired = await library.ReconcileAsync(ct);
                    reconciled = true;
                    log.LogInformation("Worker ready. Repaired {Count} documents", repaired);
                }
                var worked = await processor.RunNextAsync(ct);
                if (problem is not null) log.LogInformation("Working again");
                problem = null;
                if (worked) continue;
                await parser.StopWhenIdleAsync(TimeSpan.FromMinutes(5), ct);
                await Task.Delay(500, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception error)
            {
                // Said once, not every five seconds.
                var code = SafeError.Describe(error);
                if (code != problem) log.LogError("Work has to wait: {Error}", code);
                problem = code;
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}

/// <summary>Looks at watched folders separately, so a long import does not delay a deletion.</summary>
internal sealed class FolderWatcher(FolderSync sync, ILogger<FolderWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), ct); // the other service updates the database first
        while (!ct.IsCancellationRequested)
        {
            try { await sync.RunAsync(LocalRag.Domain.Clock.Now, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception error) { log.LogError("Folder check failed: {Error}", SafeError.Describe(error)); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
