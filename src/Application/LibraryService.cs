using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LocalRag.Application;

public sealed record ImportItem(string Path, string Outcome);
public sealed record RebuildStatus(int Ready, int Total, int Failed);

/// <summary>Adds files to the library and removes them again.</summary>
public sealed class LibraryService(IDbContextFactory<RagDbContext> factory, FileStore files, IVectorIndex vectors, IOptions<RagOptions> options)
{
    public static IReadOnlyDictionary<string, string> Types => FileKinds.MediaTypes;

    /// <summary>Folders full of files that belong to programs, not to the user.</summary>
    private static readonly HashSet<string> Skipped = ["node_modules", "__pycache__", "site-packages", "venv"];

    public static IEnumerable<string> FindFiles(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (File.Exists(path)) return [path];
        return Directory.EnumerateFiles(path, "*", new EnumerationOptions
            { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden })
            .Where(f => Types.ContainsKey(System.IO.Path.GetExtension(f)) && !System.IO.Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal)
                && !f[path.Length..].Split('/')[..^1].Any(Skipped.Contains))
            .Order(StringComparer.Ordinal);
    }

    public async Task<IndexVersion> ActiveIndexAsync(CancellationToken ct)
    {
        var index = await ActiveOrNewAsync(ct);
        // Vectors from different models are not comparable, so a mismatch must never be searched.
        if (index.Embedder != options.Value.EmbedderVersion) throw new RagException("embedding_model_changed");
        return index;
    }

    private IndexVersion NewIndex(bool active) => new()
    {
        VectorCollection = $"chunks-{Guid.CreateVersion7():N}", Embedder = options.Value.EmbedderVersion, Dimensions = options.Value.Dimensions,
        Recipe = options.Value.IndexRecipe, IsActive = active,
    };

    private async Task<IndexVersion> ActiveOrNewAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var index = await db.IndexVersions.AsNoTracking().SingleOrDefaultAsync(x => x.IsActive, ct);
        if (index is null)
        {
            db.Add(index = NewIndex(active: true));
            await db.SaveChangesAsync(ct);
        }
        return index;
    }

    /// <summary>Starts building an index with the current settings, or retries what failed in one that was started before.</summary>
    /// <returns>False when the active index already matches the settings.</returns>
    public async Task<bool> StartRebuildAsync(CancellationToken ct)
    {
        var active = await ActiveOrNewAsync(ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var building = await db.IndexVersions.SingleOrDefaultAsync(i => !i.IsActive && !i.Retired, ct);
        if (building is not null && !Current(building))
        {
            building.Retired = true; // the settings changed again before it was finished
            building = null;
        }
        if (Current(active)) { await db.SaveChangesAsync(ct); return false; }
        if (building is null) db.Add(building = NewIndex(active: false));
        await vectors.EnsureCollectionAsync(building, ct);
        await db.SaveChangesAsync(ct);
        await db.Jobs.Where(j => (j.State == JobState.Failed || j.State == JobState.Quarantined) && db.Generations.Any(g => g.Id == j.GenerationId && g.IndexVersionId == building.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Pending).SetProperty(j => j.Attempts, 0).SetProperty(j => j.NotBefore, 0).SetProperty(j => j.ErrorCode, (string?)null), ct);
        return true;

        bool Current(IndexVersion i) => i.Recipe == options.Value.IndexRecipe && i.Embedder == options.Value.EmbedderVersion;
    }

    /// <summary>How far a rebuild is, or null when none is running.</summary>
    public async Task<RebuildStatus?> RebuildStatusAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.IndexVersions.AsNoTracking().SingleOrDefaultAsync(i => !i.IsActive && !i.Retired, ct) is not { } building) return null;
        return new(await db.Generations.CountAsync(g => g.IndexVersionId == building.Id && g.State == GenerationState.Ready, ct),
            await db.Documents.CountAsync(d => d.ActiveGenerationId != null && !d.Deleting, ct),
            await db.Jobs.CountAsync(j => (j.State == JobState.Failed || j.State == JobState.Quarantined) && db.Generations.Any(g => g.Id == j.GenerationId && g.IndexVersionId == building.Id), ct));
    }

    /// <summary>Reads documents again from the stored files, for when the parser has improved. The current version stays searchable until the new one is ready.</summary>
    /// <returns>How many documents were queued.</returns>
    public async Task<int> ReadAgainAsync(string? collectionName, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.IndexVersions.AnyAsync(i => !i.IsActive && !i.Retired, ct)) throw new RagException("rebuild_running");
        var index = await db.IndexVersions.SingleAsync(i => i.IsActive, ct);
        var ids = await db.Documents.Where(d => d.ActiveGenerationId != null && !d.Deleting && !db.Jobs.Any(j => j.DocumentId == d.Id && (j.State == JobState.Pending || j.State == JobState.Running))
            && (collectionName == null || db.Sources.Any(s => s.DocumentId == d.Id && db.Collections.Any(c => c.Id == s.CollectionId && c.Name == collectionName)))).Select(d => d.Id).ToListAsync(ct);
        foreach (var id in ids)
        {
            var generation = new Generation { DocumentId = id, IndexVersionId = index.Id };
            db.AddRange(generation, new Job { DocumentId = id, GenerationId = generation.Id });
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ids.Count;
    }

    public async Task<bool> NeedsRebuildAsync(CancellationToken ct)
    {
        var active = await ActiveOrNewAsync(ct);
        return active.Recipe != options.Value.IndexRecipe || active.Embedder != options.Value.EmbedderVersion;
    }

    /// <summary>
    /// Runs in the worker when it is idle. Queues documents the new index does not have yet, from their saved parser output.
    /// Switches to the new index once it has every document, then deletes the old one.
    /// </summary>
    public async Task<bool> AdvanceRebuildAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var others = await db.IndexVersions.Where(i => !i.IsActive).ToListAsync(ct);
        foreach (var old in others.Where(i => i.Retired))
        {
            await vectors.DropAsync(old, ct);
            await db.Generations.Where(g => g.IndexVersionId == old.Id).ExecuteDeleteAsync(ct);
            db.Remove(old);
            await db.SaveChangesAsync(ct);
            await ScrubAsync(ct);
        }
        if (others.SingleOrDefault(i => !i.Retired) is not { } building) return false;

        await using var transaction = await db.Database.BeginTransactionAsync(ct); // blocks imports until it ends
        var missing = await (from d in db.Documents
                             join g in db.Generations on d.ActiveGenerationId equals (Guid?)g.Id
                             where !d.Deleting && !db.Generations.Any(n => n.DocumentId == d.Id && n.IndexVersionId == building.Id)
                             select new { d.Id, g.ParserVersion }).ToListAsync(ct);
        foreach (var document in missing)
        {
            var generation = new Generation { DocumentId = document.Id, IndexVersionId = building.Id, ParserVersion = document.ParserVersion };
            db.AddRange(generation, new Job { DocumentId = document.Id, GenerationId = generation.Id, Stage = JobStage.Chunk });
        }
        if (missing.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        if (await db.Jobs.AnyAsync(j => j.State == JobState.Pending || j.State == JobState.Running, ct)
            || await db.Documents.AnyAsync(d => d.ActiveGenerationId != null && !db.Generations.Any(g => g.DocumentId == d.Id && g.IndexVersionId == building.Id && g.State == GenerationState.Ready), ct)) return false;

        var active = await db.IndexVersions.SingleAsync(i => i.IsActive, ct);
        await db.Documents.Where(d => d.ActiveGenerationId != null).ExecuteUpdateAsync(s => s.SetProperty(d => d.ActiveGenerationId,
            d => db.Generations.Where(g => g.DocumentId == d.Id && g.IndexVersionId == building.Id).Select(g => (Guid?)g.Id).First()), ct);
        await db.Generations.Where(g => g.IndexVersionId == building.Id).ExecuteUpdateAsync(s => s.SetProperty(g => g.State, GenerationState.Active), ct);
        // Imports that failed move to the new index, so they can still be retried.
        await db.Jobs.Where(j => j.Stage > JobStage.Chunk && db.Documents.Any(d => d.Id == j.DocumentId && d.ActiveGenerationId == null)).ExecuteUpdateAsync(s => s.SetProperty(j => j.Stage, JobStage.Chunk), ct);
        await db.Generations.Where(g => g.IndexVersionId == active.Id && db.Documents.Any(d => d.Id == g.DocumentId && d.ActiveGenerationId == null)).ExecuteUpdateAsync(s => s.SetProperty(g => g.IndexVersionId, building.Id), ct);
        (active.IsActive, active.Retired) = (false, true);
        await db.SaveChangesAsync(ct); // separately, because only one index may be active at any moment
        building.IsActive = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true; // the old index is deleted on the next call
    }

    /// <param name="automatic">Found in the folder, not chosen by the user. Files that the user removed stay away.</param>
    public async Task<ImportItem> ImportAsync(string path, string collectionName, bool retryFailed, CancellationToken ct, bool automatic = false)
    {
        if (!Types.TryGetValue(System.IO.Path.GetExtension(path), out var mediaType)) return new(path, "unsupported");
        if (File.ResolveLinkTarget(path, false) is not null) return new(path, "skipped_link");

        var hash = HashPath(path);
        if (automatic)
        {
            // Checked before the file is copied, so that removed content does not come back in any form.
            await using var early = await factory.CreateDbContextAsync(ct);
            if (await early.IgnoredFiles.AnyAsync(i => i.PathHash == hash && early.Collections.Any(c => c.Id == i.CollectionId && c.Name == collectionName), ct)) return new(path, "removed_before");
        }
        var index = await ActiveIndexAsync(ct);
        string sha;
        long size;
        try { (sha, size) = await files.ImportAsync(path, ct); }
        catch (RagException e) { return new(path, e.Code); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(path, "unreadable"); }

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        index = await db.IndexVersions.AsNoTracking().SingleAsync(i => i.IsActive, ct); // a rebuild may just have finished
        var collection = await db.Collections.SingleOrDefaultAsync(x => x.Name == collectionName, ct);
        if (collection is null) db.Add(collection = new Collection { Name = collectionName });

        await db.IgnoredFiles.Where(i => i.CollectionId == collection.Id && i.PathHash == hash).ExecuteDeleteAsync(ct);

        var document = await db.Documents.SingleOrDefaultAsync(x => x.Sha256 == sha, ct);
        if (document is { Deleting: true }) return new(path, "being_deleted_try_again");
        if (document is null) db.Add(document = new Document { Sha256 = sha, MediaType = mediaType, SizeBytes = size });
        else if (document.ActiveGenerationId is null && document.MediaType != mediaType) document.MediaType = mediaType; // the same content with another extension

        var source = await db.Sources.SingleOrDefaultAsync(x => x.CollectionId == collection.Id && x.Path == path, ct);
        var renamed = false;
        if (source is null && (await db.Sources.Where(x => x.CollectionId == collection.Id && x.DocumentId == document.Id && x.PendingDocumentId == null).ToListAsync(ct)).FirstOrDefault(x => !File.Exists(x.Path)) is { } moved)
        {
            moved.Path = path; // keeps its tags
            source = moved;
            renamed = true;
        }
        if (source is null) db.Add(source = new Source { CollectionId = collection.Id, Path = path });
        source.MissingSince = null;
        source.ModifiedAt = new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds();

        if (source.DocumentId == document.Id && source.PendingDocumentId is null && document.ActiveGenerationId is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new(path, renamed ? "renamed" : "unchanged");
        }
        source.PendingDocumentId = document.Id;

        var job = await db.Jobs.Where(x => x.DocumentId == document.Id && db.Generations.Any(g => g.Id == x.GenerationId && g.IndexVersionId == index.Id)).OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        string outcome;
        if (job is { State: JobState.Pending or JobState.Running }) outcome = "already_queued";
        else if (job is { State: JobState.Failed or JobState.Quarantined } && !retryFailed) outcome = "failed_before";
        else if (job is { State: JobState.Failed or JobState.Quarantined })
        {
            if (job.ErrorCode == "no_text_found") job.Stage = JobStage.Parse; // a newer parser may find some
            (job.State, job.Attempts, job.NotBefore, job.ErrorCode) = (JobState.Pending, 0, 0, null);
            outcome = "queued";
        }
        else if (document.ActiveGenerationId is { } active)
        {
            // The content is already indexed. Only the link from this source is new.
            db.Add(new Job { DocumentId = document.Id, GenerationId = active, Stage = JobStage.Activate });
            outcome = "duplicate";
        }
        else
        {
            var generation = new Generation { DocumentId = document.Id, IndexVersionId = index.Id };
            db.AddRange(generation, new Job { DocumentId = document.Id, GenerationId = generation.Id });
            outcome = "queued";
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(path, outcome);
    }

    /// <summary>Removes one file, or everything under a folder, from a collection.</summary>
    public async Task<int> DeleteAsync(string path, string collectionName, CancellationToken ct)
    {
        path = System.IO.Path.GetFullPath(path).TrimEnd('/');
        await using var db = await factory.CreateDbContextAsync(ct);
        var sources = (await db.Sources.Where(s => db.Collections.Any(c => c.Id == s.CollectionId && c.Name == collectionName)).ToListAsync(ct))
            .Where(s => s.Path == path || s.Path.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
        await RemoveAsync(db, sources, ct, ignore: true);
        return sources.Count;
    }

    public async Task<bool> DeleteSourceAsync(Guid sourceId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct) is not { } source) return false;
        await RemoveAsync(db, [source], ct, ignore: true);
        return true;
    }

    /// <summary>Removes documents whose files are gone.</summary>
    internal async Task ForgetAsync(IReadOnlyCollection<Guid> sourceIds, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await RemoveAsync(db, await db.Sources.Where(s => sourceIds.Contains(s.Id)).ToListAsync(ct), ct);
    }

    public async Task<bool> SetTagsAsync(Guid sourceId, IReadOnlyList<string> tags, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Sources.AnyAsync(s => s.Id == sourceId, ct)) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SourceTags.Where(t => t.SourceId == sourceId).ExecuteDeleteAsync(ct);
        db.AddRange(Tags.Clean(tags).Select(n => new SourceTag { SourceId = sourceId, Name = n }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    internal static string HashPath(string path) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)));

    /// <summary>Deletes a collection with its documents and conversations.</summary>
    public async Task<bool> DeleteCollectionAsync(Guid collectionId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Collections.SingleOrDefaultAsync(c => c.Id == collectionId, ct) is not { } collection) return false;
        var sources = await db.Sources.Where(s => s.CollectionId == collectionId).ToListAsync(ct);
        db.Remove(collection);
        await RemoveAsync(db, sources, ct);
        return true;
    }

    public async Task<Collection> CreateCollectionAsync(string name, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var collection = new Collection { Name = await CheckNameAsync(db, name, null, ct), Watch = true };
        db.Add(collection);
        await db.SaveChangesAsync(ct);
        return collection;
    }

    public async Task<bool> RenameCollectionAsync(Guid id, string name, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Collections.SingleOrDefaultAsync(c => c.Id == id, ct) is not { } collection) return false;
        collection.Name = await CheckNameAsync(db, name, id, ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static async Task<string> CheckNameAsync(RagDbContext db, string name, Guid? self, CancellationToken ct)
    {
        name = name.Trim();
        if (name.Length is 0 or > 60 || name.Any(char.IsControl)) throw new RagException("invalid_name");
        if (await db.Collections.AnyAsync(c => c.Name == name && c.Id != self, ct)) throw new RagException("collection_exists");
        return name;
    }

    public async Task<bool> RetryAsync(Guid sourceId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Jobs.Where(j => j.State == JobState.Failed && j.ErrorCode == "no_text_found" && db.Sources.Any(s => s.Id == sourceId && s.PendingDocumentId == j.DocumentId))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Stage, JobStage.Parse), ct); // a newer parser may find some
        return await db.Jobs.Where(j => (j.State == JobState.Failed || j.State == JobState.Quarantined) && db.Sources.Any(s => s.Id == sourceId && s.PendingDocumentId == j.DocumentId))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Pending).SetProperty(j => j.Attempts, 0).SetProperty(j => j.NotBefore, 0).SetProperty(j => j.ErrorCode, (string?)null), ct) > 0;
    }

    private async Task RemoveAsync(RagDbContext db, List<Source> sources, CancellationToken ct, bool ignore = false)
    {
        if (ignore)
        {
            // The files may still be in the collection's folder, where they would be found again.
            var folders = await db.Collections.Where(c => c.Folder != "").ToDictionaryAsync(c => c.Id, c => c.Folder, ct);
            foreach (var source in sources.Where(s => folders.TryGetValue(s.CollectionId, out var folder) && s.Path.StartsWith(folder + "/", StringComparison.Ordinal)))
            {
                var hash = HashPath(source.Path);
                if (!await db.IgnoredFiles.AnyAsync(i => i.CollectionId == source.CollectionId && i.PathHash == hash, ct)) db.Add(new IgnoredFile { CollectionId = source.CollectionId, PathHash = hash });
            }
        }
        var documents = sources.SelectMany(s => new[] { s.DocumentId, s.PendingDocumentId }).OfType<Guid>().Distinct().ToList();
        db.RemoveRange(sources);
        await db.SaveChangesAsync(ct);
        foreach (var id in documents) await ReleaseAsync(id, ct);
        await ScrubAsync(ct);
    }

    /// <summary>Deletes a document that nothing refers to, or updates which collections it belongs to.</summary>
    public async Task ReleaseAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var document = await db.Documents.SingleOrDefaultAsync(x => x.Id == documentId, ct);
        if (document is null) return;
        var indexes = await db.IndexVersions.AsNoTracking().ToListAsync(ct);

        if (await db.Sources.AnyAsync(s => s.DocumentId == documentId || s.PendingDocumentId == documentId, ct))
        {
            var collections = await db.Sources.Where(s => s.DocumentId == documentId).Select(s => s.CollectionId).Distinct().ToListAsync(ct);
            foreach (var index in indexes) await vectors.SetCollectionsAsync(index, documentId, collections, ct);
            return;
        }

        // Hide it first. If anything below is interrupted, the next start finishes the job.
        document.Deleting = true;
        document.ActiveGenerationId = null;
        await db.SaveChangesAsync(ct);
        foreach (var index in indexes) await vectors.DeleteDocumentAsync(index, documentId, ct);
        files.Delete(document.Sha256);
        // Answers can repeat what a document said, so every answer that was given its text is erased too.
        var used = db.MessageSources.Where(s => s.DocumentId == documentId).Select(s => s.MessageId);
        await db.Messages.Where(m => used.Contains(m.Id)).ExecuteUpdateAsync(s => s.SetProperty(m => m.Erased, true).SetProperty(m => m.Answer, "").SetProperty(m => m.SearchedFor, "").SetProperty(m => m.Filter, "").SetProperty(m => m.Problems, "").SetProperty(m => m.Claims, (string?)null), ct);
        await db.MessageSources.Where(s => db.Messages.Any(m => m.Id == s.MessageId && m.Erased)).ExecuteDeleteAsync(ct);
        db.Remove(document);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Runs at worker start: finishes interrupted deletions and repairs differences between the stores.</summary>
    public async Task<int> ReconcileAsync(CancellationToken ct)
    {
        var index = await ActiveOrNewAsync(ct);
        await vectors.EnsureCollectionAsync(index, ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        var repaired = 0;
        var unused = await db.Documents.Where(d => d.Deleting || !db.Sources.Any(s => s.DocumentId == d.Id || s.PendingDocumentId == d.Id)).Select(d => d.Id).ToListAsync(ct);
        foreach (var id in unused) { await ReleaseAsync(id, ct); repaired++; }

        var active = await db.Documents.Where(d => d.ActiveGenerationId != null).Select(d => new
            { d.Id, Generation = d.ActiveGenerationId!.Value, Chunks = db.Chunks.Count(c => c.GenerationId == d.ActiveGenerationId) }).ToListAsync(ct);
        foreach (var document in active)
        {
            if (await vectors.CountAsync(index, document.Id, ct) == document.Chunks) continue;
            if (await db.Jobs.AnyAsync(j => j.DocumentId == document.Id && (j.State == JobState.Pending || j.State == JobState.Running), ct)) continue;
            await vectors.DeleteDocumentAsync(index, document.Id, ct);
            db.Add(new Job { DocumentId = document.Id, GenerationId = document.Generation, Stage = JobStage.Index });
            await db.Generations.Where(g => g.Id == document.Generation).ExecuteUpdateAsync(s => s.SetProperty(g => g.IndexedChunks, 0), ct);
            repaired++;
        }
        await db.SaveChangesAsync(ct);
        return repaired;
    }

    /// <summary>Removes deleted text from SQLite's write-ahead log. Free pages are already overwritten by secure_delete.</summary>
    internal async Task ScrubAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)", ct);
    }
}
