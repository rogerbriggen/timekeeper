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
builder.Services.AddTimekeeperAuth();
builder.Services.AddTimekeeperDatabase();
builder.Services.AddTimekeeperCors();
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

if (string.IsNullOrWhiteSpace(app.Services.GetRequiredService<IOptions<TimekeeperOptions>>().Value.ApiKey))
{
    app.Logger.LogWarning("Timekeeper:ApiKey is not set. The app is served, but every API call is rejected.");
}

await app.MigrateDatabaseAsync();

app.UseResponseHeaders();
app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/api"),
    api => api.UseStatusCodePages());

app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();

var api = app.MapGroup("").RequireAuthorization(AuthSetup.ApiPolicy).RequireCors(CorsSetup.Policy);
api.MapSync();
api.MapStamps();

// Without this, unknown API paths would be answered by the fallback to index.html.
app.Map("/api/{**path}", () => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound));

// Serves the PWA, including the fallback to index.html for deep links (StaticWebAssetSpaFallbackEnabled).
app.MapStaticAssets();

app.Run();
