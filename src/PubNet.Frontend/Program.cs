using Blazored.LocalStorage;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;
using PubNet.Frontend;
using PubNet.Frontend.Services;
using PubNet.SDK.Extensions;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// set up logging
#if DEBUG
builder.Services.AddScoped<SimpleConsoleLoggerProvider>();
await using (var tempProvider = builder.Services.BuildServiceProvider())
{
	builder.Logging.ClearProviders();
	builder.Logging.AddProvider(tempProvider.GetRequiredService<SimpleConsoleLoggerProvider>());
	builder.Logging.SetMinimumLevel(LogLevel.Trace);
	builder.Logging.AddFilter("Microsoft.AspNetCore.Components.RenderTree", LogLevel.Error);
	builder.Logging.AddFilter("Microsoft.Extensions.Http.DefaultHttpClientFactory", LogLevel.Information);
}
#else
builder.Logging.SetMinimumLevel(LogLevel.Error);
#endif

// API client services
var bap = new BaseAddressProvider(
#if DEBUG
	"https://localhost:7171/api/"
#else
	builder.HostEnvironment.BaseAddress.TrimEnd('/') + "/api/"
#endif
);
builder.Services.AddSingleton(bap);
builder.Services.AddBlazoredLocalStorage();

builder.Services
	.AddPubNetApiServices<BrowserLoginTokenStorage>(bap.BaseUri)
	.AddConcurrentRequestPrevention()
	.AddCaching();

builder.Services.AddMudServices();

// set up common services
builder.Services
	.AddSingleton<TextGenerator>()
	.AddScoped<OnboardingService>()
	.AddScoped<ClipboardService>()
	.AddScoped<AlertService>();

var app = builder.Build();

app.Services.GetRequiredService<ILogger<Program>>().LogInformation("Using base address {BaseAddress}", bap.BaseUri);

await app.RunAsync();
