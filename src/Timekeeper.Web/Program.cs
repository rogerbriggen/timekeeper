using System.Globalization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.UI;
using Timekeeper.UI.Platform;
using Timekeeper.UI.Services;
using Timekeeper.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<Routes>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var appUrl = builder.HostEnvironment.BaseAddress;
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(appUrl) });
builder.Services.AddScoped<IndexedDbStore>();
builder.Services.AddScoped<IEntryStore>(s => s.GetRequiredService<IndexedDbStore>());
builder.Services.AddScoped<ISettingsStore>(s => s.GetRequiredService<IndexedDbStore>());
builder.Services.AddScoped<ILinkStore>(s => s.GetRequiredService<IndexedDbStore>());
builder.Services.AddScoped(s => new WebPlatform(s.GetRequiredService<IJSRuntime>(), appUrl));
builder.Services.AddScoped<IPlatform>(s => s.GetRequiredService<WebPlatform>());
builder.Services.AddScoped<ISyncLock, WebSyncLock>();
builder.Services.AddTimekeeperUi();

var host = builder.Build();

var platform = host.Services.GetRequiredService<WebPlatform>();
await platform.InitializeAsync();

var settings = new AppSettings();
try
{
    settings = await host.Services.GetRequiredService<SettingsService>().GetAsync();
}
catch (Exception e)
{
    // Without storage the app still starts and reports the problem when something is saved.
    Console.Error.WriteLine($"The settings could not be loaded: {e.Message}");
}

// Has to happen before the app runs, so that the resources of this language are loaded.
var culture = LanguageResolver.Resolve(settings.Language, await platform.GetLanguagesAsync());
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = culture;
await platform.SetDocumentLanguageAsync(culture.TwoLetterISOLanguageName);

await host.RunAsync();
