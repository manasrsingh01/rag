using LocalRag.Infrastructure;
using LocalRag.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Logging.AddPrivateLogging();
builder.Services.AddLocalRag(builder.Configuration).AddHostedService<IngestionWorker>().AddHostedService<FolderWatcher>();
await builder.Build().RunAsync();
