using LocalRag.Application;
using LocalRag.Domain;
using LocalRag.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Qdrant.Client;
using Testcontainers.Qdrant;
using Xunit;

namespace LocalRag.Tests;

public sealed class QdrantFixture : IAsyncLifetime
{
    /// <summary>Where there is no Docker, such as on GitHub's Macs, the tests use a Qdrant that is already running and empty.</summary>
    private static readonly string? Running = Environment.GetEnvironmentVariable("LOCALRAG_TEST_QDRANT");
    private readonly QdrantContainer? _container = Running is null ? new QdrantBuilder("qdrant/qdrant:v1.20.3").Build() : null;
    public QdrantClient Client { get; private set; } = null!;
    public async ValueTask InitializeAsync()
    {
        if (_container is not null) await _container.StartAsync();
        Client = new QdrantClient(new Uri(Running ?? _container!.GetGrpcConnectionString()));
    }
    public ValueTask DisposeAsync() => _container?.DisposeAsync() ?? ValueTask.CompletedTask;
}

internal sealed class Factory(string path) : IDbContextFactory<RagDbContext>
{
    public RagDbContext CreateDbContext() { var b = new DbContextOptionsBuilder<RagDbContext>(); ServiceRegistration.Configure(b, path); return new RagDbContext(b.Options); }
}

