using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace LocalRag.Application;

/// <summary>Private copies of imported files and their parsed form, named by content hash.</summary>
public sealed class FileStore(IOptions<RagOptions> options)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly RagOptions _options = options.Value;

    public string PathOf(string sha) => Path.Combine(_options.FilesPath, sha[..2], sha);
    public string ParsedPathOf(string sha) => PathOf(sha) + ".parsed.json";

    /// <summary>Copies while hashing, so the stored bytes are exactly the bytes that were hashed.</summary>
    public async Task<(string Sha, long Size)> ImportAsync(string source, CancellationToken ct)
    {
        Directory.CreateDirectory(_options.FilesPath);
        Disk.Require(_options.FilesPath, new FileInfo(source).Length);
        var temporary = Path.Combine(_options.FilesPath, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            await using (var output = new FileStream(temporary, new FileStreamOptions
                { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
            {
                var buffer = new byte[1 << 17];
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    if ((size += read) > _options.MaxFileBytes) throw new RagException("file_too_large");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }
            var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
            var target = PathOf(sha);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(temporary, target, overwrite: true);
            return (sha, size);
        }
        finally { File.Delete(temporary); }
    }

    public async Task SaveParsedAsync(string sha, ParsedDocument parsed, CancellationToken ct)
    {
        var temporary = ParsedPathOf(sha) + ".tmp";
        await using (var stream = File.Create(temporary)) await JsonSerializer.SerializeAsync(stream, parsed, Json, ct);
        File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, ParsedPathOf(sha), overwrite: true);
    }

    public async Task<ParsedDocument> LoadParsedAsync(string sha, CancellationToken ct)
    {
        await using var stream = File.OpenRead(ParsedPathOf(sha));
        return await JsonSerializer.DeserializeAsync<ParsedDocument>(stream, Json, ct) ?? throw new RagException("parsed_file_invalid");
    }

    public void Delete(string sha)
    {
        foreach (var path in new[] { PathOf(sha), ParsedPathOf(sha), ParsedPathOf(sha) + ".tmp" }) File.Delete(path);
    }
}
