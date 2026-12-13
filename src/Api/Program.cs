using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using LocalRag.Api;
using LocalRag.Application;
using LocalRag.Infrastructure;
using LocalRag.Web.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.AddPrivateLogging();
builder.Services.AddLocalRag(builder.Configuration);
var settings = builder.Configuration.GetSection("Rag").Get<RagOptions>() ?? new RagOptions();

// The address is fixed in code. Opening it to other computers would need TLS and user accounts first.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1_000_000; // uploads set their own limit
    kestrel.Listen(IPAddress.Loopback, settings.WebPort);
});

builder.Services.AddLocalSecurity();
builder.Services.AddDataProtection().SetApplicationName("LocalRag").PersistKeysToFileSystem(new DirectoryInfo(settings.CookieKeysPath));
builder.Services.AddOptions<KeyManagementOptions>().Configure<KeyStore>((o, keys) => o.XmlEncryptor = new CookieKeyEncryptor(keys));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "LocalRag API";
    document.Info.Description = "Send the key that \"./rag key\" shows as a bearer token. The API is only reachable from this Mac.";
    return Task.CompletedTask;
}));
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddScoped<LocalRag.Web.UiState>().AddScoped<LocalRag.Web.Browser>();
builder.Services.AddHostedService<Startup>();

var app = builder.Build();
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    ExceptionHandler = Errors.WriteAsync,
    SuppressDiagnosticsCallback = c => c.Exception is RagException, // a wrong request, not a fault
});
app.UseMiddleware<RequestGuard>();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapSignIn();
app.MapLocalApi();
app.MapOpenApi();
app.MapStaticAssets().AllowAnonymous(); // the application's own script and style, with no user data
app.MapRazorComponents<App>().AddInteractiveServerRenderMode(o => o.ContentSecurityFrameAncestorsPolicy = "'none'");
await app.RunAsync();

/// <summary>Waits for the worker to update the database, then cleans up after an interrupted run.</summary>
internal sealed class Startup(IDbContextFactory<RagDbContext> factory, ChatService chats, IOptions<RagOptions> options) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            if (File.Exists(options.Value.DatabasePath) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any()) break;
            if (i == 120) throw new InvalidOperationException("The database is not ready. Is the worker running?");
            await Task.Delay(500, ct);
        }
        await chats.CloseInterruptedAsync(ct);
    }
    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken ct) => Task.CompletedTask;
}

public partial class Program;
