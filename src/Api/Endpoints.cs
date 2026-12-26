using System.Text.Json;
using LocalRag.Application;
using LocalRag.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace LocalRag.Api;

public sealed record NameRequest(string Name);
public sealed record FolderRequest(string Folder);
public sealed record SearchRequest(Guid CollectionId, string Question, SearchFilter? Filter = null);
public sealed record TagsRequest(IReadOnlyList<string> Tags);
public sealed record WatchRequest(bool On);
/// <param name="ConversationId">Continues a conversation. Leave it out to start one.</param>
/// <param name="Filter">Limits the question to some documents, by type, date, or tag.</param>
public sealed record AskRequest(Guid CollectionId, string Question, Guid? ConversationId = null, SearchFilter? Filter = null);
/// <param name="Rating">1 for helpful, -1 for not helpful, null to remove the rating.</param>
public sealed record FeedbackRequest(int? Rating, string? Note = null);

internal static class Errors
{
    /// <summary>Answers with a plain explanation. Exception messages can contain document text, so they are never sent or logged.</summary>
    public static async Task WriteAsync(HttpContext context)
    {
        var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        var code = error is null ? "unknown" : SafeError.Describe(error);
        context.Response.StatusCode = error switch
        {
            BadHttpRequestException bad => bad.StatusCode,
            RagException { Code: "unknown_collection" or "unknown_conversation" } => 404,
            RagException { Code: "collection_exists" } => 409,
            RagException => 400,
            IOException => 507,
            _ => 503,
        };
        if (error is not RagException and not BadHttpRequestException) context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("LocalRag.Api").LogWarning("Request failed: {Code}", code);
        await context.Response.WriteAsJsonAsync(new { Error = code, Message = ErrorText.Explain(code) });
    }
}

