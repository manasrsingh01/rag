using LocalRag.Application;
using LocalRag.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.AddPrivateLogging();
builder.Services.AddLocalRag(builder.Configuration).AddHostedService<IngestionWorker>().AddHostedService<FolderWatcher>();
await builder.Build().RunAsync();

internal sealed class IngestionWorker(IDbContextFactory<RagDbContext> factory, JobProcessor processor, LibraryService library, ContainerParser parser,
    IOptions<RagOptions> options, ILogger<IngestionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Only one worker may run, or two would compete for the parser.
        await using var single = new FileStream(Path.Combine(options.Value.Home, "run/worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        await using (var db = await factory.CreateDbContextAsync(ct)) await db.Database.MigrateAsync(ct);

        var reconciled = false;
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
                if (await processor.RunNextAsync(ct)) continue;
                await parser.StopWhenIdleAsync(TimeSpan.FromMinutes(5), ct);
                await Task.Delay(500, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception error)
            {
                log.LogError("Worker error: {Error}", SafeError.Describe(error));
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
