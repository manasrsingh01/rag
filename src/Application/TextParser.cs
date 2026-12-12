using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using LocalRag.Domain;

namespace LocalRag.Application;

/// <summary>Reads plain text, JSON, XML, and source code. These are simple enough that they do not need the isolated parser.</summary>
public sealed partial class TextParser(FileStore files)
{
    public const string Text = "text/plain", Json = "application/json", Xml = "application/xml", Code = "text/x-code";
    private const string Version = "text-1";
    private const int MaxBytes = 30_000_000, MaxDepth = 64, BlockLength = 1200, MaxCells = 1_000_000, MaxColumns = 200;

    public static bool Reads(string mediaType) => mediaType is Text or Json or Xml or Code;

    public async Task<ParsedDocument> ParseAsync(Document document, CancellationToken ct)
    {
        var path = files.PathOf(document.Sha256);
        if (new FileInfo(path).Length > MaxBytes) throw new RagException("file_too_large");
        var blocks = Read(await File.ReadAllBytesAsync(path, ct), document.MediaType);
        return new("1.0", Version, Guid.NewGuid().ToString(), document.Sha256, "succeeded", new(document.MediaType, null, null), blocks, [], []);
    }

    internal static IReadOnlyList<ParsedBlock> Read(byte[] content, string mediaType)
    {
        var writer = new Writer();
        try
        {
            switch (mediaType)
            {
                // The XML reader finds the encoding itself.
                case Xml: Walk(ReadXml(content), [], writer); break;
                case Json: Walk(ReadJson(Decode(content)), [], writer); break;
                case Code: ReadCode(Decode(content), writer); break;
                default: ReadText(Decode(content), writer); break;
            }
        }
        catch (Exception e) when (e is JsonException or XmlException or InvalidOperationException or ArgumentException) { throw new RagException("corrupt_file"); }
        if (writer.Blocks.Count == 0) throw new RagException("empty_file");
        return writer.Blocks;
    }

