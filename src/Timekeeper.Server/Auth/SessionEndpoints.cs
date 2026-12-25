using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Options;

namespace Timekeeper.Server.Auth;

public static class SessionEndpoints
{
    /// <summary>These answer also without Entra, so that the app can find out what is available.</summary>
    public static void MapSession(this IEndpointRouteBuilder app)
    {
        app.MapGet(ApiRoutes.Session, GetAsync).AllowAnonymous();
        app.MapGet(ApiRoutes.SignIn, SignInAsync).AllowAnonymous();
        app.MapPost(ApiRoutes.SignOut, SignOutAsync).AllowAnonymous();
    }

    private static async Task<IResult> GetAsync(HttpContext http, IOptions<TimekeeperOptions> options)
    {
        http.Response.Headers.CacheControl = "no-store";
        var info = new SessionInfo(false, false, null);
        if (options.Value.Entra.IsEnabled)
        {
            var session = await http.AuthenticateAsync(EntraSignIn.SessionScheme);
            info = new SessionInfo(true, session.Succeeded, session.Principal?.Identity?.Name);
        }

        return TypedResults.Json(info, CoreJsonContext.Default.SessionInfo);
    }

    private static async Task SignInAsync(HttpContext http, IOptions<TimekeeperOptions> options)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!options.Value.Entra.IsEnabled)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        try
        {
            // Without an attempt the request comes from an app which is older than this parameter.
            var returnUrl = Guid.TryParse(http.Request.Query[ApiRoutes.SignInAttempt], out var attempt)
                ? $"{EntraSignIn.SucceededUrl}&{ApiRoutes.SignInAttempt}={attempt}"
                : EntraSignIn.SucceededUrl;
            await http.ChallengeAsync(EntraSignIn.EntraScheme, new AuthenticationProperties { RedirectUri = returnUrl });
        }
        catch (InvalidOperationException e)
        {
            // The metadata of the tenant could not be loaded.
            EntraSignIn.Logger(http).LogError(e, "The sign-in with Entra could not be started.");
            http.Response.Redirect(EntraSignIn.FailedUrl);
        }
    }

    private static async Task<IResult> SignOutAsync(HttpContext http, IOptions<TimekeeperOptions> options)
    {
        // A foreign page can send this request, but without the strict cookie. It must not end the session.
        if (options.Value.Entra.IsEnabled && (await http.AuthenticateAsync(EntraSignIn.SessionScheme)).Succeeded)
        {
            await http.SignOutAsync(EntraSignIn.SessionScheme);
        }

        return TypedResults.NoContent();
    }
}
