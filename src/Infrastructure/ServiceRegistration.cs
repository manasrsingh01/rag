using System.ClientModel;
using System.ClientModel.Primitives;
using System.Data.Common;
using System.Net.Http.Headers;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using LocalRag.Application;
using LocalRag.Application.Evaluation;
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
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace LocalRag.Infrastructure;

public static class ServiceRegistration
{
    internal const string ModelHttp = "models", HealthHttp = "health";

    public static IServiceCollection AddLocalRag(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RagOptions>().Bind(configuration.GetSection("Rag")).ValidateDataAnnotations().ValidateOnStart();
        services.AddDbContextFactory<RagDbContext>((sp, db) => Configure(db, sp.GetRequiredService<IOptions<RagOptions>>().Value.DatabasePath));

        services.AddHttpClient(ModelHttp, (sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<RagOptions>>().Value;
            http.Timeout = TimeSpan.FromMinutes(5); // includes loading a model after it has been idle
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ServiceKey(options));
        }).ConfigurePrimaryHttpMessageHandler(LoopbackHandler.Create);
        services.AddHttpClient(HealthHttp).ConfigurePrimaryHttpMessageHandler(LoopbackHandler.Create);
        services.AddSingleton<ISystemStatus, SystemStatus>().AddSingleton<IFinder, Finder>();
        services.AddSingleton<IChatClient>(sp => Models(sp, Options(sp).ChatPort).GetChatClient(Options(sp).ChatModel).AsIChatClient());
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp => Models(sp, Options(sp).EmbeddingPort).GetEmbeddingClient(Options(sp).EmbeddingModel).AsIEmbeddingGenerator());
        services.AddSingleton<IEmbedderFactory, EmbedderFactory>();
        services.AddSingleton<IRerankerFactory, RerankerFactory>();
        services.AddSingleton<ITokenCounter>(sp => new LlamaTokenCounter(sp.GetRequiredService<IHttpClientFactory>().CreateClient(ModelHttp), new Uri($"http://127.0.0.1:{Options(sp).EmbeddingPort}/tokenize")));

        services.AddSingleton(sp => Qdrant(Options(sp)));
        services.AddSingleton<IVectorIndex, QdrantIndex>();
        services.AddSingleton<ContainerParser>();
        services.AddSingleton<IDocumentParser>(sp => new DocumentParser(sp.GetRequiredService<TextParser>(), sp.GetRequiredService<ContainerParser>()));
        services.AddSingleton<ITableDatabase, DuckDbTables>().AddSingleton<TextParser>().AddSingleton<Calculator>().AddSingleton<FolderSync>();
        services.AddSingleton<FileStore>().AddSingleton<LibraryService>().AddSingleton<JobProcessor>().AddSingleton<AskService>()
            .AddSingleton<AnswerVerifier>().AddSingleton<Evaluator>().AddSingleton<QuestionDrafter>().AddSingleton<SearchComparison>().AddSingleton<ChatService>().AddSingleton<LibraryQueries>().AddSingleton<CollectionFolders>();
        return services;
    }

    public static ILoggingBuilder AddPrivateLogging(this ILoggingBuilder logging) => logging.ClearProviders()
        .AddConsole(o => o.FormatterName = PrivateFormatter.Name).AddConsoleFormatter<PrivateFormatter, ConsoleFormatterOptions>()
        .SetMinimumLevel(LogLevel.Warning).AddFilter("LocalRag", LogLevel.Information)
        .AddFilter("LocalRag.Api.KeyAuthentication", LogLevel.Warning)
        // The cookie key is a file that only this account can read, like the other keys.
        .AddFilter("Microsoft.AspNetCore.DataProtection.KeyManagement", LogLevel.Error);

    /// <summary>Each model has its own server, and each server asks for the key.</summary>
    internal static OpenAIClient Models(IServiceProvider services, int port) => new(new ApiKeyCredential(ServiceKey(Options(services))), new OpenAIClientOptions
    {
        Endpoint = new Uri($"http://127.0.0.1:{port}/v1"),
        Transport = new HttpClientPipelineTransport(services.GetRequiredService<IHttpClientFactory>().CreateClient(ModelHttp)),
        RetryPolicy = new ClientRetryPolicy(2),
        NetworkTimeout = TimeSpan.FromMinutes(5),
    });

    private static QdrantClient Qdrant(RagOptions options)
    {
        var channel = GrpcChannel.ForAddress($"http://127.0.0.1:{options.QdrantGrpcPort}", new GrpcChannelOptions { HttpHandler = LoopbackHandler.Create(), DisposeHttpClient = true });
        var key = ServiceKey(options);
        var invoker = channel.Intercept(metadata => { metadata.Add("api-key", key); return metadata; });
        return new QdrantClient(new QdrantGrpcClient(invoker), TimeSpan.FromSeconds(60));
    }

    private static RagOptions Options(IServiceProvider services) => services.GetRequiredService<IOptions<RagOptions>>().Value;
    private static string ServiceKey(RagOptions options) => File.ReadAllText(options.ServiceKeyPath).Trim();

    internal static void Configure(DbContextOptionsBuilder db, string path) =>
        db.UseSqlite($"Data Source={path}", x => x.MigrationsAssembly("LocalRag.Infrastructure")).AddInterceptors(new SecureDelete());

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
