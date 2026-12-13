using System.Security.Cryptography;
using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LocalRag.Application;

/// <summary>
/// Every collection has a normal folder where its documents live. Files added in the browser are saved there with their own names.
/// The library still keeps its private copy, so search and citations keep working if a file in the folder is moved or changed.
/// </summary>
public sealed class CollectionFolders(IDbContextFactory<RagDbContext> factory, LibraryService library, IOptions<RagOptions> options)
{
    public async Task<string> GetAsync(Guid collectionId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var collection = await db.Collections.SingleOrDefaultAsync(c => c.Id == collectionId, ct) ?? throw new RagException("unknown_collection");
        if (collection.Folder.Length > 0) return collection.Folder;
        // Collections from before folders existed use the folder that their documents share.
        var parents = (await db.Sources.Where(s => s.CollectionId == collectionId).Select(s => s.Path).ToListAsync(ct)).Select(p => Path.GetDirectoryName(p) ?? "/").Distinct().ToList();
        var shared = Shared(parents);
        collection.Folder = shared is not null && Allowed(shared) ? shared : Path.Combine(options.Value.DocumentsPath, SafeName(collection.Name));
        await db.SaveChangesAsync(ct);
        return collection.Folder;
    }

    public async Task SetAsync(Guid collectionId, string folder, CancellationToken ct)
    {
        folder = folder.Trim();
        if (folder == "~" || folder.StartsWith("~/", StringComparison.Ordinal)) folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + folder[1..];
        if (!Path.IsPathFullyQualified(folder) || folder.Any(char.IsControl)) throw new RagException("folder_not_usable");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Allowed(folder) || File.Exists(folder)) throw new RagException("folder_not_usable");
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new RagException("folder_not_usable"); }
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Collections.Where(c => c.Id == collectionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Folder, folder), ct);
    }

    public async Task WatchAsync(Guid collectionId, bool on, CancellationToken ct)
    {
        await GetAsync(collectionId, ct); // chooses the folder if there is none yet
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Collections.Where(c => c.Id == collectionId).ExecuteUpdateAsync(s => s.SetProperty(c => c.Watch, on), ct);
    }

    /// <summary>The first folder imported into a new collection becomes its folder.</summary>
    public async Task SetFirstAsync(string collectionName, string folder, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (Allowed(folder)) await db.Collections.Where(c => c.Name == collectionName && c.Folder == "").ExecuteUpdateAsync(s => s.SetProperty(c => c.Folder, folder), ct);
    }

    /// <summary>Saves a file into the collection's folder and queues it. Never replaces a file that is already there.</summary>
    /// <param name="name">A file name that may include folders, as sent by the browser.</param>
    public async Task<ImportItem> AddAsync(Guid collectionId, string name, Stream content, CancellationToken ct)
    {
        var parts = CleanName(name);
        if (!LibraryService.Types.ContainsKey(Path.GetExtension(parts[^1]))) throw new RagException("unsupported");
        var root = await GetAsync(collectionId, ct);
        Directory.CreateDirectory(root);
        Disk.Require(root, 0);
        var folder = root;
        foreach (var part in parts[..^1])
        {
            folder = Path.Combine(folder, part);
            // A link inside the folder could lead anywhere on the disk.
            if (new DirectoryInfo(folder) is { Exists: true, LinkTarget: not null } || File.Exists(folder)) throw new RagException("folder_not_usable");
            Directory.CreateDirectory(folder);
        }

        var temporary = Path.Combine(folder, $".localrag-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                var buffer = new byte[1 << 17];
                long size = 0;
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    if ((size += read) > options.Value.MaxFileBytes) throw new RagException("file_too_large");
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            var target = await PlaceAsync(temporary, Path.Combine(folder, parts[^1]), ct);
            return await library.ImportAsync(target, await NameAsync(collectionId, ct), retryFailed: true, ct);
        }
        finally { File.Delete(temporary); }
    }

    /// <summary>Imports files that were put into the folder, or changed there, since the last time.</summary>
    public async Task<IReadOnlyList<ImportItem>> ScanAsync(Guid collectionId, CancellationToken ct)
    {
        var folder = await GetAsync(collectionId, ct);
        if (!Directory.Exists(folder)) throw new RagException("folder_missing");
        var name = await NameAsync(collectionId, ct);
        var results = new List<ImportItem>();
        foreach (var file in LibraryService.FindFiles(folder)) results.Add(await library.ImportAsync(file, name, retryFailed: false, ct, automatic: true));
        return results;
    }

    /// <summary>Uses the wanted name, or "name 2", "name 3" when another file has it. An identical file is reused.</summary>
    private static async Task<string> PlaceAsync(string temporary, string wanted, CancellationToken ct)
    {
        var (folder, stem, extension) = (Path.GetDirectoryName(wanted)!, Path.GetFileNameWithoutExtension(wanted), Path.GetExtension(wanted));
        for (var i = 1; i < 1000; i++)
        {
            var target = i == 1 ? wanted : Path.Combine(folder, $"{stem} {i}{extension}");
            if (new FileInfo(target) is { Exists: true, LinkTarget: null } && await SameAsync(temporary, target, ct)) return target;
            if (Path.Exists(target) || new FileInfo(target).LinkTarget is not null) continue;
            try { File.Move(temporary, target, overwrite: false); return target; }
            catch (IOException) when (Path.Exists(target)) { } // another upload took the name just now
        }
        throw new RagException("invalid_name");
    }

    private static async Task<bool> SameAsync(string a, string b, CancellationToken ct)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        await using var x = File.OpenRead(a);
        await using var y = File.OpenRead(b);
        var (first, second) = (await SHA256.HashDataAsync(x, ct), await SHA256.HashDataAsync(y, ct));
        return first.AsSpan().SequenceEqual(second);
    }

    internal static string[] CleanName(string name)
    {
        var parts = name.Split('/', '\\').Select(SafeName).Where(p => p.Length > 0).ToArray();
        if (parts.Length is 0 or > 20 || parts.Any(p => System.Text.Encoding.UTF8.GetByteCount(p) > 200)) throw new RagException("invalid_name");
        return parts;
    }

    /// <summary>Leading dots are removed, which rules out both hidden files and "..".</summary>
    private static string SafeName(string part) => string.Concat(part.Where(c => !char.IsControl(c)).Select(c => c is '/' or '\\' or ':' ? '-' : c)).Trim().TrimStart('.').Trim();

    /// <summary>The library's own files, the whole disk, and the whole home folder are never used as a document folder.</summary>
    private bool Allowed(string folder)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return folder.Length > 1 && folder != home && !(home + "/").StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
            && !(folder + "/").StartsWith(options.Value.Home.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? Shared(IReadOnlyList<string> folders)
    {
        if (folders.Count == 0) return null;
        var common = folders[0].Split('/');
        foreach (var folder in folders.Skip(1)) common = [.. common.Zip(folder.Split('/')).TakeWhile(p => p.First == p.Second).Select(p => p.First)];
        return string.Join('/', common) is { Length: > 0 } path ? path : null;
    }

    private async Task<string> NameAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await db.Collections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new RagException("unknown_collection")).Name;
    }
}
