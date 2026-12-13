using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using LocalRag.Application;
using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LocalRag.Infrastructure.Backup;

public sealed record BackupInfo(DateTimeOffset CreatedAt, int Documents, int Passages, int Conversations, long Bytes);
/// <param name="Previous">Where the library from before the restore was put.</param>
/// <param name="NoLongerFollowed">Collections whose folder misses files. Following it would remove the restored documents again.</param>
public sealed record RestoreResult(BackupInfo Info, string? Previous, IReadOnlyList<string> NoLongerFollowed);

/// <summary>
/// Puts the database, the stored files, and the question sets into one encrypted file, and brings them back. Keys and models are
/// not included. The search index is not either: the worker rebuilds it from the database at its next start.
/// </summary>
public sealed class LibraryBackup(IDbContextFactory<RagDbContext> factory, FileStore files, IOptions<RagOptions> options)
{
    public const int MinPasswordLength = 12;
    private static readonly UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly RagOptions _options = options.Value;
    /// <summary>Lower only in tests, where the slow password step adds nothing.</summary>
    internal int Iterations { get; init; } = SealedFormat.Iterations;

    /// <summary>Safe while the app is in use. The finished file is read back and checked before it gets its name.</summary>
    public async Task<BackupInfo> CreateAsync(string target, string password, CancellationToken ct)
    {
        if (password.Length < MinPasswordLength) throw new RagException("backup_password_short");
        target = Path.GetFullPath(target);
        if (File.Exists(target)) throw new RagException("backup_exists");
        if ((target + "/").StartsWith(_options.Home.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)) throw new RagException("backup_inside_library");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        var work = NewWorkFolder("backup");
        var partial = $"{target}.{Guid.NewGuid():N}.part";
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try { return await WriteAsync(target, partial, work, password, ct); }
                // A document was deleted between the copy of the database and the copy of its file.
                catch (FileNotFoundException) when (attempt < 3) { File.Delete(partial); }
                catch (FileNotFoundException) { throw new RagException("backup_library_busy"); }
            }
        }
        finally
        {
            File.Delete(partial);
            Directory.Delete(work, true);
        }
    }

    private async Task<BackupInfo> WriteAsync(string target, string partial, string work, string password, CancellationToken ct)
    {
        var copy = Path.Combine(work, "rag.db");
        File.Delete(copy);
        Disk.Require(work, new FileInfo(_options.DatabasePath).Length * 2);
        // One consistent copy, without the space that deleted text used to take.
        await using (var db = await factory.CreateDbContextAsync(ct)) await db.Database.ExecuteSqlAsync($"VACUUM INTO {copy}", ct);
        File.SetUnixFileMode(copy, Private);

        BackupInfo info;
        List<string> stored;
        await using (var db = Open(copy))
        {
            stored = await db.Documents.Where(d => !d.Deleting).OrderBy(d => d.Id).Select(d => d.Sha256).ToListAsync(ct);
            var bytes = stored.Sum(s => new FileInfo(files.PathOf(s)).Length);
            info = new(DateTimeOffset.UtcNow, stored.Count, await db.Chunks.CountAsync(ct), await db.Conversations.CountAsync(ct), bytes);
        }
        Disk.Require(Path.GetDirectoryName(target)!, info.Bytes + new FileInfo(copy).Length);

        await using (var file = new FileStream(partial, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = Private }))
        {
            await using (var lockbox = new SealingStream(file, password, Iterations))
            {
                await using (var zip = new GZipStream(lockbox, CompressionLevel.Fastest, leaveOpen: true))
                await using (var tar = new TarWriter(zip, TarEntryFormat.Pax, leaveOpen: true))
                {
                    var manifest = Path.Combine(work, "manifest.json");
                    await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(info, FileStore.Json), ct);
                    await tar.WriteEntryAsync(manifest, "manifest.json", ct);
                    await tar.WriteEntryAsync(copy, "rag.db", ct);
                    foreach (var sha in stored)
                    {
                        await tar.WriteEntryAsync(files.PathOf(sha), $"files/{sha[..2]}/{sha}", ct);
                        if (File.Exists(files.ParsedPathOf(sha))) await tar.WriteEntryAsync(files.ParsedPathOf(sha), $"files/{sha[..2]}/{sha}.parsed.json", ct);
                    }
                    if (Directory.Exists(_options.EvalPath))
                        foreach (var path in Directory.EnumerateFiles(_options.EvalPath, "*.json", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                            await tar.WriteEntryAsync(path, $"eval/{Path.GetRelativePath(_options.EvalPath, path)}", ct);
                }
                lockbox.Finish();
            }
            file.Flush(flushToDisk: true);
        }
        await CheckAsync(partial, password, ct);
        File.Move(partial, target, overwrite: false);
        return info;
    }

    /// <summary>Reads the whole file and compares every stored document with its checksum. Nothing is written.</summary>
    public async Task<BackupInfo> CheckAsync(string backup, string password, CancellationToken ct) => await ReadAsync(backup, password, null, ct);

    /// <summary>The worker, the web app, and the search index must be stopped. The current library is kept, and nothing changes unless the whole backup is good.</summary>
    public async Task<RestoreResult> RestoreAsync(string backup, string password, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.Combine(_options.Home, "run"));
        FileStream single;
        try { single = new FileStream(Path.Combine(_options.Home, "run/worker.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new RagException("app_running"); }
        await using var held = single;
        var work = NewWorkFolder("restore");
        try
        {
            var info = await ReadAsync(backup, password, work, ct);
            var unfollowed = await PrepareAsync(Path.Combine(work, "rag.db"), ct);
            return new(info, Swap(work), unfollowed);
        }
        finally { Directory.Delete(work, true); }
    }

    private async Task<BackupInfo> ReadAsync(string backup, string password, string? folder, CancellationToken ct)
    {
        if (!File.Exists(backup)) throw new RagException("backup_not_found");
        await using var file = File.OpenRead(backup);
        await using var opened = new OpeningStream(file, password);
        BackupInfo? info = null;
        var database = false;
        var documents = 0;
        try
        {
            await using var zip = new GZipStream(opened, CompressionMode.Decompress, leaveOpen: true);
            await using var tar = new TarReader(zip, leaveOpen: true);
            while (await tar.GetNextEntryAsync(cancellationToken: ct) is { } entry)
            {
                var name = entry.Name;
                if (entry.EntryType != TarEntryType.RegularFile || !Expected(name)) throw new RagException("backup_damaged");
                if (name == "manifest.json")
                {
                    info = await JsonSerializer.DeserializeAsync<BackupInfo>(entry.DataStream!, FileStore.Json, ct);
                    if (folder is not null) Disk.Require(folder, info!.Bytes * 2);
                    continue;
                }
                if (info is null) throw new RagException("backup_damaged"); // it comes first
                database |= name == "rag.db";
                var document = name.StartsWith("files/", StringComparison.Ordinal) && !name.EndsWith(".json", StringComparison.Ordinal);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using Stream output = folder is null ? Stream.Null : Create(Path.Combine(folder, name));
                if (entry.DataStream is { } data)
                {
                    var buffer = new byte[1 << 17];
                    int read;
                    while ((read = await data.ReadAsync(buffer, ct)) > 0)
                    {
                        if (document) hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    }
                }
                if (!document) continue;
                documents++;
                if (Convert.ToHexStringLower(hash.GetHashAndReset()) != name[9..]) throw new RagException("backup_damaged");
            }
            opened.Finish();
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or JsonException or FormatException) { throw new RagException("backup_damaged"); }
        if (info is null || !database || documents != info.Documents) throw new RagException("backup_damaged");
        return info;
    }

    /// <summary>Checks the restored database and makes it fit this Mac.</summary>
    private static async Task<IReadOnlyList<string>> PrepareAsync(string path, CancellationToken ct)
    {
        await using var db = Open(path);
        if ((await db.Database.SqlQuery<string>($"SELECT integrity_check AS Value FROM pragma_integrity_check").ToListAsync(ct)) is not ["ok"]) throw new RagException("backup_damaged");
        if ((await db.Database.GetAppliedMigrationsAsync(ct)).Except(db.Database.GetMigrations()).Any()) throw new RagException("backup_too_new");
        await db.Database.MigrateAsync(ct);

        var unfollowed = new List<string>();
        foreach (var collection in await db.Collections.Where(c => c.Watch && c.Folder != "").ToListAsync(ct))
        {
            var paths = await db.Sources.Where(s => s.CollectionId == collection.Id).Select(s => s.Path).ToListAsync(ct);
            if (!paths.Any(p => p.StartsWith(collection.Folder + "/", StringComparison.Ordinal) && !File.Exists(p))) continue;
            collection.Watch = false;
            unfollowed.Add(collection.Name);
        }
        await db.Sources.ExecuteUpdateAsync(s => s.SetProperty(x => x.MissingSince, (long?)null), ct);
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlAsync($"PRAGMA wal_checkpoint(TRUNCATE)", ct);
        return unfollowed;
    }

    /// <summary>Only renames, so it takes a moment. The vectors of the old library go with it.</summary>
    private string? Swap(string work)
    {
        var previous = Path.Combine(_options.Home, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}");
        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var name in new[] { "rag.db-wal", "rag.db-shm", "rag.db", "files", "eval", "qdrant/storage" }) Move(Path.Combine(_options.Home, name), Path.Combine(previous, name));
            var replaced = moved.Count > 0;
            foreach (var name in new[] { "files", "eval", "rag.db" }) Move(Path.Combine(work, name), Path.Combine(_options.Home, name));
            return replaced ? previous : null;
        }
        catch
        {
            foreach (var (from, to) in Enumerable.Reverse(moved)) Directory.Move(to, from);
            throw;
        }

        void Move(string from, string to)
        {
            if (!Path.Exists(from)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Move(from, to); // also moves files
            moved.Add((from, to));
        }
    }

    internal static bool Expected(string name) => name is "manifest.json" or "rag.db"
        || name.StartsWith("eval/", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal) && !name.Split('/').Any(p => p is "" or "." or "..")
        || name.StartsWith("files/", StringComparison.Ordinal) && name.Split('/') is [_, { Length: 2 } folder, var file] && file.StartsWith(folder, StringComparison.Ordinal)
            && file.Length >= 64 && file[..64].All(char.IsAsciiHexDigitLower) && file[64..] is "" or ".parsed.json";

    private static FileStream Create(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = Private });
    }

    private static RagDbContext Open(string path)
    {
        var builder = new DbContextOptionsBuilder<RagDbContext>();
        ServiceRegistration.Configure(builder, path, pooling: false); // the file is moved afterwards
        return new(builder.Options);
    }

    /// <summary>Inside the library, so that the copy of the database stays private and the final step is a rename on the same disk.</summary>
    private string NewWorkFolder(string kind)
    {
        foreach (var old in Directory.Exists(_options.Home) ? Directory.EnumerateDirectories(_options.Home, $"{kind}-work-*") : []) Directory.Delete(old, true); // from an attempt that was interrupted
        var folder = Path.Combine(_options.Home, $"{kind}-work-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return folder;
    }
}
