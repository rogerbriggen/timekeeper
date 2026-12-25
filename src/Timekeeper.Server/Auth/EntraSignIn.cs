using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Auth;

/// <summary>
/// Sign-in with Entra ID. The server signs the user in and issues a session cookie, so the app never sees a token.
/// Only the ID token is needed, therefore there is no client secret which could leak or expire.
/// </summary>
public static class EntraSignIn
{
    public const string SessionScheme = "Session";
    public const string EntraScheme = "Entra";
    public const string CallbackPath = "/api/auth/callback";
    public const string SucceededUrl = "/settings?signin=ok";
    public const string FailedUrl = "/settings?signin=failed";

    /// <summary>Not extended by use, so that a blocked account loses its access at the latest after this time.</summary>
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(90);

    private const string ObjectIdClaim = "oid";
    private const string NameClaim = "name";

    public static void AddEntraSignIn(this AuthenticationBuilder authentication, EntraOptions entra)
    {
        authentication.AddCookie(SessionScheme, options =>
        {
            // The prefix makes browsers insist on HTTPS and on this exact host.
            options.Cookie.Name = "__Host-timekeeper";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.IsEssential = true;
            options.ExpireTimeSpan = SessionLifetime;
            options.SlidingExpiration = false;

            // The callers are scripts, a redirect to a page would not help them.
            options.Events.OnRedirectToLogin = context => Status(context, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = context => Status(context, StatusCodes.Status403Forbidden);
            options.Events.OnValidatePrincipal = ValidateSessionAsync;
        });

        authentication.AddOpenIdConnect(EntraScheme, options =>
        {
            options.Authority = $"https://login.microsoftonline.com/{entra.TenantId.Trim()}/v2.0";
            options.ClientId = entra.ClientId.Trim();
            options.ResponseType = OpenIdConnectResponseType.IdToken;
            options.ResponseMode = OpenIdConnectResponseMode.FormPost;
            options.CallbackPath = CallbackPath;
            options.SignInScheme = SessionScheme;
            options.MapInboundClaims = false;

            // Otherwise a browser signed in with another account could never get past the rejection.
            options.Prompt = OpenIdConnectPrompt.SelectAccount;
            options.Events.OnTokenValidated = AcceptUserAsync;
            options.Events.OnRemoteFailure = context =>
            {
                Logger(context.HttpContext).LogWarning("The sign-in with Entra failed: {Reason}", context.Failure?.Message);
                context.Response.Redirect(FailedUrl);
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });

        // In a persistent folder, because the session cookies must survive a new container.
        var services = authentication.Services;
        services.AddDataProtection().SetApplicationName("Timekeeper");
        services.AddOptions<KeyManagementOptions>().Configure<IOptions<TimekeeperOptions>, IHostEnvironment, ILoggerFactory>(
            (options, settings, environment, logger) => options.XmlRepository = new FileSystemXmlRepository(
                new DirectoryInfo(KeysPath(settings.Value, environment)), logger));
    }

    private static string KeysPath(TimekeeperOptions options, IHostEnvironment environment) =>
        string.IsNullOrWhiteSpace(options.KeysPath)
            ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath, environment.ContentRootPath))!, "keys")
            : Path.GetFullPath(options.KeysPath, environment.ContentRootPath);

    private static Task AcceptUserAsync(TokenValidatedContext context)
    {
        var options = Options(context.HttpContext);
        var objectId = context.Principal?.FindFirstValue(ObjectIdClaim);
        if (!IsAllowed(objectId, options.Entra))
        {
            context.Fail($"The account with the object id '{objectId}' is not allowed.");
            return Task.CompletedTask;
        }

        // Only what is needed goes into the cookie.
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, options.UserId), new(ObjectIdClaim, objectId!)];
        if (context.Principal!.FindFirstValue(NameClaim) is { Length: > 0 } name)
        {
            claims.Add(new Claim(NameClaim, name));
        }

        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SessionScheme, NameClaim, null));
        context.Properties!.IsPersistent = true;
        return Task.CompletedTask;
    }

    /// <summary>A changed configuration also applies to sessions which already exist.</summary>
    private static Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var options = Options(context.HttpContext);
        if (!IsAllowed(context.Principal?.FindFirstValue(ObjectIdClaim), options.Entra)
            || context.Principal!.FindFirstValue(ClaimTypes.NameIdentifier) != options.UserId)
        {
            context.RejectPrincipal();
        }

        return Task.CompletedTask;
    }

    private static bool IsAllowed(string? objectId, EntraOptions entra) =>
        Guid.TryParse(objectId, out var actual) && Guid.TryParse(entra.UserObjectId, out var allowed) && actual == allowed;

    private static TimekeeperOptions Options(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<TimekeeperOptions>>().Value;

    internal static ILogger Logger(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(EntraSignIn));

    private static Task Status(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }
}
