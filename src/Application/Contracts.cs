using LocalRag.Domain;

namespace LocalRag.Application;

// The parser output described by contracts/parsed-document.schema.json.
public sealed record ParsedDocument(string SchemaVersion, string ParserVersion, string JobId, string SourceSha256, string Status,
    ParsedMetadata Metadata, IReadOnlyList<ParsedBlock> Blocks, IReadOnlyList<ParsedIssue> Warnings, IReadOnlyList<ParsedIssue> Errors);
public sealed record ParsedMetadata(string DetectedMediaType, string? Title, int? PageCount);
public sealed record ParsedBlock(int Order, string Type, string Text, IReadOnlyList<string> HeadingPath, int? HeadingLevel, ParsedLocation Location, ParsedTable? Table);
public sealed record ParsedLocation(int? Page, int? Slide, string? Sheet);
public sealed record ParsedTable(int RowCount, int ColumnCount, IReadOnlyList<ParsedCell> Cells);
public sealed record ParsedCell(int Row, int Column, string Text, bool IsHeader = false);
public sealed record ParsedIssue(string Code, string Message, int? Page);

public interface IDocumentParser
{
    Task<ParsedDocument> ParseAsync(Document document, CancellationToken ct);
}

public interface ITokenCounter
{
    Task<int[]> CountAsync(IReadOnlyList<string> texts, CancellationToken ct);
}

/// <summary>Gives access to embedding models other than the active one.</summary>
public interface IEmbedderFactory
{
    Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>> Create(int port);
}

/// <summary>Scores how well each text answers the question. Higher is better; the scale depends on the model.</summary>
public interface IReranker
{
    Task<float[]> ScoreAsync(string question, IReadOnlyList<string> texts, CancellationToken ct);
}

public interface IRerankerFactory
{
    IReranker Create(int port);
}

public sealed record VectorPoint(Guid Id, ReadOnlyMemory<float> Vector, KeywordVector Words, Guid DocumentId, Guid GenerationId, IReadOnlyCollection<Guid> Collections);
public sealed record VectorHit(Guid ChunkId, float Score);
public sealed record SearchHits(IReadOnlyList<VectorHit> ByMeaning, IReadOnlyList<VectorHit> ByWords);

public interface IVectorIndex
{
    Task EnsureCollectionAsync(IndexVersion index, CancellationToken ct);
    Task UpsertAsync(IndexVersion index, IReadOnlyList<VectorPoint> points, CancellationToken ct);
    /// <summary>Both filters are applied inside both searches, never afterwards.</summary>
    /// <param name="documents">The only documents that may be found, or null for all of them.</param>
    Task<SearchHits> SearchAsync(IndexVersion index, ReadOnlyMemory<float> query, KeywordVector words, IReadOnlyCollection<Guid> collections, IReadOnlyCollection<Guid>? documents, int limit, CancellationToken ct);
    Task SetCollectionsAsync(IndexVersion index, Guid documentId, IReadOnlyCollection<Guid> collections, CancellationToken ct);
    Task DeleteGenerationAsync(IndexVersion index, Guid generationId, CancellationToken ct);
    Task DeleteDocumentAsync(IndexVersion index, Guid documentId, CancellationToken ct);
    Task DropAsync(IndexVersion index, CancellationToken ct);
    Task<long> CountAsync(IndexVersion index, Guid? documentId, CancellationToken ct);
}

/// <param name="Detail">Says more than running or not, such as the free disk space.</param>
public sealed record ServiceStatus(string Name, string Purpose, bool Running, string? Detail = null);

/// <summary>Whether this Mac has room for more work.</summary>
public interface IMachine
{
    /// <summary>An error code while imports should wait, or null.</summary>
    string? Shortage();
}

/// <summary>Shows a file or folder in the Finder, without opening it.</summary>
public interface IFinder
{
    bool Reveal(string path);
}

public interface ISystemStatus
{
    Task<IReadOnlyList<ServiceStatus>> GetAsync(CancellationToken ct);
}

/// <summary>A processing failure with a code that is safe to log.</summary>
public sealed class RagException(string code, bool retry = false, Exception? inner = null) : Exception(code, inner)
{
    public string Code { get; } = code;
    public bool Retry { get; } = retry;
}

public static class SafeError
{
    /// <summary>Type and status only. Messages can contain document text or paths.</summary>
    public static string Describe(Exception error) => error switch
    {
        RagException known => known.Code,
        _ when IsDiskFull(error) => "disk_full",
        HttpRequestException http => $"unexpected_HttpRequestException_{http.StatusCode?.ToString() ?? http.HttpRequestError.ToString()}",
        _ when error.GetType().GetProperty("StatusCode")?.GetValue(error) is { } status => $"unexpected_{error.GetType().Name}_{status}",
        _ => $"unexpected_{error.GetType().Name}",
    };

    private static bool IsDiskFull(Exception error) => error is IOException && (error.HResult & 0xffff) == 28 // ENOSPC
        || error is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 13 } || error.InnerException is { } inner && IsDiskFull(inner);

    /// <summary>A model server or the search index is stopped or still starting. The document is not the problem.</summary>
    public static bool IsOutage(Exception error) => error switch
    {
        System.Net.Sockets.SocketException => true,
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.ServiceUnavailable } or HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded } => true,
        AggregateException many => many.InnerExceptions.Any(IsOutage),
        _ when error.GetType().GetProperty("StatusCode")?.GetValue(error)?.ToString() == "Unavailable" => true, // Qdrant
        _ when error.GetType().GetProperty("Status")?.GetValue(error) is 503 => true, // a model that is loading
        _ => error.InnerException is { } inner && IsOutage(inner),
    };
}
