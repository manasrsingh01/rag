using LocalRag.Application;
using LocalRag.Domain;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using static Qdrant.Client.Grpc.Conditions;
using Memory = Qdrant.Client.Grpc.Memory;

namespace LocalRag.Infrastructure;

/// <summary>Stores vectors with IDs and filter fields only. Document text never goes into Qdrant, but keyword weights can reveal words.</summary>
public sealed class QdrantIndex(QdrantClient client) : IVectorIndex
{
    private const string Dense = "dense", Keywords = "keywords", DocumentField = "document", GenerationField = "generation", CollectionsField = "collections";

    public async Task EnsureCollectionAsync(IndexVersion index, CancellationToken ct)
    {
        if (await client.CollectionExistsAsync(index.VectorCollection, ct)) return;
        await client.CreateCollectionAsync(index.VectorCollection,
            new VectorParamsMap { Map = { [Dense] = new VectorParams { Size = (ulong)index.Dimensions, Distance = Distance.Cosine, Memory = Memory.Cold } } },
            quantizationConfig: new QuantizationConfig { Scalar = new ScalarQuantization { Type = QuantizationType.Int8, Memory = Memory.Pinned } },
            // Qdrant adds word rarity, so it stays right as documents come and go.
            sparseVectorsConfig: new SparseVectorConfig { Map = { [Keywords] = new SparseVectorParams { Modifier = Modifier.Idf } } },
            cancellationToken: ct);
        foreach (var field in new[] { DocumentField, GenerationField, CollectionsField })
            await client.CreatePayloadIndexAsync(index.VectorCollection, field, PayloadSchemaType.Keyword, cancellationToken: ct);
    }

    public async Task UpsertAsync(IndexVersion index, IReadOnlyList<VectorPoint> points, CancellationToken ct) =>
        await client.UpsertAsync(index.VectorCollection, [.. points.Select(p => new PointStruct
        {
            Id = p.Id,
            Vectors = HasKeywords(index)
                ? new Dictionary<string, Vector> { [Dense] = p.Vector.ToArray(), [Keywords] = (p.Words.Weights, p.Words.Words) }
                : new Dictionary<string, Vector> { [Dense] = p.Vector.ToArray() },
            Payload = { [DocumentField] = p.DocumentId.ToString(), [GenerationField] = p.GenerationId.ToString(), [CollectionsField] = Ids(p.Collections) },
        })], wait: true, cancellationToken: ct);

    /// <summary>Indexes from before keyword search have no recipe and only dense vectors.</summary>
    private static bool HasKeywords(IndexVersion index) => index.Recipe.Length > 0;

    public async Task<SearchHits> SearchAsync(IndexVersion index, ReadOnlyMemory<float> query, KeywordVector words, IReadOnlyCollection<Guid> collections, IReadOnlyCollection<Guid>? documents, int limit, CancellationToken ct)
    {
        if (collections.Count == 0 || documents is { Count: 0 }) return new([], []); // an empty filter would match everything
        Filter filter = Match(CollectionsField, [.. collections.Select(c => c.ToString())]);
        if (documents is not null) filter &= Match(DocumentField, [.. documents.Select(d => d.ToString())]);
        var searches = new List<QueryPoints>
        {
            new()
            {
                CollectionName = index.VectorCollection, Query = query.ToArray(), Using = Dense, Filter = filter, Limit = (ulong)limit,
                Params = new SearchParams { Quantization = new QuantizationSearchParams { Rescore = true, Oversampling = 2 } },
            },
        };
        if (HasKeywords(index) && words.Words.Length > 0)
            searches.Add(new() { CollectionName = index.VectorCollection, Query = (words.Weights, words.Words), Using = Keywords, Filter = filter, Limit = (ulong)limit });
        var results = await client.QueryBatchAsync(index.VectorCollection, searches, cancellationToken: ct);
        return new(Hits(results[0]), results.Count > 1 ? Hits(results[1]) : []);
        static IReadOnlyList<VectorHit> Hits(BatchResult result) => [.. result.Result.Select(h => new VectorHit(Guid.Parse(h.Id.Uuid), h.Score))];
    }

    public async Task SetCollectionsAsync(IndexVersion index, Guid documentId, IReadOnlyCollection<Guid> collections, CancellationToken ct)
    {
        if (!await client.CollectionExistsAsync(index.VectorCollection, ct)) return;
        await client.SetPayloadAsync(index.VectorCollection, new Dictionary<string, Value> { [CollectionsField] = Ids(collections) },
            MatchKeyword(DocumentField, documentId.ToString()), wait: true, cancellationToken: ct);
    }

    public Task DeleteGenerationAsync(IndexVersion index, Guid generationId, CancellationToken ct) => DeleteAsync(index, GenerationField, generationId, ct);
    public Task DeleteDocumentAsync(IndexVersion index, Guid documentId, CancellationToken ct) => DeleteAsync(index, DocumentField, documentId, ct);

    private async Task DeleteAsync(IndexVersion index, string field, Guid id, CancellationToken ct)
    {
        if (!await client.CollectionExistsAsync(index.VectorCollection, ct)) return;
        await client.DeleteAsync(index.VectorCollection, MatchKeyword(field, id.ToString()), wait: true, cancellationToken: ct);
    }

    public async Task DropAsync(IndexVersion index, CancellationToken ct)
    {
        if (await client.CollectionExistsAsync(index.VectorCollection, ct)) await client.DeleteCollectionAsync(index.VectorCollection, cancellationToken: ct);
    }

    public async Task<long> CountAsync(IndexVersion index, Guid? documentId, CancellationToken ct) =>
        (long)await client.CountAsync(index.VectorCollection, documentId is { } id ? (Filter)MatchKeyword(DocumentField, id.ToString()) : null, exact: true, cancellationToken: ct);

    private static Value Ids(IEnumerable<Guid> ids)
    {
        var list = new ListValue();
        list.Values.AddRange(ids.Select(id => new Value { StringValue = id.ToString() }));
        return new Value { ListValue = list };
    }
}
