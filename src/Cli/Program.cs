using System.CommandLine;
using LocalRag.Application;
using LocalRag.Domain;
using LocalRag.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
builder.Logging.ClearProviders();
builder.Services.AddLocalRag(builder.Configuration);
using var host = builder.Build();
var services = host.Services;

var collection = new Option<string>("--collection", "-c") { Description = "The collection to use", DefaultValueFactory = _ => "default" };
var root = new RootCommand("Ask questions about your own documents. Everything stays on this Mac.");

var ingestPath = new Argument<string>("path") { Description = "A file or folder" };
var retry = new Option<bool>("--retry-failed") { Description = "Try files again that failed before" };
var ingest = new Command("ingest", $"Import a file or folder ({FileKinds.Examples})") { ingestPath, collection, retry };
ingest.SetAction((r, ct) => RunAsync(() => IngestAsync(r.GetValue(ingestPath)!, r.GetValue(collection)!, r.GetValue(retry), ct)));

var question = new Argument<string>("question");
var debug = new Option<bool>("--debug") { Description = "Show every retrieved passage and its score" };
var types = new Option<string[]>("--type") { Description = "Only these types: " + string.Join(", ", FileKinds.All.Select(k => k.Name)), AllowMultipleArgumentsPerToken = true };
var tags = new Option<string[]>("--tag") { Description = "Only documents with any of these tags", AllowMultipleArgumentsPerToken = true };
var from = new Option<DateOnly?>("--from") { Description = "Only files changed on or after this day, such as 2026-01-31" };
var to = new Option<DateOnly?>("--to") { Description = "Only files changed on or before this day" };
var ask = new Command("ask", "Ask a question and get a cited answer") { question, collection, debug, types, tags, from, to };
ask.SetAction((r, ct) => RunAsync(() => AskAsync(r.GetValue(question)!, r.GetValue(collection)!, r.GetValue(debug), new(r.GetValue(types), r.GetValue(from), r.GetValue(to), r.GetValue(tags)), ct)));

var tagPath = new Argument<string>("path") { Description = "The original file or folder path" };
var tagNames = new Argument<string[]>("tags") { Description = "The new tags, or none to remove them", Arity = ArgumentArity.ZeroOrMore };
var tag = new Command("tag", "Set the tags of imported files") { tagPath, tagNames, collection };
tag.SetAction((r, ct) => RunAsync(() => TagAsync(r.GetValue(tagPath)!, r.GetValue(tagNames) ?? [], r.GetValue(collection)!, ct)));

var watchState = new Argument<string>("state") { Description = "on or off" };
watchState.AcceptOnlyFromAmong("on", "off");
var watch = new Command("watch", "Follow a collection's folder: new, changed, renamed, and deleted files are picked up automatically") { watchState, collection };
watch.SetAction((r, ct) => RunAsync(() => WatchAsync(r.GetValue(watchState) == "on", r.GetValue(collection)!, ct)));

var deletePath = new Argument<string>("path") { Description = "The original file or folder path" };
var delete = new Command("delete", "Remove imported files from the library. Your original files are not touched.") { deletePath, collection };
delete.SetAction((r, ct) => RunAsync(async () =>
{
    var count = await services.GetRequiredService<LibraryService>().DeleteAsync(r.GetValue(deletePath)!, r.GetValue(collection)!, ct);
    Console.WriteLine($"Removed {count} {(count == 1 ? "file" : "files")}.");
    return count > 0 ? 0 : 1;
}));

var report = new Command("report", "Show the library, failures, and processing times");
report.SetAction((_, ct) => RunAsync(() => ReportAsync(ct)));

var reindex = new Command("reindex", "Rebuild the search index after a settings change. Search keeps working, and files are not read again.");
reindex.SetAction((_, ct) => RunAsync(() => ReindexAsync(ct)));

var all = new Option<string?>("--collection", "-c") { Description = "Only this collection" };
var reread = new Command("reread", "Read the stored documents again with the current parser. Search keeps working.") { all };
reread.SetAction((r, ct) => RunAsync(async () =>
{
    Console.WriteLine($"{await services.GetRequiredService<LibraryService>().ReadAgainAsync(r.GetValue(all), ct)} documents are being read again.");
    await using var db = await services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(ct);
    await WaitAsync(db, ct);
    return 0;
}));

foreach (var command in new[] { reread, ingest, ask, tag, watch, delete, report, reindex, EvalCommands.Create(services, RunAsync) }.Concat(BackupCommands.Create(services, RunAsync))) root.Subcommands.Add(command);
return await root.Parse(args).InvokeAsync();

