using System.Diagnostics;
using System.Security.Cryptography;
using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LocalRag.Application;

/// <summary>Moves one document at a time through parse, chunk, index, and activate. Every stage can be repeated safely.</summary>
public sealed class JobProcessor(IDbContextFactory<RagDbContext> factory, FileStore files, IDocumentParser parser, ITokenCounter tokens,
    IEmbeddingGenerator<string, Embedding<float>> embedder, IVectorIndex vectors, LibraryService library,
    IOptions<RagOptions> options, ILogger<JobProcessor> log, IMachine? machine = null)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private readonly RagOptions _options = options.Value;

    /// <summary>When no document is waiting, continues an index rebuild if there is one.</summary>
    /// <returns>False when there is nothing to do.</returns>
    /// <exception cref="RagException">Work has to wait, because a service is down or the Mac is short of disk space or memory. No attempt was used up.</exception>
    public async Task<bool> RunNextAsync(CancellationToken ct)
    {
        if (machine?.Shortage() is { } shortage) throw new RagException(shortage);
        var job = await ClaimAsync(ct);
        if (job is null) return await library.AdvanceRebuildAsync(ct);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = RenewLeaseAsync(job.Id, stop.Token);
        try
        {
            while (job.Stage != JobStage.Done)
            {
                var watch = Stopwatch.StartNew();
                var stage = job.Stage;
                var count = stage switch
                {
                    JobStage.Parse => await ParseAsync(job, ct),
                    JobStage.Chunk => await ChunkAsync(job, ct),
                    JobStage.Index => await IndexAsync(job, ct),
                    _ => await ActivateAsync(job, ct),
                };
                job.Stage = stage + 1;
                Telemetry.Import(stage.ToString().ToLowerInvariant(), watch.ElapsedMilliseconds);
                await SaveProgressAsync(job, stage, "completed", watch.ElapsedMilliseconds, count, ct);
            }
            log.LogInformation("Job {Job} succeeded", job.Id);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; } // the lease expires and the job resumes
        catch (Exception error)
        {
            // Exception messages can contain document text or paths, so only codes and types are recorded.
            var known = error as RagException;
            var code = SafeError.Describe(error);
            if (code == "document_deleted") return true;
            Telemetry.Failed("import", code);
            if (code == "disk_full" || SafeError.IsOutage(error))
            {
                code = code == "disk_full" ? code : "service_unavailable";
                await PostponeAsync(job, code, ct);
                throw new RagException(code);
            }
            await FailAsync(job, code, known?.Retry ?? true, ct);
        }
        finally
        {
            await stop.CancelAsync();
            await heartbeat;
        }
        return true;
    }

    private async Task<Job?> ClaimAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = Clock.Now;
        var candidate = await db.Jobs.AsNoTracking()
            .Where(j => (j.State == JobState.Pending && j.NotBefore <= now) || (j.State == JobState.Running && j.LeaseUntil < now))
            .OrderBy(j => j.Id).FirstOrDefaultAsync(ct);
        if (candidate is null) return null;
        var claimed = await db.Jobs.Where(j => j.Id == candidate.Id && j.State == candidate.State && j.LeaseUntil == candidate.LeaseUntil)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Running).SetProperty(j => j.Attempts, j => j.Attempts + 1)
                .SetProperty(j => j.LeaseUntil, now + (long)Lease.TotalMilliseconds).SetProperty(j => j.UpdatedAt, now), ct);
        if (claimed == 0) return null;
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == candidate.Id, ct);
        if (job.Attempts <= _options.MaxAttempts) return job;
        // It was interrupted on every attempt, so it may be what is crashing the worker.
        await FailAsync(job, "interrupted_repeatedly", retry: false, ct);
        return null;
    }

    private async Task RenewLeaseAsync(Guid id, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Lease / 4, ct);
                await using var db = await factory.CreateDbContextAsync(ct);
                await db.Jobs.Where(j => j.Id == id).ExecuteUpdateAsync(s => s.SetProperty(j => j.LeaseUntil, Clock.Now + (long)Lease.TotalMilliseconds), ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { log.LogWarning("Could not renew a job lease: {Type}", error.GetType().Name); }
    }

    private async Task<int> ParseAsync(Job job, CancellationToken ct)
    {
        var document = await DocumentAsync(job, ct);
        var parsed = await parser.ParseAsync(document, ct);
        if (parsed.Status == "failed")
        {
            var code = parsed.Errors.FirstOrDefault()?.Code ?? "parse_failed";
            throw new RagException(code, retry: code is "timeout" or "parser_crashed" or "parser_error" or "out_of_memory");
        }
        await files.SaveParsedAsync(document.Sha256, parsed, ct);

        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Documents.Where(d => d.Id == document.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Title, parsed.Metadata.Title), ct);
        await db.Generations.Where(g => g.Id == job.GenerationId).ExecuteUpdateAsync(s => s.SetProperty(g => g.ParserVersion, parsed.ParserVersion), ct);
        foreach (var group in parsed.Warnings.Concat(parsed.Errors).GroupBy(i => i.Code))
            db.Add(new JobEvent { JobId = job.Id, Stage = JobStage.Parse, Code = group.Key, Count = group.Count() });
        await db.SaveChangesAsync(ct);
        return parsed.Metadata.PageCount ?? 0;
    }

    private async Task<int> ChunkAsync(Job job, CancellationToken ct)
    {
        var document = await DocumentAsync(job, ct);
        var parsed = await files.LoadParsedAsync(document.Sha256, ct);
        var counts = await tokens.CountAsync([.. parsed.Blocks.Select(b => b.Text)], ct);
        var drafts = Chunker.Split(parsed.Blocks, counts, _options.ChunkTokens, _options.OverlapTokens);
        if (drafts.Count == 0) throw new RagException("no_text_found"); // such as a photo without words

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Sections.Where(s => s.GenerationId == job.GenerationId).ExecuteDeleteAsync(ct);
        var ordinal = 0;
        for (var i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            var section = new Section { GenerationId = job.GenerationId, Ordinal = i, HeadingPath = draft.HeadingPath, Text = draft.Text,
                TokenCount = draft.Tokens, PageStart = draft.PageStart, PageEnd = draft.PageEnd };
            db.Add(section);
            foreach (var chunk in draft.Chunks)
                db.Add(new Chunk { Id = ChunkId(job.GenerationId, ordinal), GenerationId = job.GenerationId, SectionId = section.Id, Ordinal = ordinal++,
                    Text = chunk.Text, TokenCount = chunk.Tokens, PageStart = chunk.PageStart, PageEnd = chunk.PageEnd });
        }
        await db.SaveChangesAsync(ct);
        await db.Generations.Where(g => g.Id == job.GenerationId).ExecuteUpdateAsync(
            s => s.SetProperty(g => g.IndexedChunks, 0).SetProperty(g => g.ChunkerVersion, Chunker.Version), ct);
        await transaction.CommitAsync(ct);
        return ordinal;
    }

    /// <summary>Derived from the generation and position, so repeating a stage overwrites instead of duplicating.</summary>
    public static Guid ChunkId(Guid generation, int ordinal) =>
        new(SHA256.HashData([.. generation.ToByteArray(), .. BitConverter.GetBytes(ordinal)]).AsSpan(0, 16));

    private async Task<int> IndexAsync(Job job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var generation = await db.Generations.SingleOrDefaultAsync(g => g.Id == job.GenerationId, ct) ?? throw new RagException("document_deleted");
        var index = await db.IndexVersions.AsNoTracking().SingleAsync(i => i.Id == generation.IndexVersionId, ct);
        if (index.Embedder != _options.EmbedderVersion) throw new RagException("embedding_model_changed");
        await vectors.EnsureCollectionAsync(index, ct);

        while (true)
        {
            var document = await DocumentAsync(job, ct);
            var batch = await (from c in db.Chunks.AsNoTracking()
                               join s in db.Sections on c.SectionId equals s.Id
                               where c.GenerationId == generation.Id && c.Ordinal >= generation.IndexedChunks
                               orderby c.Ordinal
                               select new { c.Id, c.Text, s.HeadingPath }).Take(_options.EmbeddingBatch).ToListAsync(ct);
            if (batch.Count == 0) return generation.IndexedChunks;

            var texts = batch.Select(c => EmbeddingText(document.Title, c.HeadingPath, c.Text)).ToList();
            var embeddings = await embedder.GenerateAsync(texts, cancellationToken: ct);
            if (embeddings.Count != batch.Count || embeddings.Any(e => e.Vector.Length != index.Dimensions)) throw new RagException("embedding_shape_wrong");

            // New vectors belong to no collection, so they cannot be found until activation.
            await vectors.UpsertAsync(index, [.. batch.Select((c, i) => new VectorPoint(c.Id, embeddings[i].Vector, KeywordEncoder.Document(texts[i]), document.Id, generation.Id, []))], ct);
            generation.IndexedChunks += batch.Count;
            await db.SaveChangesAsync(ct);
        }
    }

    public static string EmbeddingText(string? title, string headingPath, string text)
    {
        var context = string.IsNullOrEmpty(title) || headingPath.StartsWith(title, StringComparison.Ordinal) ? headingPath
            : headingPath.Length == 0 ? title : $"{title} > {headingPath}";
        return context.Length == 0 ? text : $"{context}\n\n{text}";
    }

    private async Task<int> ActivateAsync(Job job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == job.DocumentId && !d.Deleting, ct) ?? throw new RagException("document_deleted");
        if (!await db.IndexVersions.AnyAsync(i => i.IsActive && db.Generations.Any(g => g.Id == job.GenerationId && g.IndexVersionId == i.Id), ct))
        {
            // Part of a rebuild. The old index stays in use until every document is ready.
            await library.ReleaseAsync(document.Id, ct);
            await db.Generations.Where(g => g.Id == job.GenerationId).ExecuteUpdateAsync(s => s.SetProperty(g => g.State, GenerationState.Ready), ct);
            return 1;
        }
        var previous = new List<Guid>();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            document.ActiveGenerationId = job.GenerationId;
            foreach (var generation in await db.Generations.Where(g => g.DocumentId == document.Id && db.IndexVersions.Any(i => i.Id == g.IndexVersionId && i.IsActive)).ToListAsync(ct))
                generation.State = generation.Id == job.GenerationId ? GenerationState.Active : GenerationState.Retired;
            foreach (var source in await db.Sources.Where(s => s.PendingDocumentId == document.Id).ToListAsync(ct))
            {
                if (source.DocumentId is { } old && old != document.Id) previous.Add(old);
                (source.DocumentId, source.PendingDocumentId) = (document.Id, null);
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // From here on, a crash is repaired by repeating this stage or by reconciliation at start.
        await library.ReleaseAsync(document.Id, ct); // publishes the vectors to the right collections
        var indexes = await db.IndexVersions.AsNoTracking().ToDictionaryAsync(i => i.Id, ct);
        foreach (var retired in await db.Generations.Where(g => g.DocumentId == document.Id && g.State == GenerationState.Retired).ToListAsync(ct))
        {
            await vectors.DeleteGenerationAsync(indexes[retired.IndexVersionId], retired.Id, ct);
            db.Remove(retired);
        }
        await db.SaveChangesAsync(ct);
        foreach (var old in previous.Distinct()) await library.ReleaseAsync(old, ct);
        return 1;
    }

    private async Task<Document> DocumentAsync(Job job, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == job.DocumentId && !d.Deleting, ct) ?? throw new RagException("document_deleted");
    }

    private async Task SaveProgressAsync(Job job, JobStage stage, string code, long duration, int count, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var state = job.Stage == JobStage.Done ? JobState.Succeeded : JobState.Running;
        var updated = await db.Jobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(s => s.SetProperty(j => j.Stage, job.Stage)
            .SetProperty(j => j.State, state).SetProperty(j => j.ErrorCode, (string?)null).SetProperty(j => j.UpdatedAt, Clock.Now), ct);
        if (updated == 0) throw new RagException("document_deleted");
        db.Add(new JobEvent { JobId = job.Id, Stage = stage, Code = code, DurationMs = duration, Count = count });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Puts a job back as if it had not been tried. Otherwise a short outage would use up the attempts of every waiting document.</summary>
    private async Task PostponeAsync(Job job, string code, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Jobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Pending).SetProperty(j => j.Attempts, j => j.Attempts - 1)
            .SetProperty(j => j.ErrorCode, code).SetProperty(j => j.UpdatedAt, Clock.Now), ct);
    }

    private async Task FailAsync(Job job, string code, bool retry, CancellationToken ct)
    {
        var again = retry && job.Attempts < _options.MaxAttempts;
        var state = again ? JobState.Pending : retry || code == "interrupted_repeatedly" ? JobState.Quarantined : JobState.Failed;
        log.LogWarning("Job {Job} {State} at {Stage}: {Code}", job.Id, state, job.Stage, code);
        await using var db = await factory.CreateDbContextAsync(ct);
        var delay = again ? (long)TimeSpan.FromSeconds(5 * Math.Pow(4, job.Attempts - 1)).TotalMilliseconds : 0;
        var updated = await db.Jobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(s => s.SetProperty(j => j.State, state).SetProperty(j => j.ErrorCode, code)
            .SetProperty(j => j.NotBefore, Clock.Now + delay).SetProperty(j => j.UpdatedAt, Clock.Now), ct);
        if (updated == 0) return;
        db.Add(new JobEvent { JobId = job.Id, Stage = job.Stage, Code = code });
        await db.SaveChangesAsync(ct);
    }
}
