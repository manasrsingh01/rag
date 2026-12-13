using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;

namespace LocalRag.Application;

public enum DocumentStatus { Ready, Working, Failed }
public sealed record CollectionInfo(Guid Id, string Name, int Documents, int Working, int Failed, bool Watch);
/// <param name="Updating">An older version is searchable while a newer one is processed, or after the newer one failed.</param>
public sealed record DocumentInfo(Guid SourceId, Guid? DocumentId, string Name, string Path, string MediaType, long SizeBytes, DocumentStatus Status, bool Updating, string? Step, string? Error)
{
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>What could not be read, for a document that is otherwise ready.</summary>
    public string? Note { get; init; }
}
/// <param name="Types">Names from <see cref="FileKinds.All"/> that occur in the collection.</param>
public sealed record FilterChoices(IReadOnlyList<string> Types, IReadOnlyList<string> Tags);
public sealed record DocumentPage(int Total, IReadOnlyList<DocumentInfo> Items);

/// <summary>Read-only lists for the API and the user interface.</summary>
public sealed class LibraryQueries(IDbContextFactory<RagDbContext> factory)
{
    public const int PageSize = 50;

    public async Task<IReadOnlyList<CollectionInfo>> CollectionsAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Collections.OrderBy(c => c.Name).Select(c => new CollectionInfo(c.Id, c.Name,
            db.Sources.Count(s => s.CollectionId == c.Id),
            db.Sources.Count(s => s.CollectionId == c.Id && s.PendingDocumentId != null && !db.Jobs.Any(j => j.DocumentId == s.PendingDocumentId && (j.State == JobState.Failed || j.State == JobState.Quarantined))),
            db.Sources.Count(s => s.CollectionId == c.Id && s.PendingDocumentId != null && db.Jobs.Any(j => j.DocumentId == s.PendingDocumentId && (j.State == JobState.Failed || j.State == JobState.Quarantined))), c.Watch)).ToListAsync(ct);
    }

    public async Task<DocumentPage> DocumentsAsync(Guid collectionId, string? search, DocumentStatus? status, int page, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = from s in db.Sources.AsNoTracking()
                    where s.CollectionId == collectionId
                    select new { Source = s, Failed = s.PendingDocumentId != null && db.Jobs.Any(j => j.DocumentId == s.PendingDocumentId && (j.State == JobState.Failed || j.State == JobState.Quarantined)) };
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => EF.Functions.Like(x.Source.Path, $"%{Escape(search.Trim())}%", "\\")
            || db.SourceTags.Any(t => t.SourceId == x.Source.Id && EF.Functions.Like(t.Name, $"{Escape(search.Trim())}%", "\\")));
        query = status switch
        {
            DocumentStatus.Ready => query.Where(x => x.Source.PendingDocumentId == null),
            DocumentStatus.Failed => query.Where(x => x.Failed),
            DocumentStatus.Working => query.Where(x => x.Source.PendingDocumentId != null && !x.Failed),
            _ => query,
        };
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.Source.PendingDocumentId == null).ThenBy(x => x.Source.Path).Skip(Math.Max(0, page) * PageSize).Take(PageSize).ToListAsync(ct);

        var ids = rows.Select(r => r.Source.PendingDocumentId ?? r.Source.DocumentId).OfType<Guid>().Distinct().ToList();
        var documents = await db.Documents.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var jobs = (await db.Jobs.AsNoTracking().Where(j => ids.Contains(j.DocumentId)).OrderBy(j => j.Id).ToListAsync(ct)).GroupBy(j => j.DocumentId).ToDictionary(g => g.Key, g => g.Last());
        var sourceIds = rows.Select(r => r.Source.Id).ToList();
        var tags = (await db.SourceTags.AsNoTracking().Where(t => sourceIds.Contains(t.SourceId)).OrderBy(t => t.Name).ToListAsync(ct)).ToLookup(t => t.SourceId, t => t.Name);
        var jobIds = jobs.Values.Select(j => j.Id).ToList();
        var notes = (await db.JobEvents.AsNoTracking().Where(e => jobIds.Contains(e.JobId) && e.Stage == JobStage.Parse).OrderBy(e => e.Id).ToListAsync(ct)).ToLookup(e => e.JobId);
        return new(total, [.. rows.Select(r =>
        {
            var id = r.Source.PendingDocumentId ?? r.Source.DocumentId;
            var document = id is { } key ? documents.GetValueOrDefault(key) : null;
            var job = id is { } k ? jobs.GetValueOrDefault(k) : null;
            var state = r.Failed ? DocumentStatus.Failed : r.Source.PendingDocumentId is null ? DocumentStatus.Ready : DocumentStatus.Working;
            var step = state != DocumentStatus.Working ? null : job is not { State: JobState.Running } ? job?.ErrorCode switch { "disk_full" => "Waiting for disk space", "service_unavailable" => "Waiting for a service", _ => "Waiting" } : job.Stage switch { JobStage.Parse => "Reading", JobStage.Chunk => "Splitting", _ => "Indexing" };
            return new DocumentInfo(r.Source.Id, r.Source.DocumentId, Path.GetFileName(r.Source.Path), r.Source.Path, document?.MediaType ?? "", document?.SizeBytes ?? 0, state,
                r.Source is { DocumentId: not null, PendingDocumentId: not null }, step, state == DocumentStatus.Failed ? ErrorText.Explain(job?.ErrorCode ?? "unknown") : null)
            {
                Tags = [.. tags[r.Source.Id]],
                Note = state == DocumentStatus.Ready && job is not null ? notes[job.Id].Select(e => ErrorText.Note(e.Code, e.Count)).LastOrDefault(n => n is not null) : null,
            };
        })]);
    }

    public async Task<FilterChoices> FilterChoicesAsync(Guid collectionId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var sources = db.Sources.Where(s => s.CollectionId == collectionId);
        var types = await db.Documents.Where(d => sources.Any(s => s.DocumentId == d.Id)).Select(d => d.MediaType).Distinct().ToListAsync(ct);
        return new([.. FileKinds.All.Where(k => k.MediaTypes.Intersect(types).Any()).Select(k => k.Name)],
            await db.SourceTags.Where(t => sources.Any(s => s.Id == t.SourceId)).Select(t => t.Name).Distinct().OrderBy(n => n).ToListAsync(ct));
    }

    /// <summary>The stored copy of a document that a collection still refers to.</summary>
    public async Task<(string Sha, string MediaType, string Name)?> FileAsync(Guid documentId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await (from d in db.Documents.AsNoTracking()
                         join s in db.Sources on (Guid?)d.Id equals s.DocumentId
                         where d.Id == documentId && !d.Deleting
                         orderby s.Path
                         select new { d.Sha256, d.MediaType, s.Path }).FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Sha256, row.MediaType, Path.GetFileName(row.Path));
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}
