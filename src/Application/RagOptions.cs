using System.ComponentModel.DataAnnotations;

namespace LocalRag.Application;

public sealed class RagOptions
{
    [Required] public string Home { get; set; } = Environment.GetEnvironmentVariable("RAG_HOME") is { Length: > 0 } home
        ? home : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Application Support/LocalRag");
    /// <summary>The answering model's server (Cascade-3), which other programs on this Mac share.</summary>
    [Range(1, 65535)] public int ChatPort { get; set; } = 8795;
    [Range(1, 65535)] public int EmbeddingPort { get; set; } = 8082;
    [Range(1, 65535)] public int QdrantGrpcPort { get; set; } = 6334;
    [Range(1, 65535)] public int QdrantHttpPort { get; set; } = 6333;

    /// <summary>The web interface and API. Always on 127.0.0.1.</summary>
    [Range(1024, 65535)] public int WebPort { get; set; } = 5210;

    /// <summary>A collector for times and counts, such as http://127.0.0.1:4318. Only an address on this Mac is accepted. Empty for none.</summary>
    [RegularExpression(@"^(http://127\.0\.0\.1:\d{1,5})?$", ErrorMessage = "OtlpEndpoint must look like http://127.0.0.1:4318.")] public string OtlpEndpoint { get; set; } = "";

    /// <summary>The name the server gives the model. Still "glimmer", the name kept when Cascade-3 replaced Glimmer.</summary>
    [Required] public string ChatModel { get; set; } = "glimmer";
    [Required] public string EmbeddingModel { get; set; } = "embed";
    /// <summary>Identifies the embedding model in the index. Changing it requires a new index.</summary>
    [Required] public string EmbedderVersion { get; set; } = "bge-m3-q8_0@9eba04c5";
    [Range(8, 8192)] public int Dimensions { get; set; } = 1024;
    [Range(1, 128)] public int EmbeddingBatch { get; set; } = 16;

    [Range(50, 4000)] public int ChunkTokens { get; set; } = 500;
    [Range(0, 500)] public int OverlapTokens { get; set; } = 60;

    /// <summary>Hits taken from each kind of search before they are combined.</summary>
    [Range(1, 500)] public int SearchDepth { get; set; } = 50;
    /// <summary>Combined hits that are kept, and reranked if a reranker is used.</summary>
    [Range(1, 200)] public int SearchLimit { get; set; } = 20;
    /// <summary>A name from <see cref="Rerankers"/>, or empty for none.</summary>
    public string Reranker { get; set; } = "bge";
    /// <summary>Raised from 6 in Phase 3. Long passages reach the token limit below first.</summary>
    [Range(1, 50)] public int MaxPassages { get; set; } = 12;
    /// <summary>After the first few passages, those that the reranker finds less relevant than this are left out.</summary>
    [Range(0.0, 1.0)] public double MinRelevance { get; set; } = 0.0001; // set for bge-reranker-v2-m3: at 0.001 it lost evidence for one more question
    [Range(1, 50)] public int SurePassages { get; set; } = 3;
    /// <summary>The most text for one answer. Text past the usual amount below is only used if it covers another part of the question.</summary>
    [Range(100, 100_000)] public int ContextTokens { get; set; } = 4000;
    [Range(100, 100_000)] public int UsualContextTokens { get; set; } = 1800;
    /// <summary>Before refusing, this many of the best documents are read in full, if together they are no longer than the limit below.</summary>
    [Range(0, 20)] public int WholeDocuments { get; set; } = 3;
    [Range(0, 50_000)] public int WholeDocumentTokens { get; set; } = 4000;
    [Range(50, 100_000)] public int MaxSectionTokens { get; set; } = 1000;
    /// <summary>Below this similarity the question is refused without asking the model. Calibrated in Phase 2.</summary>
    [Range(-1.0, 1.0)] public double MinScore { get; set; } = 0.35;
    [Range(16, 8192)] public int MaxAnswerTokens { get; set; } = 700;
    /// <summary>Room for the answering model to think, added to the output limit of every call.</summary>
    [Range(0, 32_000)] public int ThinkingTokens { get; set; } = 3000;
    /// <summary>Randomness when the answer is written or rewritten. Checks and grading always use 0.</summary>
    [Range(0.0, 2.0)] public float AnswerTemperature { get; set; } = 0;

    /// <summary>Check every answer against its sources with the model as well as with code, and rewrite it once if a check finds a problem.</summary>
    public bool ReviewAnswers { get; set; } = true;

    [Range(1, 10)] public int MaxAttempts { get; set; } = 3;
    [Range(1, 20_000)] public int MaxPages { get; set; } = 5000;
    [Range(1, 86_400)] public int ParseTimeoutSeconds { get; set; } = 3600;
    [Range(1, long.MaxValue)] public long MaxFileBytes { get; set; } = 500_000_000;
    [Range(1, long.MaxValue)] public long MaxParserOutputBytes { get; set; } = 500_000_000;

    /// <summary>Models that "rag eval embedders" compares. The query prefixes follow each model's documentation.</summary>
    public List<EmbedderProfile> Embedders { get; set; } = [new("bge-m3", 8082, "")];
    /// <summary>Models that "rag eval search" compares.</summary>
    public List<RerankerProfile> Rerankers { get; set; } = [new("bge", 8085)];

    /// <summary>When this differs from the active index, "rag reindex" builds a new one.</summary>
    public string IndexRecipe => $"{Chunker.Version}/{ChunkTokens}/{OverlapTokens}/{KeywordEncoder.Version}";

    public string EvalPath => Path.Combine(Home, "eval");
    public string DatabasePath => Path.Combine(Home, "rag.db");
    public string FilesPath => Path.Combine(Home, "files");
    public string JobsPath => Path.Combine(Home, "jobs");
    /// <summary>New collections get a folder in here. Kept out of Documents, where macOS would ask for permission first.</summary>
    [Required] public string DocumentsPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "LocalRag");
    /// <summary>Where the keys are: in the macOS Keychain, or in files in the library.</summary>
    [AllowedValues("keychain", "file")] public string KeyStore { get; set; } = "keychain";
    public string CookieKeysPath => Path.Combine(Home, "secrets/cookies");
}

public sealed record EmbedderProfile(string Name, int Port, string QueryPrefix);
public sealed record RerankerProfile(string Name, int Port);