static async Task<int> RunAsync(Func<Task<int>> action)
{
    try { return await action(); }
    catch (OperationCanceledException) { return 130; }
    catch (RagException e) { Console.Error.WriteLine($"Error: {ErrorText.Explain(e.Code)}"); return 1; }
    catch (Exception e) when (e is HttpRequestException or Grpc.Core.RpcException or System.ClientModel.ClientResultException or AggregateException)
    {
        Console.Error.WriteLine($"Error: {(SafeError.IsOutage(e) ? "a local service is not running. Run './rag start', which starts only what is missing" : $"a local service did not respond ({e.GetType().Name}). Run './rag status'")}.");
        return 1;
    }
}

async Task<int> IngestAsync(string path, string name, bool retryFailed, CancellationToken ct)
{
    if (!File.Exists(path) && !Directory.Exists(path)) { Console.Error.WriteLine("Error: that path does not exist."); return 1; }
    var library = services.GetRequiredService<LibraryService>();
    var results = new List<ImportItem>();
    foreach (var file in LibraryService.FindFiles(path)) results.Add(await library.ImportAsync(file, name, retryFailed, ct));
    if (Directory.Exists(path)) await services.GetRequiredService<CollectionFolders>().SetFirstAsync(name, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), ct);
    foreach (var group in results.GroupBy(r => r.Outcome).OrderBy(g => g.Key)) Console.WriteLine($"{group.Count(),6}  {group.Key.Replace('_', ' ')}");
    foreach (var item in results.Where(r => r.Outcome is "unreadable" or "file_too_large" or "unsupported" or "skipped_link")) Console.WriteLine($"        {item.Outcome}: {item.Path}");
    if (results.Count == 0) { Console.WriteLine("No files of a supported type were found."); return 1; }

    // Importing continues in the worker even if this command is closed.
    await using var db = await services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(ct);
    var paths = results.Select(r => r.Path).ToHashSet();
    await WaitAsync(db, ct);
    var failures = await Failures(db).ToListAsync(ct);
    ShowFailures([.. failures.Where(f => paths.Contains(f.Path))]);
    return failures.Any(f => paths.Contains(f.Path)) ? 2 : 0;
}

static async Task WaitAsync(RagDbContext db, CancellationToken ct)
{
    var started = Clock.Now;
    var last = -1;
    while (true)
    {
        var open = await db.Jobs.CountAsync(j => j.State == JobState.Pending || j.State == JobState.Running, ct);
        if (open != last && (last < 0 || open % 10 == 0 || Console.IsOutputRedirected is false)) Console.WriteLine($"{open} left  ({(Clock.Now - started) / 1000} s)");
        last = open;
        if (open == 0) break;
        await Task.Delay(1000, ct);
    }
}

async Task<int> AskAsync(string text, string name, bool showAll, SearchFilter filter, CancellationToken ct)
{
    await foreach (var item in services.GetRequiredService<AskService>().AskAsync(text, name, [], ct, filter))
    {
        if (item is AnswerText chunk) { Console.Write(Safe(chunk.Text)); continue; }
        if (item is not AnswerDone done) continue;
        Console.WriteLine();
        if (done.Cited.Count > 0) Console.WriteLine("\nSources");
        foreach (var p in done.Cited) Console.WriteLine($"  [{p.Label}] {Safe(p.Title)} ({Safe(p.Location)})\n       {Safe(p.Path)}");
        if (done.Problems.Count > 0) Console.WriteLine("\nCheck this answer");
        foreach (var problem in done.Problems) Console.WriteLine($"  ! {Safe(problem)}");
        if (showAll)
        {
            Console.WriteLine($"\nRetrieved ({done.RetrievalMs} ms; first token {done.FirstTokenMs} ms; total {done.TotalMs} ms)");
            foreach (var p in done.Retrieved) Console.WriteLine($"  [{p.Label}] {p.Score:F3}  {p.Tokens,4} tokens  {Safe(p.Title)} | {Safe(p.HeadingPath)} | {p.Location}");
        }
    }
    return 0;
}