/// <summary>Real SQLite and Qdrant, with a fake parser and fake models.</summary>
public sealed class PipelineTests(QdrantFixture qdrant) : IClassFixture<QdrantFixture>, IAsyncLifetime
{
    private readonly string _home = Directory.CreateTempSubdirectory("localrag-test-").FullName;
    private readonly FakeParser _parser = new();
    private readonly FakeEmbedder _embedder = new();
    private RagOptions _settings = null!;
    private Factory _factory = null!;
    private FileStore _files = null!;
    private LibraryService _library = null!;
    private JobProcessor _processor = null!;
    private AskService _ask = null!;
    private QdrantIndex _vectors = null!;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Configure(new RagOptions { Home = _home, Dimensions = 8, EmbedderVersion = "fake", ChunkTokens = 50, OverlapTokens = 0, EmbeddingBatch = 2, MinScore = 0.1, Reranker = "" });
        await using (var db = _factory.CreateDbContext()) await db.Database.MigrateAsync(Ct);
        await _library.ReconcileAsync(Ct);
    }

    private void Configure(RagOptions settings)
    {
        _settings = settings;
        var options = Options.Create(settings);
        _factory = new Factory(Path.Combine(_home, "rag.db"));
        _files = new FileStore(options);
        _parser.Root = _files.PathOf;
        _vectors = new QdrantIndex(qdrant.Client);
        _library = new LibraryService(_factory, _files, _vectors, options);
        _processor = new JobProcessor(_factory, _files, _parser, new WordCounter(), _embedder, _vectors, _library, options, NullLogger<JobProcessor>.Instance, _machine);
        _ask = new AskService(_factory, _library, _embedder, _vectors, new FakeReranker(), new WordCounter(), null!, options);
    }
    public ValueTask DisposeAsync() { Directory.Delete(_home, true); return ValueTask.CompletedTask; }

    private string Write(string name, string text)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_home, "originals")).FullName, name);
        File.WriteAllText(path, text);
        return path;
    }
    private async Task<string> Import(string path, string collection = "default", bool retry = false) => (await _library.ImportAsync(path, collection, retry, Ct)).Outcome;
    private async Task Drain() { while (await _processor.RunNextAsync(Ct)) { } }
    private async Task<long> Vectors() => await _vectors.CountAsync(await _library.ActiveIndexAsync(Ct), null, Ct);
    private async Task<IReadOnlyList<Passage>> Search(string text, string collection = "default") => await _ask.RetrieveAsync(text, collection, Ct);

    [Fact]
    public async Task Imports_a_file_and_finds_it()
    {
        Assert.Equal("queued", await Import(Write("a.md", "alpha facts")));
        await Drain();
        var found = Assert.Single(await Search("alpha facts"));
        Assert.Equal("alpha facts", found.Text);
        Assert.EndsWith("a.md", found.Path);
    }

    [Fact]
    public async Task Importing_again_creates_no_duplicates()
    {
        var path = Write("a.md", "alpha facts");
        await Import(path); await Drain();
        var before = await Vectors();
        Assert.Equal("unchanged", await Import(path));
        Assert.Equal("duplicate", await Import(Write("copy.md", "alpha facts")));
        await Drain();
        Assert.Equal(before, await Vectors());
        Assert.Single(await Search("alpha facts"));
    }

    [Fact]
    public async Task Deletion_leaves_nothing_behind()
    {
        const string secret = "zanzibar-secret-phrase";
        var path = Write("a.md", secret);
        await Import(path); await Drain();
        Assert.Equal(1, await _library.DeleteAsync(path, "default", Ct));

        Assert.Equal(0, await Vectors());
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_home, "files"), "*", SearchOption.AllDirectories));
        await using var db = _factory.CreateDbContext();
        Assert.Equal(0, await db.Documents.CountAsync(Ct) + await db.Chunks.CountAsync(Ct) + await db.Sections.CountAsync(Ct) + await db.Jobs.CountAsync(Ct) + await db.JobEvents.CountAsync(Ct));
        foreach (var file in Directory.EnumerateFiles(_home, "rag.db*"))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes, Ct);
            Assert.True(bytes.ToArray().AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(secret)) < 0, $"Deleted text is still in {Path.GetFileName(file)}");
        }
        Assert.True(File.Exists(path)); // the original is never touched
    }

    [Fact]
    public async Task Collections_are_separate_and_shared_files_survive_one_deletion()
    {
        var path = Write("a.md", "alpha facts");
        await Import(path, "work"); await Drain();
        await Import(Write("b.md", "other things"), "home"); await Drain();
        Assert.DoesNotContain(await Search("alpha facts", "home"), p => p.Text == "alpha facts");

        await Import(path, "home"); await Drain();
        Assert.Contains(await Search("alpha facts", "home"), p => p.Text == "alpha facts");
        await _library.DeleteAsync(path, "work", Ct);
        Assert.Empty(await Search("alpha facts", "work"));
        Assert.Contains(await Search("alpha facts", "home"), p => p.Text == "alpha facts");
    }

    [Fact]
    public async Task A_changed_file_replaces_the_old_version_only_when_ready()
    {
        var path = Write("a.md", "old version"); await Import(path); await Drain();
        File.WriteAllText(path, "new version"); await Import(path);
        Assert.Equal("old version", Assert.Single(await Search("old version")).Text);
        await Drain();
        Assert.Equal("new version", Assert.Single(await Search("old version")).Text);
        Assert.Equal(1, await Vectors());
    }

    [Fact]
    public async Task Resumes_in_the_middle_of_indexing()
    {
        await Import(Write("a.md", string.Join("\n", Enumerable.Range(0, 9).Select(i => $"paragraph {i} " + string.Join(" ", Enumerable.Repeat("word", 45))))));
        _embedder.FailAfterCalls = 2;
        await Drain();
        _embedder.FailAfterCalls = null;
        await MakeJobsDue();
        var parses = _parser.Calls;
        await Drain();
        Assert.Equal(parses, _parser.Calls); // finished stages are not repeated
        await using var db = _factory.CreateDbContext();
        Assert.Equal(JobState.Succeeded, (await db.Jobs.SingleAsync(Ct)).State);
        Assert.Equal(9, await Vectors());
    }

    [Fact]
    public async Task A_bad_file_is_reported_and_does_not_stop_others()
    {
        await Import(Write("bad.md", "CORRUPT")); await Import(Write("crash.md", "CRASH")); await Import(Write("good.md", "good text"));
        for (var i = 0; i < 4; i++) { await Drain(); await MakeJobsDue(); }
        await using var db = _factory.CreateDbContext();
        var states = await db.Jobs.OrderBy(j => j.Id).Select(j => new { j.State, j.ErrorCode, j.Attempts }).ToListAsync(Ct);
        Assert.Equal([JobState.Failed, JobState.Quarantined, JobState.Succeeded], states.Select(s => s.State));
        Assert.Equal((1, 3), (states[0].Attempts, states[1].Attempts));
        Assert.Equal("failed_before", await Import(Path.Combine(_home, "originals/bad.md")));
        Assert.Equal("queued", await Import(Path.Combine(_home, "originals/bad.md"), retry: true));
    }

    [Fact]
    public async Task An_outage_uses_up_no_attempts()
    {
        await Import(Write("a.md", "alpha facts")); await Import(Write("b.md", "beta facts"));
        _embedder.Error = new HttpRequestException(HttpRequestError.ConnectionError, "refused");
        for (var i = 0; i < 6; i++) Assert.Equal("service_unavailable", (await Assert.ThrowsAsync<RagException>(() => _processor.RunNextAsync(Ct))).Code);
        await using var db = _factory.CreateDbContext();
        Assert.All(await db.Jobs.AsNoTracking().ToListAsync(Ct), j => Assert.Equal((JobState.Pending, 0), (j.State, j.Attempts)));
        _embedder.Error = null;
        await Drain();
        Assert.All(await db.Jobs.AsNoTracking().ToListAsync(Ct), j => Assert.Equal((JobState.Succeeded, null), (j.State, j.ErrorCode)));
        Assert.Equal(2, await Vectors());
    }

    [Theory]
    [InlineData("disk_full")]
    [InlineData("memory_low")]
    public async Task Imports_wait_while_the_Mac_is_short_of_space_or_memory(string shortage)
    {
        await Import(Write("a.md", "alpha facts"));
        _machine.Problem = shortage;
        Assert.Equal(shortage, (await Assert.ThrowsAsync<RagException>(() => _processor.RunNextAsync(Ct))).Code);
        _machine.Problem = null;
        await Drain();
        Assert.Single(await Search("alpha facts"));
    }

    [Fact]
    public void Outages_and_a_full_disk_are_recognised()
    {
        Assert.True(SafeError.IsOutage(new AggregateException(new InvalidOperationException("x", new System.Net.Sockets.SocketException(61)))));
        Assert.True(SafeError.IsOutage(new Grpc.Core.RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.Unavailable, ""))));
        Assert.False(SafeError.IsOutage(new Grpc.Core.RpcException(new Grpc.Core.Status(Grpc.Core.StatusCode.InvalidArgument, ""))));
        Assert.False(SafeError.IsOutage(new HttpRequestException("bad", null, System.Net.HttpStatusCode.BadRequest)));
        Assert.Equal("disk_full", SafeError.Describe(new IOException("No space left on device : '/secret/name'", 28)));
        Assert.InRange(Machine.MemoryPressure(), 1, 4);
    }

    private readonly FakeMachine _machine = new();
    private sealed class FakeMachine : IMachine { public string? Problem; public string? Shortage() => Problem; }

    [Fact]
    public async Task Rebuilds_vectors_that_were_lost()
    {
        await Import(Write("a.md", "alpha facts")); await Drain();
        await using (var db = _factory.CreateDbContext()) await _vectors.DeleteDocumentAsync(await _library.ActiveIndexAsync(Ct), (await db.Documents.SingleAsync(Ct)).Id, Ct);
        Assert.Empty(await Search("alpha facts"));
        Assert.Equal(1, await _library.ReconcileAsync(Ct));
        await Drain();
        Assert.Single(await Search("alpha facts"));
    }

    [Fact]
    public async Task Finds_exact_codes_only_in_the_chosen_collection()
    {
        await Import(Write("a.md", "valve HX-4002 pressure"), "work");
        await Import(Write("b.md", "valve HX-4003 pressure"), "home");
        await Drain();
        var index = await _library.ActiveIndexAsync(Ct);
        await using var db = _factory.CreateDbContext();
        var home = await db.Collections.SingleAsync(c => c.Name == "home", Ct);
        // The fake meaning vector points nowhere useful, so this exercises the filter inside the keyword search.
        var hits = await _vectors.SearchAsync(index, new float[] { 1, 0, 0, 0, 0, 0, 0, 0 }, KeywordEncoder.Query("HX-4002"), [home.Id], null, 10, Ct);
        var other = await db.Chunks.SingleAsync(c => c.Text.Contains("4002"), Ct);
        Assert.DoesNotContain(hits.ByWords.Concat(hits.ByMeaning), h => h.ChunkId == other.Id);
        Assert.Single(hits.ByWords); // "HX" alone matches the other code
        Assert.Contains("HX-4002", (await Search("HX-4002", "work"))[0].Text);
    }

    [Fact]
    public async Task The_reranker_decides_the_final_order()
    {
        await Import(Write("a.md", "pump pump pump")); await Import(Write("b.md", "pump best"));
        await Drain();
        Assert.Equal("pump pump pump", (await Search("pump"))[0].Text);
        Use(s => s.Reranker = "bge");
        Assert.Equal("pump best", (await Search("pump"))[0].Text);
    }

    [Fact]
    public async Task A_rebuild_keeps_search_working_and_then_removes_the_old_index()
    {
        var words = string.Join("\n", Enumerable.Range(0, 6).Select(i => $"part{i} " + string.Join(" ", Enumerable.Repeat("word", 19))));
        var a = Write("a.md", words);
        await Import(a); await Import(Write("bad.md", "CORRUPT")); await Drain();
        Assert.Equal(3, await Vectors());
        Assert.False(await _library.StartRebuildAsync(Ct)); // nothing changed
        var old = await _library.ActiveIndexAsync(Ct);
        var parses = _parser.Calls;

        Use(s => s.ChunkTokens = 20);
        Assert.True(await _library.StartRebuildAsync(Ct));
        Assert.True(await _processor.RunNextAsync(Ct)); // queues the work
        await Import(Write("late.md", "late arrival")); // arrives in the middle
        Assert.Equal(old.Id, (await _library.ActiveIndexAsync(Ct)).Id);
        Assert.NotEmpty(await Search("part3"));
        await Drain();

        var index = await _library.ActiveIndexAsync(Ct);
        Assert.NotEqual(old.Id, index.Id);
        Assert.Equal(7, await Vectors()); // six smaller passages and the late one
        Assert.NotEmpty(await Search("part3"));
        Assert.Contains(await Search("late arrival"), p => p.Text == "late arrival");
        Assert.False(await qdrant.Client.CollectionExistsAsync(old.VectorCollection, Ct));
        Assert.Equal(parses + 1, _parser.Calls); // only the late file was parsed
        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.IndexVersions.CountAsync(Ct));
        Assert.Equal(7, await db.Chunks.CountAsync(Ct));

        // A file that failed before the rebuild can still be retried, and deletion still finds everything.
        Assert.Equal("queued", await Import(Path.Combine(_home, "originals/bad.md"), retry: true));
        await _library.DeleteAsync(a, "default", Ct);
        Assert.Equal(1, await Vectors());
    }

    [Fact]
    public async Task A_failed_rebuild_leaves_the_old_index_in_use_and_can_be_retried()
    {
        await Import(Write("a.md", "alpha facts")); await Drain();
        var old = await _library.ActiveIndexAsync(Ct);
        Use(s => s.ChunkTokens = 20);
        await _library.StartRebuildAsync(Ct);
        _embedder.FailAfterCalls = 0;
        for (var i = 0; i < 4; i++) { await Drain(); await MakeJobsDue(); }
        _embedder.FailAfterCalls = null;
        Assert.Equal(old.Id, (await _library.ActiveIndexAsync(Ct)).Id);
        Assert.Single(await Search("alpha facts"));

        await _library.StartRebuildAsync(Ct);
        await Drain();
        Assert.NotEqual(old.Id, (await _library.ActiveIndexAsync(Ct)).Id);
        Assert.Single(await Search("alpha facts"));
    }

    [Fact]
    public async Task An_index_from_before_keyword_search_still_works()
    {
        await using (var db = _factory.CreateDbContext()) await db.IndexVersions.ExecuteUpdateAsync(s => s.SetProperty(i => i.Recipe, ""), Ct);
        await Import(Write("a.md", "alpha facts")); await Drain();
        Assert.Single(await Search("alpha facts"));
        Assert.True(await _library.StartRebuildAsync(Ct));
        await Drain();
        Assert.Single(await Search("alpha facts"));
        Assert.NotEqual("", (await _library.ActiveIndexAsync(Ct)).Recipe);
    }

    private async Task<(string Folder, FolderSync Sync)> Watched()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_home, "watched")).FullName;
        var collection = await _library.CreateCollectionAsync("watched", Ct);
        await using var db = _factory.CreateDbContext();
        await db.Collections.Where(c => c.Id == collection.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Folder, folder), Ct);
        return (folder, new FolderSync(_factory, _library, NullLogger<FolderSync>.Instance));
    }
    private async Task Sync(FolderSync sync, long now = 0) { await sync.RunAsync(now, Ct); await sync.RunAsync(now, Ct); await Drain(); }
    private static readonly long Later = (long)FolderSync.Grace.TotalMilliseconds + 1;

    [Fact]
    public async Task A_watched_folder_is_followed()
    {
        var (folder, sync) = await Watched();
        var (a, b) = (Path.Combine(folder, "a.md"), Path.Combine(folder, "b.txt"));
        File.WriteAllText(a, "alpha facts"); File.WriteAllText(b, "beta facts");
        Assert.Equal(0, await sync.RunAsync(0, Ct)); // it may still be growing
        await Sync(sync);
        Assert.Contains(await Search("alpha facts", "watched"), p => p.Text == "alpha facts");
        Assert.Equal(0, await sync.RunAsync(0, Ct)); // nothing to do

        File.WriteAllText(a, "gamma facts changed");
        await Sync(sync);
        Assert.DoesNotContain(await Search("alpha facts", "watched"), p => p.Text == "alpha facts");
        Assert.Contains(await Search("gamma facts changed", "watched"), p => p.Text == "gamma facts changed");

        File.Delete(a);
        await Sync(sync);
        Assert.Equal(2, await Vectors()); // it may come back
        await Sync(sync, Later);
        Assert.Equal(1, await Vectors());
        Assert.Single(Directory.EnumerateFiles(Path.Combine(_home, "files"), "*", SearchOption.AllDirectories), f => !f.EndsWith(".json"));
    }

    [Fact]
    public async Task A_renamed_file_keeps_its_tags_and_is_not_read_again()
    {
        var (folder, sync) = await Watched();
        var old = Path.Combine(folder, "a.md"); File.WriteAllText(old, "alpha facts");
        await Sync(sync);
        Guid id;
        await using (var db = _factory.CreateDbContext()) id = (await db.Sources.SingleAsync(Ct)).Id;
        await _library.SetTagsAsync(id, [" Finance ", "finance", "2026"], Ct);
        var parses = _parser.Calls;
        File.Move(old, Path.Combine(folder, "better name.md"));
        await Sync(sync); await Sync(sync, Later);
        Assert.Equal(parses, _parser.Calls);
        var found = Assert.Single(await _ask.RetrieveAsync("alpha facts", "watched", Ct, new(Tags: ["Finance"])));
        Assert.EndsWith("better name.md", found.Path);
    }

    [Fact]
    public async Task A_removed_document_stays_away_until_it_is_added_again()
    {
        var (folder, sync) = await Watched();
        var path = Path.Combine(folder, "a.md"); File.WriteAllText(path, "alpha facts");
        await Sync(sync);
        await _library.DeleteAsync(path, "watched", Ct);
        File.WriteAllText(path, "alpha facts again");
        await Sync(sync);
        Assert.Equal(0, await Vectors());
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_home, "files"), "*", SearchOption.AllDirectories));
        Assert.Equal("queued", await Import(path, "watched"));
        await Drain();
        Assert.Equal(1, await Vectors());
    }

    [Fact]
    public async Task A_missing_disk_or_an_emptied_folder_deletes_nothing()
    {
        var (folder, sync) = await Watched();
        File.WriteAllText(Path.Combine(folder, "a.md"), "alpha facts"); File.WriteAllText(Path.Combine(folder, "b.md"), "beta facts");
        await Sync(sync);
        Directory.Move(folder, folder + "-away");
        await Sync(sync); await Sync(sync, Later);
        Directory.CreateDirectory(folder);
        await Sync(sync); await Sync(sync, Later);
        Assert.Equal(2, await Vectors());
    }

    [Fact]
    public async Task Reading_again_replaces_the_old_text_and_keeps_search_working()
    {
        await Import(Write("a.md", "alpha facts")); await Import(Write("b.md", "beta facts")); await Drain();
        _parser.Suffix = " improved";
        Assert.Equal(2, await _library.ReadAgainAsync(null, Ct));
        Assert.Equal(0, await _library.ReadAgainAsync(null, Ct)); // already queued
        Assert.Contains(await Search("alpha facts"), p => p.Text == "alpha facts");
        await Drain();
        Assert.Contains(await Search("alpha facts"), p => p.Text == "alpha facts improved");
        Assert.Equal(2, await Vectors());
        await using var db = _factory.CreateDbContext();
        Assert.Equal(2, await db.Generations.CountAsync(Ct));
    }

    [Fact]
    public async Task Filters_limit_the_search_itself()
    {
        var (a, b) = (Write("a.md", "valve pressure report"), Write("b.csv", "valve pressure table"));
        File.SetLastWriteTime(a, new DateTime(2025, 3, 1)); File.SetLastWriteTime(b, new DateTime(2026, 3, 1, 23, 0, 0));
        await Import(a); await Import(b); await Drain();
        async Task<string[]> Names(SearchFilter filter) => [.. (await _ask.RetrieveAsync("valve pressure", "default", Ct, filter)).Select(p => Path.GetFileName(p.Path)).Order()];
        Assert.Equal(["a.md", "b.csv"], await Names(new()));
        Assert.Equal(["b.csv"], await Names(new(Types: ["spreadsheet"])));
        Assert.Equal(["a.md"], await Names(new(To: new(2025, 12, 31))));
        Assert.Equal(["b.csv"], await Names(new(From: new(2026, 3, 1), To: new(2026, 3, 1))));
        Assert.Equal("filter_matches_nothing", (await Assert.ThrowsAsync<RagException>(() => Names(new(Tags: ["none"])))).Code);

        // The limit applies inside the index: even a search for one hit returns the allowed document.
        var index = await _library.ActiveIndexAsync(Ct);
        await using var db = _factory.CreateDbContext();
        var (collection, document) = (await db.Collections.SingleAsync(Ct), await db.Documents.SingleAsync(d => d.MediaType == "text/csv", Ct));
        var hits = await _vectors.SearchAsync(index, new float[] { 1, 1, 1, 1, 1, 1, 1, 1 }, KeywordEncoder.Query("valve pressure report"), [collection.Id], [document.Id], 1, Ct);
        var allowed = await db.Chunks.SingleAsync(c => c.Text.Contains("table"), Ct);
        Assert.All(hits.ByWords.Concat(hits.ByMeaning), h => Assert.Equal(allowed.Id, h.ChunkId));
        Assert.Single(hits.ByWords);
        Assert.Equal(([], []), ((IEnumerable<VectorHit>, IEnumerable<VectorHit>))await Empty());
        async Task<(IEnumerable<VectorHit>, IEnumerable<VectorHit>)> Empty() { var none = await _vectors.SearchAsync(index, new float[8], KeywordEncoder.Query("valve"), [collection.Id], [], 10, Ct); return (none.ByMeaning, none.ByWords); }
    }

    private void Use(Action<RagOptions> change) { change(_settings); Configure(_settings); }

    private async Task MakeJobsDue() { await using var db = _factory.CreateDbContext(); await db.Jobs.ExecuteUpdateAsync(s => s.SetProperty(j => j.NotBefore, 0), Ct); }

    private sealed class FakeParser : IDocumentParser
    {
        public int Calls;
        public string Suffix = "";
        public async Task<ParsedDocument> ParseAsync(Document document, CancellationToken ct)
        {
            Calls++;
            var text = await File.ReadAllTextAsync(Root(document.Sha256), ct);
            var code = text switch { "CORRUPT" => "corrupt_file", "CRASH" => "parser_crashed", _ => null };
            return new("1.0", "fake", "", document.Sha256, code is null ? "succeeded" : "failed", new(document.MediaType, null, null),
                code is null ? [.. text.Split('\n').Select((line, i) => new ParsedBlock(i, "paragraph", line + Suffix, [], null, new(null, null, null), null))] : [], [], code is null ? [] : [new(code, "", null)]);
        }
        public Func<string, string> Root = _ => throw new InvalidOperationException();
    }
    /// <summary>Likes the word "best".</summary>
    private sealed class FakeReranker : IRerankerFactory, IReranker
    {
        public IReranker Create(int port) => this;
        public Task<float[]> ScoreAsync(string question, IReadOnlyList<string> texts, CancellationToken ct) => Task.FromResult(texts.Select(t => t.Contains("best") ? 1f : 0f).ToArray());
    }
    private sealed class WordCounter : ITokenCounter
    {
        public Task<int[]> CountAsync(IReadOnlyList<string> texts, CancellationToken ct) => Task.FromResult(texts.Select(t => t.Split(' ').Length).ToArray());
    }
    /// <summary>Gives the same vector to the same words, so similar texts are close.</summary>
    private sealed class FakeEmbedder : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int? FailAfterCalls;
        public Exception? Error;
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken ct = default)
        {
            if (Error is not null) throw Error;
            if (FailAfterCalls is { } left && (FailAfterCalls = left - 1) < 0) throw new HttpRequestException("model server stopped");
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(values.Select(v =>
            {
                var vector = new float[8];
                foreach (var word in v.Split(' ', '\n')) vector[word.Aggregate(7, (h, c) => (h * 31 + c) & 0xffff) % 8] += 1;
                return new Embedding<float>(vector);
            })));
        }
        public object? GetService(Type type, object? key = null) => null;
        public void Dispose() { }
    }
}