    private static string Decode(byte[] content)
    {
        ReadOnlySpan<byte> bytes = content;
        if (bytes.StartsWith("%PDF-"u8) || bytes.StartsWith("PK\x03\x04"u8) || bytes.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0])) throw new RagException("type_mismatch");
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        if (bytes.Contains((byte)0)) throw new RagException("type_mismatch"); // not text
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes); } // older Windows files
    }

    private sealed class Writer
    {
        public List<ParsedBlock> Blocks { get; } = [];
        private int _cells;

        public void Add(string type, string text, IReadOnlyList<string> path, ParsedTable? table = null, string? name = null)
        {
            text = text.Trim('\r', '\n').TrimEnd();
            if (text.Length > 0) Blocks.Add(new(Blocks.Count, type, text, path, null, new(null, null, name), table));
        }

        /// <summary>Joins lines into blocks of a useful size, so that no line is cut in the middle.</summary>
        public void AddLines(string type, IEnumerable<string> lines, IReadOnlyList<string> path)
        {
            var text = new StringBuilder();
            foreach (var line in lines)
            {
                if (text.Length > 0 && text.Length + line.Length > BlockLength) { Add(type, text.ToString(), path); text.Clear(); }
                text.Append(line).Append('\n');
            }
            Add(type, text.ToString(), path);
        }

        public void AddTable(IReadOnlyList<string> columns, IReadOnlyList<JsonObject> rows, IReadOnlyList<string> path, string? name)
        {
            if ((_cells += columns.Count * (rows.Count + 1)) > MaxCells) throw new RagException("table_too_large");
            var lines = new List<string[]> { columns.ToArray() };
            lines.AddRange(rows.Select(r => columns.Select(c => r.TryGetPropertyValue(c, out var value) ? Plain(value) : "").ToArray()));
            var cells = lines.SelectMany((row, r) => row.Select((text, c) => new ParsedCell(r, c, text, r == 0))).Where(c => c.Text.Length > 0).ToList();
            Add("table", string.Join('\n', lines.Select(l => string.Join(" | ", l))), path, new(lines.Count, columns.Count, cells), name);
        }
    }

    private static void ReadText(string text, Writer writer)
    {
        foreach (var paragraph in EmptyLine().Split(text.ReplaceLineEndings("\n")))
            writer.AddLines("paragraph", paragraph.Split('\n'), []);
    }

    /// <summary>The heading is the class, or the function outside any class, that the lines belong to.</summary>
    private static void ReadCode(string text, Writer writer)
    {
        var lines = new List<string>();
        var length = 0;
        string[] path = [];
        void Flush() { writer.AddLines("code", lines, path); lines.Clear(); length = 0; }

        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var match = line.Length < 500 ? Definition().Match(line) : System.Text.RegularExpressions.Match.Empty;
            var isType = match.Success && match.Groups["kind"].Value.ToLowerInvariant() is not ("def" or "func" or "fn" or "function");
            if (match.Success && (isType || !char.IsWhiteSpace(line[0])))
            {
                Flush();
                path = [$"{match.Groups["kind"].Value} {match.Groups["name"].Value}"];
            }
            else if (length > BlockLength / 2 && (line.Length == 0 || match.Success)) Flush(); // between two functions, if possible
            lines.Add(line);
            length += line.Length + 1;
        }
        Flush();
    }

    private static JsonNode? ReadJson(string text)
    {
        var options = new JsonDocumentOptions { MaxDepth = MaxDepth, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
        try { return JsonNode.Parse(text, documentOptions: options); }
        catch (JsonException)
        {
            // One value per line, as in log files.
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (lines.Length < 2) throw;
            return new JsonArray([.. lines.Select(l => JsonNode.Parse(l, documentOptions: options))]);
        }
    }

    /// <summary>External files and entity definitions are refused, because they can read local files or exhaust memory.</summary>
    private static JsonObject ReadXml(byte[] content)
    {
        using var reader = XmlReader.Create(new MemoryStream(content), new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes, IgnoreComments = true, IgnoreProcessingInstructions = true, IgnoreWhitespace = true });
        reader.MoveToContent();
        var name = reader.LocalName;
        return new JsonObject { [name] = ReadElement(reader, 0) };
    }

    private static JsonNode? ReadElement(XmlReader reader, int depth)
    {
        if (depth > MaxDepth) throw new RagException("corrupt_file");
        var children = new List<(string Name, JsonNode? Value)>();
        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            if (reader.Prefix != "xmlns" && reader.LocalName != "xmlns") children.Add((reader.LocalName, reader.Value));
        reader.MoveToElement();
        var text = new StringBuilder();
        var marked = new HashSet<string>();
        var all = new StringBuilder(); // text in reading order, for paragraphs with marked words
        if (!reader.IsEmptyElement)
        {
            while (reader.Read() && reader.NodeType != XmlNodeType.EndElement)
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    var name = reader.LocalName;
                    var value = ReadElement(reader, depth + 1);
                    children.Add((name, value));
                    marked.Add(name);
                    if (all.Length < 1_000_000) all.Append(' ').Append(value is JsonValue v ? Plain(v) : "").Append(' ');
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { text.Append(reader.Value); all.Append(reader.Value); }
            }
        }
        var own = text.ToString().Trim();
        if (own.Length > 0) children.RemoveAll(c => marked.Contains(c.Name) && c.Value is JsonValue); // these words are part of the text
        if (children.Count == 0) return string.Join(' ', all.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var result = new JsonObject();
        foreach (var group in children.GroupBy(c => c.Name))
        {
            var values = group.Select(c => c.Value).ToArray();
            result[group.Key] = values.Length == 1 ? values[0] : new JsonArray(values);
        }
        if (own.Length > 0) result[result.ContainsKey("text") ? "#text" : "text"] = string.Join(' ', all.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return result;
    }

    /// <summary>Writes lists of records as tables, and everything else as "name: value" lines below the names that lead to them.</summary>
    /// <param name="name">The name of a list, which stays next to the details of the object that it belongs to.</param>
    private static void Walk(JsonNode? node, string[] path, Writer writer, string? name = null)
    {
        switch (node)
        {
            case JsonArray array when Table(array) is { } table:
                if (name is not null) writer.Add("paragraph", $"{name}:", path);
                writer.AddTable(table.Columns, table.Rows, path, name);
                break;
            case JsonArray array when array.All(IsSimple):
                writer.AddLines("paragraph", array.Select(Plain), path);
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++) Walk(array[i], Below(path, $"{i + 1}"), writer);
                break;
            case JsonObject item:
                var lines = new List<string>();
                var rest = new List<(string Name, JsonNode? Value)>();
                foreach (var (key, value) in item)
                {
                    if (IsSimple(value) || (value is JsonArray list && list.Count < 50 && list.All(IsSimple))) lines.Add($"{key}: {Plain(value)}");
                    else if (value is JsonObject inner && inner.Count <= 12 && inner.All(p => IsSimple(p.Value))) lines.AddRange(inner.Select(p => $"{key}.{p.Key}: {Plain(p.Value)}"));
                    else rest.Add((key, value));
                }
                writer.AddLines("paragraph", lines, path);
                foreach (var (key, value) in rest)
                {
                    if (value is JsonArray records && Table(records) is not null) Walk(value, path, writer, key);
                    else Walk(value, Below(path, key), writer);
                }
                break;
            default:
                writer.AddLines("paragraph", [Plain(node)], path);
                break;
        }
    }

    private static string[] Below(string[] path, string name) => path.Length >= 6 ? path : [.. path, name.Length > 100 ? name[..100] : name];

    private static (List<string> Columns, List<JsonObject> Rows)? Table(JsonArray array)
    {
        if (array.Count < 2 || !array.All(n => n is JsonObject o && o.All(p => IsSimple(p.Value)))) return null;
        var rows = array.Select(n => (JsonObject)n!).ToList();
        var columns = rows.SelectMany(r => r.Select(p => p.Key)).Distinct().Take(MaxColumns + 1).ToList();
        return columns.Count is 0 or > MaxColumns ? null : (columns, rows);
    }

    private static bool IsSimple(JsonNode? node) => node is null or JsonValue;

    private static string Plain(JsonNode? node) => node switch
    {
        null => "",
        JsonArray array => string.Join(", ", array.Select(Plain)),
        JsonValue value when value.GetValueKind() == JsonValueKind.String => string.Join(' ', value.GetValue<string>().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
        _ => node.ToJsonString(),
    };

    [GeneratedRegex(@"\n[ \t]*\n")]
    private static partial Regex EmptyLine();

    [GeneratedRegex(@"^\s*(?:(?:export|default|public|private|protected|internal|static|abstract|sealed|final|partial|readonly|async|pub|data|open|create|or replace)\s+)*(?<kind>class|interface|struct|enum|record|trait|impl|namespace|module|object|def|func|function|fn|table|view|procedure)\s+(?<name>[\w.$<>]+)", RegexOptions.IgnoreCase, 200)]
    private static partial Regex Definition();
}

/// <summary>Sends each document to the reader for its type.</summary>
public sealed class DocumentParser(TextParser text, IDocumentParser isolated) : IDocumentParser
{
    public Task<ParsedDocument> ParseAsync(Document document, CancellationToken ct) =>
        TextParser.Reads(document.MediaType) ? text.ParseAsync(document, ct) : isolated.ParseAsync(document, ct);
}
