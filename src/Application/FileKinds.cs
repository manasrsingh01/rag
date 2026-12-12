using LocalRag.Domain;

namespace LocalRag.Application;

/// <summary>The file types that can be imported, and the groups that a search can be limited to.</summary>
public static class FileKinds
{
    private const string Office = "application/vnd.openxmlformats-officedocument.";
    public const string Workbook = Office + "spreadsheetml.sheet", Csv = "text/csv";

    /// <param name="Name">Used by the API and the command line.</param>
    public sealed record Kind(string Name, string Label, string[] MediaTypes);

    /// <summary>File name extensions and the content that each one must hold. The content itself is checked when the file is read.</summary>
    public static readonly IReadOnlyDictionary<string, string> MediaTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf", [".docx"] = Office + "wordprocessingml.document", [".pptx"] = Office + "presentationml.presentation", [".xlsx"] = Workbook,
        [".csv"] = Csv, [".tsv"] = Csv, [".md"] = "text/markdown", [".markdown"] = "text/markdown", [".html"] = "text/html", [".htm"] = "text/html",
        [".rtf"] = "application/rtf", [".epub"] = "application/epub+zip", [".eml"] = "message/rfc822", [".msg"] = "application/vnd.ms-outlook",
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".tif"] = "image/tiff", [".tiff"] = "image/tiff", [".webp"] = "image/webp", [".bmp"] = "image/bmp",
        [".txt"] = TextParser.Text, [".text"] = TextParser.Text, [".log"] = TextParser.Text,
        [".json"] = TextParser.Json, [".jsonl"] = TextParser.Json, [".ndjson"] = TextParser.Json, [".xml"] = TextParser.Xml,
    }.Concat(new[] { "cs", "fs", "vb", "py", "js", "mjs", "ts", "tsx", "jsx", "java", "kt", "swift", "go", "rs", "c", "h", "cpp", "hpp", "m", "rb", "php", "pl", "lua", "r", "scala", "dart",
            "sh", "ps1", "sql", "razor", "vue", "css", "scss", "yaml", "yml", "toml", "ini", "tf", "proto", "graphql" }.Select(e => KeyValuePair.Create("." + e, TextParser.Code)))
        .ToDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<Kind> All =
    [
        new("pdf", "PDF", ["application/pdf"]),
        new("word", "Word and rich text", [Office + "wordprocessingml.document", "application/rtf"]),
        new("slides", "Presentations", [Office + "presentationml.presentation"]),
        new("spreadsheet", "Spreadsheets", [Workbook, Csv]),
        new("email", "Email", ["message/rfc822", "application/vnd.ms-outlook"]),
        new("image", "Images", ["image/png", "image/jpeg", "image/tiff", "image/webp", "image/bmp"]),
        new("text", "Text and Markdown", ["text/markdown", TextParser.Text]),
        new("web", "Web pages and e-books", ["text/html", "application/epub+zip"]),
        new("data", "JSON and XML", [TextParser.Json, TextParser.Xml]),
        new("code", "Source code", [TextParser.Code]),
    ];

    public const string Examples = "PDF, Word, PowerPoint, Excel, email, images, text, and more";

    /// <summary>"page 3" or "slide 3".</summary>
    public static string? Place(string path, int? start, int? end)
    {
        if (start is null) return null;
        var noun = System.IO.Path.GetExtension(path).Equals(".pptx", StringComparison.OrdinalIgnoreCase) ? "slide" : "page";
        return start == end || end is null ? $"{noun} {start}" : $"{noun}s {start}-{end}";
    }
}

/// <summary>Limits a question to some of the documents in a collection. Empty parts do not limit anything.</summary>
/// <param name="Types">Names from <see cref="FileKinds.All"/>.</param>
/// <param name="From">The first day, by the date the file was last changed.</param>
/// <param name="Tags">Documents with any of these tags.</param>
public sealed record SearchFilter(IReadOnlyList<string>? Types = null, DateOnly? From = null, DateOnly? To = null, IReadOnlyList<string>? Tags = null)
{
    public bool IsEmpty => Types is null or { Count: 0 } && From is null && To is null && Tags is null or { Count: 0 };

    public string Describe() => string.Join(", ", new[]
    {
        Types is { Count: > 0 } ? string.Join(" or ", Types.Select(t => FileKinds.All.FirstOrDefault(k => k.Name == t)?.Label ?? t)) : "",
        Tags is { Count: > 0 } ? "tagged " + string.Join(" or ", Tags) : "",
        From is { } from ? $"from {from:yyyy-MM-dd}" : "", To is { } to ? $"until {to:yyyy-MM-dd}" : "",
    }.Where(p => p.Length > 0));

    /// <summary>The documents that may be searched.</summary>
    internal IQueryable<Guid> Documents(RagDbContext db, Guid collection)
    {
        var sources = db.Sources.Where(s => s.CollectionId == collection && s.DocumentId != null);
        if (Types is { Count: > 0 })
        {
            if (Types.Any(t => FileKinds.All.All(k => k.Name != t))) throw new RagException("unknown_file_type");
            var media = FileKinds.All.Where(k => Types.Contains(k.Name)).SelectMany(k => k.MediaTypes).ToList();
            sources = sources.Where(s => db.Documents.Any(d => d.Id == s.DocumentId && media.Contains(d.MediaType)));
        }
        if (From is { } from) { var start = Day(from); sources = sources.Where(s => s.ModifiedAt >= start); }
        if (To is { } to) { var end = Day(to.AddDays(1)); sources = sources.Where(s => s.ModifiedAt < end); }
        if (Tags is { Count: > 0 })
        {
            var tags = Domain.Tags.Clean(Tags);
            sources = sources.Where(s => db.SourceTags.Any(t => t.SourceId == s.Id && tags.Contains(t.Name)));
        }
        return sources.Select(s => s.DocumentId!.Value).Distinct();
        static long Day(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local)).ToUnixTimeMilliseconds();
    }
}