internal static class Endpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void MapLocalApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1");

        var collections = api.MapGroup("/collections").WithTags("Collections");
        collections.MapGet("", (LibraryQueries q, CancellationToken ct) => q.CollectionsAsync(ct)).WithSummary("List collections");
        collections.MapPost("", async (NameRequest r, LibraryService s, CancellationToken ct) => { var c = await s.CreateCollectionAsync(r.Name, ct); return TypedResults.Created($"/api/v1/collections/{c.Id}", c); }).WithSummary("Create a collection");
        collections.MapPut("/{id:guid}", async (Guid id, NameRequest r, LibraryService s, CancellationToken ct) => Found(await s.RenameCollectionAsync(id, r.Name, ct))).WithSummary("Rename a collection");
        collections.MapDelete("/{id:guid}", async (Guid id, LibraryService s, CancellationToken ct) => Found(await s.DeleteCollectionAsync(id, ct))).WithSummary("Delete a collection with its documents and conversations");

        collections.MapGet("/{id:guid}/documents", (Guid id, LibraryQueries q, CancellationToken ct, string? search = null, DocumentStatus? status = null, int page = 0) => q.DocumentsAsync(id, search, status, page, ct)).WithSummary("List documents, 50 per page");
        collections.MapPost("/{id:guid}/documents", UploadAsync).WithSummary("Add one file, sent as the request body").WithDescription("The file is saved in the collection's folder. The name may include folders, such as manuals/pump.pdf. A different file with the same name is kept, and the new one gets a number.")
            .Accepts<Stream>("application/octet-stream");
        collections.MapGet("/{id:guid}/folder", async (Guid id, CollectionFolders f, CancellationToken ct) => new FolderRequest(await f.GetAsync(id, ct))).WithSummary("Show where the collection's files are kept");
        collections.MapPut("/{id:guid}/folder", async (Guid id, FolderRequest r, CollectionFolders f, CancellationToken ct) => { await f.SetAsync(id, r.Folder, ct); return Results.NoContent(); }).WithSummary("Change the folder for new files. Existing files are not moved.");
        collections.MapPost("/{id:guid}/scan", async (Guid id, CollectionFolders f, CancellationToken ct) => (await f.ScanAsync(id, ct)).GroupBy(r => r.Outcome).ToDictionary(g => g.Key, g => g.Count())).WithSummary("Import new and changed files from the folder");
        collections.MapPut("/{id:guid}/watch", async (Guid id, WatchRequest r, CollectionFolders f, CancellationToken ct) => { await f.WatchAsync(id, r.On, ct); return Results.NoContent(); }).WithSummary("Follow the folder automatically, or stop").WithDescription("While on, new, changed, renamed, and deleted files are picked up without a scan.");
        collections.MapGet("/{id:guid}/filters", (Guid id, LibraryQueries q, CancellationToken ct) => q.FilterChoicesAsync(id, ct)).WithSummary("List the file types and tags that a question can be limited to");
        collections.MapPost("/{id:guid}/reveal", async (Guid id, CollectionFolders f, IFinder finder, CancellationToken ct) => Found(finder.Reveal(await f.GetAsync(id, ct)))).WithSummary("Show the folder in the Finder");
        api.MapDelete("/sources/{id:guid}", async (Guid id, LibraryService s, CancellationToken ct) => Found(await s.DeleteSourceAsync(id, ct))).WithTags("Documents").WithSummary("Remove a document from its collection");
        api.MapPut("/sources/{id:guid}/tags", async (Guid id, TagsRequest r, LibraryService s, CancellationToken ct) => Found(await s.SetTagsAsync(id, r.Tags, ct))).WithTags("Documents").WithSummary("Replace the tags of a document");
        api.MapPost("/sources/{id:guid}/retry", async (Guid id, LibraryService s, CancellationToken ct) => Found(await s.RetryAsync(id, ct))).WithTags("Documents").WithSummary("Process a failed document again");
        api.MapGet("/documents/{id:guid}/file", FileAsync).WithTags("Documents").WithSummary("Get the stored copy of a document");

        api.MapPost("/search", async (SearchRequest r, AskService ask, LibraryQueries q, CancellationToken ct) => await ask.RetrieveAsync(r.Question, await NameAsync(r.CollectionId, q, ct), ct, r.Filter)).WithTags("Questions").WithSummary("Find passages without writing an answer");
        api.MapPost("/ask", AskAsync).WithTags("Questions").WithSummary("Ask a question").WithDescription("Streams server-sent events: started, sources, text (many), then done or failed.").Produces<string>(200, "text/event-stream");
        api.MapPut("/messages/{id:guid}/feedback", async (Guid id, FeedbackRequest r, ChatService c, CancellationToken ct) => Found(await c.RateAsync(id, r.Rating, r.Note, ct))).WithTags("Questions").WithSummary("Rate an answer");
        api.MapPost("/messages/{id:guid}/check", async (Guid id, ChatService c, CancellationToken ct) => await c.CheckAsync(id, ct) is { } claims ? Results.Ok(claims) : Results.NoContent()).WithTags("Questions").WithSummary("Check an answer against its sources").WithDescription("Returns each statement and whether the cited sources support it, or nothing for an answer without statements.").Produces<IReadOnlyList<CheckedClaim>>();

        var conversations = api.MapGroup("/conversations").WithTags("Conversations");
        conversations.MapGet("", (ChatService c, CancellationToken ct) => c.ListAsync(200, ct)).WithSummary("List the 200 most recent conversations");
        conversations.MapGet("/{id:guid}", async (Guid id, ChatService c, CancellationToken ct) => await c.GetAsync(id, ct) is { } found ? Results.Ok(found) : Results.NotFound()).Produces<ConversationDetail>().WithSummary("Get a conversation with its sources");
        conversations.MapDelete("/{id:guid}", async (Guid id, ChatService c, CancellationToken ct) => Found(await c.DeleteAsync(id, ct) > 0)).WithSummary("Delete a conversation");
        conversations.MapDelete("", async (ChatService c, CancellationToken ct) => { await c.DeleteAsync(null, ct); return Results.NoContent(); }).WithSummary("Delete all conversations");

        api.MapGet("/status", async (ISystemStatus s, LibraryService l, CancellationToken ct) => new SystemReport(await s.GetAsync(ct), await l.NeedsRebuildAsync(ct), await l.RebuildStatusAsync(ct))).WithTags("System").WithSummary("Show services and the index");
        api.MapPost("/index/rebuild", async (LibraryService l, CancellationToken ct) => new { Started = await l.StartRebuildAsync(ct) }).WithTags("System").WithSummary("Rebuild the index after a settings change");
    }

    private static IResult Found(bool found) => found ? Results.NoContent() : Results.NotFound();

    private static async Task<string> NameAsync(Guid id, LibraryQueries queries, CancellationToken ct) =>
        (await queries.CollectionsAsync(ct)).FirstOrDefault(c => c.Id == id)?.Name ?? throw new RagException("unknown_collection");

    private static async Task<IResult> UploadAsync(Guid id, string name, HttpContext context, CollectionFolders folders, IOptions<RagOptions> options, CancellationToken ct)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = options.Value.MaxFileBytes;
        var result = await folders.AddAsync(id, name, context.Request.Body, ct);
        return Results.Ok(new { result.Outcome, Name = Path.GetFileName(result.Path) });
    }

    private static async Task<IResult> FileAsync(Guid id, LibraryQueries queries, FileStore files, HttpContext context, CancellationToken ct)
    {
        if (await queries.FileAsync(id, ct) is not { } found || !File.Exists(files.PathOf(found.Sha))) return Results.NotFound();
        // PDFs open in the browser's viewer, so a citation can jump to its page. Everything else is only downloaded.
        var pdf = found.MediaType == "application/pdf";
        return pdf ? Results.File(files.PathOf(found.Sha), "application/pdf", enableRangeProcessing: true)
            : Results.File(files.PathOf(found.Sha), "application/octet-stream", found.Name);
    }

    private static async Task AskAsync(AskRequest request, ChatService chat, HttpContext context, CancellationToken ct)
    {
        await using var events = chat.AskAsync(request.CollectionId, request.ConversationId, request.Question, ct, request.Filter).GetAsyncEnumerator(ct);
        if (!await events.MoveNextAsync()) return; // a refused request fails here, before streaming starts
        context.Response.ContentType = "text/event-stream";
        do
        {
            var (name, data) = events.Current switch
            {
                AnswerStarted e => ("started", (object)e),
                AnswerSources e => ("sources", e),
                AnswerStep e => ("step", new { Stage = e.Stage.ToString() }),
                AnswerText e => ("text", e),
                AnswerRevised e => ("revised", e),
                AnswerDone e => ("done", new { e.Answer, e.Refused, e.Problems, Cited = e.Cited.Select(c => c.Label), e.RetrievalMs, e.FirstTokenMs, e.TotalMs, e.Revised, Unsupported = e.Claims?.Count(c => !c.Supported) }),
                AnswerFailed e => ("failed", e),
                _ => ("", null!),
            };
            await context.Response.WriteAsync($"event: {name}\ndata: {JsonSerializer.Serialize(data, data.GetType(), Json)}\n\n", ct);
            await context.Response.Body.FlushAsync(ct);
        } while (await events.MoveNextAsync());
    }
}

public sealed record SystemReport(IReadOnlyList<ServiceStatus> Services, bool IndexOutOfDate, RebuildStatus? Rebuild);
