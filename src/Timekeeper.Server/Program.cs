using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Auth;
using Timekeeper.Server.Data;
using Timekeeper.Server.Hosting;
using Timekeeper.Server.Options;
using Timekeeper.Server.Stamps;
using Timekeeper.Server.Sync;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTimekeeperOptions();
builder.Services.AddTimekeeperAuth(builder.Configuration);
builder.Services.AddTimekeeperDatabase(builder.Configuration);
builder.Services.AddTimekeeperCors();
builder.Services.AddResponseHeaders();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<SyncService>();
builder.Services.AddScoped<StampService>();
builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, CoreJsonContext.Default);
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<EntryKind>());
});

var app = builder.Build();

var settings = app.Services.GetRequiredService<IOptions<TimekeeperOptions>>().Value;
if (string.IsNullOrWhiteSpace(settings.ApiKey) && !settings.Entra.IsEnabled)
{
    app.Logger.LogWarning("Neither Timekeeper:ApiKey nor Timekeeper:Entra is set. The app is served, but every API call is rejected.");
}

await app.MigrateDatabaseAsync();

app.UseResponseHeaders();
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    api =>
    {
        api.UseStatusCodePages();
        api.UseDatabaseUnavailableResponse();
    });

app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();

var api = app.MapGroup("").RequireCors(CorsSetup.Policy);
api.MapGroup("").RequireAuthorization(AuthSetup.ApiPolicy).MapSync();
api.MapGroup("").RequireAuthorization(AuthSetup.ApiKeyPolicy).MapStamps();
app.MapSession();

// Without this, unknown API paths would be answered by the fallback to index.html.
app.Map("/api/{**path}", () => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound));

// Serves the PWA, including the fallback to index.html for deep links (StaticWebAssetSpaFallbackEnabled).
app.MapStaticAssets();

app.Run();
