using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LocalRag.Application;

/// <summary>Keeps watched collections the same as their folders. Runs in the worker every few seconds.</summary>
public sealed class FolderSync(IDbContextFactory<RagDbContext> factory, LibraryService library, ILogger<FolderSync> log)
{
    /// <summary>Some programs save by deleting a file and writing it again, and a file can be moved in two steps.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);
    private sealed record Sighting(long Size, long Modified, bool Tried);
    private Dictionary<string, Sighting> _seen = [];

    /// <returns>How many files were imported, renamed, or removed.</returns>
    public async Task<int> RunAsync(long now, CancellationToken ct)
    {
        List<Collection> collections;
        await using (var db = await factory.CreateDbContextAsync(ct)) collections = await db.Collections.AsNoTracking().Where(c => c.Watch && c.Folder != "").ToListAsync(ct);
        var changes = 0;
        var seen = new Dictionary<string, Sighting>();
        foreach (var collection in collections)
        {
            try { changes += await SyncAsync(collection, seen, now, ct); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning("A watched folder could not be read: {Type}", e.GetType().Name); }
        }
        _seen = seen;
        return changes;
    }

    private async Task<int> SyncAsync(Collection collection, Dictionary<string, Sighting> seen, long now, CancellationToken ct)
    {
        if (!Directory.Exists(collection.Folder)) return 0; // such as a disk that is not connected
        await using var db = await factory.CreateDbContextAsync(ct);
        var sources = (await (from s in db.Sources where s.CollectionId == collection.Id
                              join d in db.Documents on (s.PendingDocumentId ?? s.DocumentId) equals (Guid?)d.Id
                              select new { s.Id, s.Path, s.ModifiedAt, s.MissingSince, d.SizeBytes }).ToListAsync(ct))
            .Where(s => s.Path.StartsWith(collection.Folder + "/", StringComparison.Ordinal)).ToDictionary(s => s.Path);
        var ignored = (await db.IgnoredFiles.Where(i => i.CollectionId == collection.Id).Select(i => i.PathHash).ToListAsync(ct)).ToHashSet();

        var changes = 0;
        var found = new HashSet<string>();
        foreach (var path in LibraryService.FindFiles(collection.Folder))
        {
            var file = new FileInfo(path);
            if (!file.Exists) continue;
            found.Add(path);
            var current = new Sighting(file.Length, new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds(), false);
            if (sources.TryGetValue(path, out var known) && known.ModifiedAt == current.Modified && known.SizeBytes == current.Size) continue;
            if (ignored.Count > 0 && ignored.Contains(LibraryService.HashPath(path))) continue;
            // A file that is still being copied grows, so it must look the same twice.
            var key = $"{collection.Id}{path}";
            var last = _seen.GetValueOrDefault(key);
            seen[key] = current;
            if (last is null || last with { Tried = false } != current) continue;
            seen[key] = current with { Tried = true };
            if (last.Tried) continue; // it cannot be imported, so it is left alone until it changes
            var outcome = (await library.ImportAsync(path, collection.Name, retryFailed: false, ct, automatic: true)).Outcome;
            if (outcome is "being_deleted_try_again" or "disk_full") seen[key] = current;
            if (outcome is "queued" or "duplicate" or "renamed") changes++;
        }

        // Everything gone at once looks more like a disk or sync problem than like a decision.
        var missing = sources.Values.Where(s => !found.Contains(s.Path) && !File.Exists(s.Path)).ToList();
        if (found.Count == 0 && missing.Count > 1) return changes;
        var returned = sources.Values.Where(s => s.MissingSince is not null && found.Contains(s.Path)).Select(s => s.Id).ToList();
        if (returned.Count > 0) await db.Sources.Where(s => returned.Contains(s.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.MissingSince, (long?)null), ct);
        var noticed = missing.Where(s => s.MissingSince is null).Select(s => s.Id).ToList();
        if (noticed.Count > 0) await db.Sources.Where(s => noticed.Contains(s.Id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.MissingSince, now), ct);
        var paths = missing.Where(s => now - s.MissingSince >= Grace.TotalMilliseconds).Select(s => s.Path).ToList();
        // Read again, because a rename may have given the entry a new path a moment ago.
        var gone = await db.Sources.Where(s => s.CollectionId == collection.Id && s.MissingSince != null && paths.Contains(s.Path)).Select(s => s.Id).ToListAsync(ct);
        if (gone.Count == 0) return changes;
        await library.ForgetAsync(gone, ct);
        log.LogInformation("Removed {Count} documents whose files were deleted", gone.Count);
        return changes + gone.Count;
    }
}
