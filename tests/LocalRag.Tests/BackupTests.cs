using System.Text;
using LocalRag.Application;
using LocalRag.Domain;
using LocalRag.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace LocalRag.Tests;

public sealed class BackupTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";
    private const string Text = "the zanzibar contract ends in May";
    private readonly string _home = Directory.CreateTempSubdirectory("localrag-backup-").FullName;
    private readonly string _outside = Directory.CreateTempSubdirectory("localrag-backup-out-").FullName;
    private string Saved => Path.Combine(_outside, "library.lrbackup");
    private Factory _factory = null!;
    private FileStore _files = null!;
    private LibraryBackup _backup = null!;
    private string _sha = "";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var options = Options.Create(new RagOptions { Home = _home });
        (_factory, _files) = (new Factory(Path.Combine(_home, "rag.db")), new FileStore(options));
        _backup = new LibraryBackup(_factory, _files, options) { Iterations = 1000 };
        await using var db = _factory.CreateDbContext();
        await db.Database.MigrateAsync(Ct);

        Directory.CreateDirectory(Path.Combine(_outside, "docs"));
        foreach (var name in new[] { "kept.txt", "lost.txt" }) await File.WriteAllTextAsync(Path.Combine(_outside, "docs", name), name + Text, Ct);
        var collection = new Collection { Name = "work", Folder = Path.Combine(_outside, "docs"), Watch = true };
        db.Add(collection);
        foreach (var path in Directory.EnumerateFiles(Path.Combine(_outside, "docs")))
        {
            var (sha, size) = await _files.ImportAsync(path, Ct);
            await File.WriteAllTextAsync(_files.ParsedPathOf(sha), "{}", Ct);
            var document = new Document { Sha256 = sha, MediaType = "text/plain", SizeBytes = size };
            db.AddRange(document, new Source { CollectionId = collection.Id, Path = path, DocumentId = document.Id });
            _sha = sha;
        }
        var conversation = new Conversation { CollectionId = collection.Id, Title = "Contract" };
        db.AddRange(conversation, new Message { ConversationId = conversation.Id, Question = "When does it end?", Answer = Text });
        await db.SaveChangesAsync(Ct);
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(_home, "eval")).FullName, "mine.json"), "[]", Ct);
        Directory.CreateDirectory(Path.Combine(_home, "qdrant/storage"));
        Directory.CreateDirectory(Path.Combine(_home, "secrets"));
        await File.WriteAllTextAsync(Path.Combine(_home, "secrets/api.key"), "top-secret-key", Ct);
    }

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_home, true);
        Directory.Delete(_outside, true);
        return ValueTask.CompletedTask;
    }

    private async Task<RestoreResult> RestoreAsync(string? file = null)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // the other programs are stopped
        return await _backup.RestoreAsync(file ?? Saved, Password, Ct);
    }

    [Fact]
    public async Task A_lost_library_comes_back_complete()
    {
        var info = await _backup.CreateAsync(Saved, Password, Ct);
        Assert.Equal((2, 1), (info.Documents, info.Conversations));
        var original = await File.ReadAllBytesAsync(_files.PathOf(_sha), Ct);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in Directory.EnumerateFiles(_home, "rag.db*")) File.Delete(file);
        foreach (var folder in new[] { "files", "eval", "qdrant" }) Directory.Delete(Path.Combine(_home, folder), true);

        Assert.Null((await RestoreAsync()).Previous);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(Text, (await db.Messages.SingleAsync(Ct)).Answer);
        Assert.Equal(2, await db.Sources.CountAsync(Ct));
        Assert.Equal(original, await File.ReadAllBytesAsync(_files.PathOf(_sha), Ct));
        Assert.True(File.Exists(_files.ParsedPathOf(_sha)) && File.Exists(Path.Combine(_home, "eval/mine.json")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_home, "rag.db")));
    }

    [Fact]
    public async Task The_library_from_before_is_kept()
    {
        await _backup.CreateAsync(Saved, Password, Ct);
        await using (var db = _factory.CreateDbContext()) await db.Messages.ExecuteUpdateAsync(s => s.SetProperty(m => m.Answer, "newer"), Ct);
        var previous = (await RestoreAsync()).Previous!;
        await using (var db = _factory.CreateDbContext()) Assert.Equal(Text, (await db.Messages.SingleAsync(Ct)).Answer);
        await using (var db = new Factory(Path.Combine(previous, "rag.db")).CreateDbContext()) Assert.Equal("newer", (await db.Messages.SingleAsync(Ct)).Answer);
        Assert.True(Directory.Exists(Path.Combine(previous, "qdrant/storage")) && Directory.Exists(Path.Combine(previous, "files")));
        Assert.False(Directory.Exists(Path.Combine(_home, "qdrant/storage"))); // rebuilt by the worker
        Assert.True(File.Exists(Path.Combine(_home, "secrets/api.key")));
    }

    [Fact]
    public async Task A_folder_that_lost_files_is_no_longer_followed()
    {
        await _backup.CreateAsync(Saved, Password, Ct);
        Assert.Empty((await RestoreAsync()).NoLongerFollowed);
        File.Delete(Path.Combine(_outside, "docs/lost.txt"));
        await Task.Delay(1100, Ct); // the folder for the previous library is named after the second
        Assert.Equal(["work"], (await RestoreAsync()).NoLongerFollowed);
        await using var db = _factory.CreateDbContext();
        Assert.False((await db.Collections.SingleAsync(Ct)).Watch);
    }

    [Fact]
    public async Task The_file_reveals_nothing_without_the_password()
    {
        await _backup.CreateAsync(Saved, Password, Ct);
        var bytes = await File.ReadAllBytesAsync(Saved, Ct);
        foreach (var hidden in new[] { "zanzibar", "rag.db", "manifest", "top-secret-key", _sha })
            Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(hidden)) < 0, hidden);
        Assert.Equal("backup_password_wrong", (await Assert.ThrowsAsync<RagException>(() => _backup.CheckAsync(Saved, "another password", Ct))).Code);
        Assert.Empty(Directory.EnumerateDirectories(_home, "*-work-*")); // the plain copy of the database is gone
        Assert.Single(Directory.EnumerateFiles(_outside, "*lrbackup*"));
    }

    [Theory]
    [InlineData("cut")]
    [InlineData("changed")]
    [InlineData("longer")]
    public async Task A_damaged_backup_changes_nothing(string damage)
    {
        await _backup.CreateAsync(Saved, Password, Ct);
        var bytes = await File.ReadAllBytesAsync(Saved, Ct);
        if (damage == "changed") bytes[^40] ^= 1;
        await File.WriteAllBytesAsync(Saved, damage switch { "cut" => bytes[..^10], "longer" => [.. bytes, 0], _ => bytes }, Ct);
        await Assert.ThrowsAsync<RagException>(() => _backup.CheckAsync(Saved, Password, Ct));
        await Assert.ThrowsAsync<RagException>(() => RestoreAsync());
        await using var db = _factory.CreateDbContext();
        Assert.Equal(2, await db.Documents.CountAsync(Ct));
        Assert.Empty(Directory.EnumerateDirectories(_home, "before-restore-*"));
    }

    [Fact]
    public async Task Restoring_while_the_worker_runs_is_refused()
    {
        await _backup.CreateAsync(Saved, Password, Ct);
        Directory.CreateDirectory(Path.Combine(_home, "run"));
        await using var worker = new FileStream(Path.Combine(_home, "run/worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal("app_running", (await Assert.ThrowsAsync<RagException>(() => RestoreAsync())).Code);
    }

    [Fact]
    public async Task Bad_targets_are_refused()
    {
        async Task<string> Code(string path, string password = Password) => (await Assert.ThrowsAsync<RagException>(() => _backup.CreateAsync(path, password, Ct))).Code;
        Assert.Equal("backup_password_short", await Code(Saved, "short"));
        Assert.Equal("backup_inside_library", await Code(Path.Combine(_home, "x.lrbackup")));
        await File.WriteAllTextAsync(Saved, "mine", Ct);
        Assert.Equal("backup_exists", await Code(Saved));
        Assert.Equal("backup_not_recognised", (await Assert.ThrowsAsync<RagException>(() => _backup.CheckAsync(Saved, Password, Ct))).Code);
    }

    [Theory]
    [InlineData("rag.db", true)]
    [InlineData("eval/results/run.json", true)]
    [InlineData("files/ab/../../x", false)]
    [InlineData("eval/../../../x.json", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("secrets/api.key", false)]
    public void Only_expected_names_are_unpacked(string name, bool expected) => Assert.Equal(expected, LibraryBackup.Expected(name));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(SealedFormat.BlockSize)]
    [InlineData(SealedFormat.BlockSize * 2 + 5)]
    public void Sealed_data_of_any_length_opens_again(int length)
    {
        var data = new byte[length];
        new Random(1).NextBytes(data);
        var file = new MemoryStream();
        using (var sealing = new SealingStream(file, Password, 1000)) { sealing.Write(data); sealing.Finish(); }
        file.Position = 0;
        using var opening = new OpeningStream(file, Password);
        var copy = new MemoryStream();
        opening.CopyTo(copy);
        opening.Finish();
        Assert.Equal(data, copy.ToArray());
    }
}