async Task<int> TagAsync(string path, string[] names, string name, CancellationToken ct)
{
    path = Path.GetFullPath(path).TrimEnd('/');
    await using var db = await services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(ct);
    var found = (await db.Sources.Where(s => db.Collections.Any(c => c.Id == s.CollectionId && c.Name == name)).Select(s => new { s.Id, s.Path }).ToListAsync(ct))
        .Where(s => s.Path == path || s.Path.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
    foreach (var source in found) await services.GetRequiredService<LibraryService>().SetTagsAsync(source.Id, names, ct);
    Console.WriteLine($"Updated {found.Count} {(found.Count == 1 ? "file" : "files")}.");
    return found.Count > 0 ? 0 : 1;
}

async Task<int> WatchAsync(bool on, string name, CancellationToken ct)
{
    await using var db = await services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(ct);
    var found = await db.Collections.AsNoTracking().SingleOrDefaultAsync(c => c.Name == name, ct) ?? throw new RagException("unknown_collection");
    var folders = services.GetRequiredService<CollectionFolders>();
    await folders.WatchAsync(found.Id, on, ct);
    Console.WriteLine(on ? $"Following {await folders.GetAsync(found.Id, ct)}" : "No longer following the folder.");
    return 0;
}

async Task<int> ReindexAsync(CancellationToken ct)
{
    var library = services.GetRequiredService<LibraryService>();
    if (!await library.StartRebuildAsync(ct)) { Console.WriteLine("The index is already up to date."); return 0; }
    // Continues in the worker even if this command is closed.
    var last = -1;
    while (await library.RebuildStatusAsync(ct) is { } status)
    {
        if (status.Ready != last && (status.Ready % 10 == 0 || !Console.IsOutputRedirected)) Console.WriteLine($"{status.Ready} of {status.Total} documents");
        last = status.Ready;
        if (status.Failed > 0 && status.Ready + status.Failed >= status.Total)
        {
            Console.Error.WriteLine($"{status.Failed} could not be rebuilt. The old index stays in use. Run './rag reindex' to try again.");
            return 2;
        }
        await Task.Delay(500, ct);
    }
    Console.WriteLine("The new index is in use.");
    return 0;
}

async Task<int> ReportAsync(CancellationToken ct)
{
    await using var db = await services.GetRequiredService<IDbContextFactory<RagDbContext>>().CreateDbContextAsync(ct);
    Console.WriteLine($"Searchable documents  {await db.Documents.CountAsync(d => d.ActiveGenerationId != null, ct)}");
    Console.WriteLine($"Passages              {await db.Chunks.CountAsync(ct)}");
    var library = services.GetRequiredService<LibraryService>();
    if (await library.RebuildStatusAsync(ct) is { } rebuild) Console.WriteLine($"Index rebuild         {rebuild.Ready} of {rebuild.Total} ready, {rebuild.Failed} failed");
    else if (await library.NeedsRebuildAsync(ct)) Console.WriteLine("Index                 out of date; run './rag reindex'");
    foreach (var state in await db.Jobs.GroupBy(j => j.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct)) Console.WriteLine($"Jobs {state.Key,-17}{state.Count}");
    foreach (var stage in await db.JobEvents.Where(e => e.Code == "completed").GroupBy(e => e.Stage).Select(g => new { g.Key, Total = g.Sum(e => e.DurationMs), Max = g.Max(e => e.DurationMs) }).ToListAsync(ct))
        Console.WriteLine($"Time in {stage.Key,-14}{stage.Total / 1000.0:F1} s total, {stage.Max / 1000.0:F1} s longest");
    var since = Clock.Now - (long)TimeSpan.FromDays(30).TotalMilliseconds;
    var answers = await db.Messages.Where(m => m.State == MessageState.Done && m.CreatedAt > since && m.FirstTokenMs != null).Select(m => new { m.RetrievalMs, First = m.FirstTokenMs!.Value, m.TotalMs }).ToListAsync(ct);
    if (answers.Count > 0)
    {
        Console.WriteLine($"Answers, 30 days      {answers.Count}");
        Console.WriteLine($"  sources found       {Typical(answers.Select(a => a.RetrievalMs))}");
        Console.WriteLine($"  first word          {Typical(answers.Select(a => a.First))}");
        Console.WriteLine($"  finished            {Typical(answers.Select(a => a.TotalMs))}");
    }
    ShowFailures(await Failures(db).ToListAsync(ct));
    return 0;
}

static string Typical(IEnumerable<long> milliseconds)
{
    var sorted = milliseconds.Order().ToList();
    return $"{sorted[sorted.Count / 2] / 1000.0:F1} s typical, 95% within {sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1] / 1000.0:F1} s";
}

static void ShowFailures(List<Failure> failures)
{
    const int shown = 20;
    foreach (var failure in failures.Take(shown)) Console.WriteLine($"failed  {Safe(failure.Path)}: {ErrorText.Explain(failure.Code)}");
    if (failures.Count <= shown) return;
    Console.WriteLine($"... and {failures.Count - shown} more. By reason:");
    foreach (var group in failures.GroupBy(f => f.Code).OrderByDescending(g => g.Count())) Console.WriteLine($"{group.Count(),8}  {ErrorText.Explain(group.Key)}");
}

static IQueryable<Failure> Failures(RagDbContext db) =>
    from s in db.Sources
    join j in db.Jobs on s.PendingDocumentId equals (Guid?)j.DocumentId
    where j.State == JobState.Failed || j.State == JobState.Quarantined
    orderby s.Path
    select new Failure(s.Path, j.ErrorCode ?? "unknown");

// Document text must not be able to send control sequences to the terminal.
static string Safe(string text) => string.Concat(text.Where(c => !char.IsControl(c) || c is '\n' or '\t'));

internal sealed record Failure(string Path, string Code);
