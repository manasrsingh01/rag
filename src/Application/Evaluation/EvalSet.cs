using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalRag.Application.Evaluation;

public enum QuestionType { Factual, Table, MultiDocument, FollowUp, Conflicting, Unanswerable }

/// <param name="Quote">A short exact excerpt. Passages count as relevant when they contain it, however the text was split.</param>
public sealed record Evidence(string File, string Quote);

public sealed record EvalQuestion
{
    public required string Id { get; init; }
    public QuestionType Type { get; init; }
    public required string Question { get; init; }
    public IReadOnlyList<Turn> History { get; init; } = [];
    /// <summary>The reference answer. Empty for questions the documents cannot answer.</summary>
    public string Expected { get; init; } = "";
    /// <summary>Facts the answer must contain. Alternatives are separated by "|".</summary>
    public IReadOnlyList<string> MustContain { get; init; } = [];
    public IReadOnlyList<Evidence> Evidence { get; init; } = [];
    /// <summary>Only questions a person has checked are used.</summary>
    public bool Approved { get; init; }
}

public sealed record EvalSet(string Collection, IReadOnlyList<EvalQuestion> Questions)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<EvalSet> LoadAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) throw new RagException("evaluation_set_not_found");
        await using var stream = File.OpenRead(path);
        try { return await JsonSerializer.DeserializeAsync<EvalSet>(stream, Json, ct) ?? throw new RagException("evaluation_set_invalid"); }
        catch (JsonException) { throw new RagException("evaluation_set_invalid"); }
    }

    public async Task SaveAsync(string path, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(this, Json), ct);
        File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(temporary, path, overwrite: true);
    }
}
