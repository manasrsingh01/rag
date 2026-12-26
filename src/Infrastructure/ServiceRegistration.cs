using System.ClientModel;
using System.ClientModel.Primitives;
using System.Data.Common;
using System.Net.Http.Headers;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using LocalRag.Application;
using LocalRag.Application.Evaluation;
using LocalRag.Infrastructure.Backup;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace LocalRag.Infrastructure;

public static class ServiceRegistration
{
    internal const string ModelHttp = "models", AnswerHttp = "answers", HealthHttp = "health";
    /// <summary>The shared server takes one request at a time, so an answer may first wait for another program's.</summary>
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMinutes(15);

    public static IServiceCollection AddLocalRag(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RagOptions>().Bind(configuration.GetSection("Rag")).ValidateDataAnnotations().ValidateOnStart();
        services.AddDbContextFactory<RagDbContext>((sp, db) => Configure(db, sp.GetRequiredService<IOptions<RagOptions>>().Value.DatabasePath));

        if (configuration["Rag:OtlpEndpoint"] is { Length: > 0 } collector)
            services.AddOpenTelemetry().ConfigureResource(r => r.AddService("localrag", autoGenerateServiceInstanceId: false)).WithMetrics(m => m.AddMeter(Telemetry.Name).AddOtlpExporter((o, reader) =>
            {
                (o.Endpoint, o.Protocol) = (new Uri($"{collector.TrimEnd('/')}/v1/metrics"), OtlpExportProtocol.HttpProtobuf);
                o.HttpClientFactory = () => new HttpClient(LoopbackHandler.Create()); // refuses any address that is not this Mac
                reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 10_000;
            }));

        services.AddHttpClient(ModelHttp, (sp, http) =>
        {
            http.Timeout = TimeSpan.FromMinutes(5); // includes loading a model after it has been idle
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ServiceKey(sp));
        }).ConfigurePrimaryHttpMessageHandler(LoopbackHandler.Create);
        // The answering server is shared with other programs and asks for no key, so it is never sent ours.
        services.AddHttpClient(AnswerHttp, http => http.Timeout = AnswerTimeout).ConfigurePrimaryHttpMessageHandler(LoopbackHandler.Create);
        services.AddHttpClient(HealthHttp).ConfigurePrimaryHttpMessageHandler(LoopbackHandler.Create);
        services.AddSingleton<KeyStore>().AddSingleton<Machine>().AddSingleton<IMachine>(sp => sp.GetRequiredService<Machine>()).AddSingleton<ISystemStatus, SystemStatus>().AddSingleton<IFinder, Finder>();
        services.AddSingleton<IChatClient>(sp => new ThinkingChatClient(Connect(sp, Options(sp).ChatPort, AnswerHttp, "none", AnswerTimeout).GetChatClient(Options(sp).ChatModel).AsIChatClient(), Options(sp).ThinkingTokens));
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp => Models(sp, Options(sp).EmbeddingPort).GetEmbeddingClient(Options(sp).EmbeddingModel).AsIEmbeddingGenerator());
        services.AddSingleton<IEmbedderFactory, EmbedderFactory>();
        services.AddSingleton<IRerankerFactory, RerankerFactory>();
        services.AddSingleton<ITokenCounter>(sp => new LlamaTokenCounter(sp.GetRequiredService<IHttpClientFactory>().CreateClient(ModelHttp), new Uri($"http://127.0.0.1:{Options(sp).EmbeddingPort}/tokenize")));

        services.AddSingleton(Qdrant);
        services.AddSingleton<IVectorIndex, QdrantIndex>();
        services.AddSingleton<ContainerParser>();
        services.AddSingleton<IDocumentParser>(sp => new DocumentParser(sp.GetRequiredService<TextParser>(), sp.GetRequiredService<ContainerParser>()));
        services.AddSingleton<ITableDatabase, DuckDbTables>().AddSingleton<TextParser>().AddSingleton<Calculator>().AddSingleton<FolderSync>();
        services.AddSingleton<FileStore>().AddSingleton<LibraryService>().AddSingleton<JobProcessor>().AddSingleton<AskService>()
            .AddSingleton<AnswerVerifier>().AddSingleton<AnswerReviewer>().AddSingleton<Evaluator>().AddSingleton<QuestionDrafter>().AddSingleton<SearchComparison>().AddSingleton<ChatService>().AddSingleton<LibraryQueries>().AddSingleton<CollectionFolders>().AddSingleton<LibraryBackup>();
        return services;
    }

    public static ILoggingBuilder AddPrivateLogging(this ILoggingBuilder logging) => logging.ClearProviders()
        .AddConsole(o => o.FormatterName = PrivateFormatter.Name).AddConsoleFormatter<PrivateFormatter, ConsoleFormatterOptions>()
        .SetMinimumLevel(LogLevel.Warning).AddFilter("LocalRag", LogLevel.Information)
        .AddFilter("LocalRag.Api.KeyAuthentication", LogLevel.Warning);

    /// <summary>Each model has its own server, and each server asks for the key.</summary>
    internal static OpenAIClient Models(IServiceProvider services, int port) => Connect(services, port, ModelHttp, ServiceKey(services), TimeSpan.FromMinutes(5));

    private static OpenAIClient Connect(IServiceProvider services, int port, string http, string key, TimeSpan timeout) => new(new ApiKeyCredential(key), new OpenAIClientOptions
    {
        Endpoint = new Uri($"http://127.0.0.1:{port}/v1"),
        Transport = new HttpClientPipelineTransport(services.GetRequiredService<IHttpClientFactory>().CreateClient(http)),
        RetryPolicy = new ClientRetryPolicy(2),
        NetworkTimeout = timeout,
    });

    private static QdrantClient Qdrant(IServiceProvider services)
    {
        var channel = GrpcChannel.ForAddress($"http://127.0.0.1:{Options(services).QdrantGrpcPort}", new GrpcChannelOptions { HttpHandler = LoopbackHandler.Create(), DisposeHttpClient = true });
        var key = ServiceKey(services);
        var invoker = channel.Intercept(metadata => { metadata.Add("api-key", key); return metadata; });
        return new QdrantClient(new QdrantGrpcClient(invoker), TimeSpan.FromSeconds(60));
    }

    private static RagOptions Options(IServiceProvider services) => services.GetRequiredService<IOptions<RagOptions>>().Value;
    private static string ServiceKey(IServiceProvider services) => services.GetRequiredService<KeyStore>().Get(KeyStore.Services);

    internal static void Configure(DbContextOptionsBuilder db, string path, bool pooling = true) =>
        db.UseSqlite($"Data Source={path};Pooling={pooling}", x => x.MigrationsAssembly("LocalRag.Infrastructure")).AddInterceptors(new SecureDelete());

    /// <summary>Overwrites deleted rows on disk instead of only marking the space as free.</summary>
    private sealed class SecureDelete : DbConnectionInterceptor
    {
        private const string Pragmas = "PRAGMA secure_delete=ON; PRAGMA synchronous=NORMAL;";
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData data)
        {
            using var command = connection.CreateCommand();
            command.CommandText = Pragmas;
            command.ExecuteNonQuery();
        }
        public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData data, CancellationToken ct = default)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = Pragmas;
            await command.ExecuteNonQueryAsync(ct);
        }
    }
}

internal sealed class EmbedderFactory(IServiceProvider services) : IEmbedderFactory
{
    public IEmbeddingGenerator<string, Embedding<float>> Create(int port) => ServiceRegistration.Models(services, port).GetEmbeddingClient("embed").AsIEmbeddingGenerator();
}

internal sealed class RerankerFactory(IHttpClientFactory http) : IRerankerFactory
{
    public IReranker Create(int port) => new LlamaReranker(http.CreateClient(ServiceRegistration.ModelHttp), new Uri($"http://127.0.0.1:{port}/v1/rerank"));
}

/// <summary>Used only by the migration tool.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<RagDbContext>
{
    public RagDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RagDbContext>().UseSqlite("Data Source=:memory:", x => x.MigrationsAssembly("LocalRag.Infrastructure")).Options);
}
