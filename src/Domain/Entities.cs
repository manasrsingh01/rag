namespace LocalRag.Domain;

// Times are Unix milliseconds, because SQLite cannot sort DateTimeOffset values.

public sealed class Collection
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    /// <summary>Where this collection's documents are kept. Empty until it is first needed.</summary>
    public string Folder { get; set; } = "";
    /// <summary>The library follows the folder: new, changed, renamed, and deleted files are picked up without being asked.</summary>
    public bool Watch { get; set; }
}

/// <summary>A label that the user gave to a document in a collection.</summary>
public sealed class SourceTag
{
    public Guid SourceId { get; init; }
    public required string Name { get; init; }
}

public static class Tags
{
    public static List<string> Clean(IEnumerable<string> names) =>
        [.. names.Select(n => string.Join(' ', n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant()).Where(n => n.Length is > 0 and <= 40).Distinct().Take(20)];
}

/// <summary>A file that the user removed from the library but not from the folder. It is not imported again by itself.</summary>
public sealed class IgnoredFile
{
    public Guid CollectionId { get; init; }
    /// <summary>A hash, so that the name of a removed document is not kept.</summary>
    public required string PathHash { get; init; }
}

/// <summary>One unique file, identified by its content hash. Identical files share one document.</summary>
public sealed class Document
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Sha256 { get; init; }
    public required string MediaType { get; set; }
    public long SizeBytes { get; init; }
    public string? Title { get; set; }
    public Guid? ActiveGenerationId { get; set; }
    /// <summary>Set first when deleting, so an interrupted deletion is finished at the next start.</summary>
    public bool Deleting { get; set; }
    public long CreatedAt { get; init; } = Clock.Now;
}

/// <summary>A place a document came from.</summary>
public sealed class Source
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid CollectionId { get; init; }
    public required string Path { get; set; }
    /// <summary>The searchable version of this file.</summary>
    public Guid? DocumentId { get; set; }
    /// <summary>A newer version that is still being processed. The old one stays searchable until it is ready.</summary>
    public Guid? PendingDocumentId { get; set; }
    public long ModifiedAt { get; set; }
    /// <summary>When a watched file was first found to be gone. It is removed after a short while, in case it comes back.</summary>
    public long? MissingSince { get; set; }
}

/// <summary>Ready means finished in an index that is still being rebuilt.</summary>
public enum GenerationState { Building, Active, Retired, Ready }

/// <summary>One processing run of a document.</summary>
public sealed class Generation
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid DocumentId { get; init; }
    public Guid IndexVersionId { get; init; }
    public string ParserVersion { get; set; } = "";
    public string ChunkerVersion { get; set; } = "";
    public GenerationState State { get; set; }
    public int IndexedChunks { get; set; }
}

/// <summary>Parent text given to the model when one of its chunks matches.</summary>
public sealed class Section
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid GenerationId { get; init; }
    public int Ordinal { get; init; }
    public required string HeadingPath { get; init; }
    public required string Text { get; init; }
    public int TokenCount { get; init; }
    public int? PageStart { get; init; }
    public int? PageEnd { get; init; }
}

/// <summary>A searchable passage. Its ID is also its vector ID.</summary>
public sealed class Chunk
{
    public Guid Id { get; init; }
    public Guid GenerationId { get; init; }
    public Guid SectionId { get; init; }
    public int Ordinal { get; init; }
    public required string Text { get; init; }
    public int TokenCount { get; init; }
    public int? PageStart { get; init; }
    public int? PageEnd { get; init; }
}

/// <summary>At most one is active. One that is neither active nor retired is being rebuilt.</summary>
public sealed class IndexVersion
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string VectorCollection { get; init; }
    public required string Embedder { get; init; }
    public int Dimensions { get; init; }
    /// <summary>How documents were split and which keyword weights were used. Empty for indexes without keywords.</summary>
    public string Recipe { get; init; } = "";
    public bool IsActive { get; set; }
    /// <summary>Replaced, and waiting to be deleted.</summary>
    public bool Retired { get; set; }
}

public enum JobStage { Parse, Chunk, Index, Activate, Done }
public enum JobState { Pending, Running, Succeeded, Failed, Quarantined }

public sealed class Job
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid DocumentId { get; init; }
    public Guid GenerationId { get; init; }
    public JobStage Stage { get; set; }
    public JobState State { get; set; }
    public int Attempts { get; set; }
    public long NotBefore { get; set; }
    /// <summary>A running job whose lease has expired was interrupted and is picked up again.</summary>
    public long LeaseUntil { get; set; }
    public string? ErrorCode { get; set; }
    public long UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Progress and timing. Never contains document text.</summary>
public sealed class JobEvent
{
    public long Id { get; init; }
    public Guid JobId { get; init; }
    public long At { get; init; } = Clock.Now;
    public JobStage Stage { get; init; }
    public required string Code { get; init; }
    public long DurationMs { get; init; }
    public int Count { get; init; }
}

public sealed class Conversation
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid CollectionId { get; init; }
    public required string Title { get; set; }
    public long CreatedAt { get; init; } = Clock.Now;
    public long UpdatedAt { get; set; } = Clock.Now;
}

public enum MessageState { Answering, Done, Stopped, Failed }

/// <summary>One question and its answer.</summary>
public sealed class Message
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid ConversationId { get; init; }
    public required string Question { get; init; }
    /// <summary>The question that was searched for, after follow-ups were completed from the history.</summary>
    public string SearchedFor { get; set; } = "";
    /// <summary>Which documents the question was limited to, in words.</summary>
    public string Filter { get; set; } = "";
    public string Answer { get; set; } = "";
    public MessageState State { get; set; }
    public bool Refused { get; set; }
    /// <summary>Results of the automatic citation check, one per line.</summary>
    public string Problems { get; set; } = "";
    /// <summary>Each statement and whether the cited sources support it, as JSON. Null until the answer was checked.</summary>
    public string? Claims { get; set; }
    public string? ErrorCode { get; set; }
    /// <summary>The answer was erased because a document it was based on was deleted.</summary>
    public bool Erased { get; set; }
    public long RetrievalMs { get; set; }
    public long? FirstTokenMs { get; set; }
    public long TotalMs { get; set; }
    public long CreatedAt { get; init; } = Clock.Now;
    /// <summary>1 for helpful, -1 for not helpful.</summary>
    public int? Rating { get; set; }
    public string? Note { get; set; }
}

/// <summary>A passage the model was given for an answer. The text is a copy, so citations still work after the index is rebuilt.</summary>
public sealed class MessageSource
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid MessageId { get; init; }
    public Guid DocumentId { get; init; }
    public int Number { get; init; }
    public bool Cited { get; init; }
    public required string Title { get; init; }
    public required string Path { get; init; }
    public required string HeadingPath { get; init; }
    public int? PageStart { get; init; }
    public int? PageEnd { get; init; }
    public required string Text { get; init; }
    public int Tokens { get; init; }
    public float Score { get; init; }
    /// <summary>The date of the file when the answer was written.</summary>
    public DateOnly? Changed { get; init; }
}

public static class Clock
{
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    /// <summary>The day on this Mac's calendar.</summary>
    public static DateOnly Day(long time) => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime);
}
