using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;

namespace Timekeeper.UI.Services;

/// <summary>
/// Sign-in with a Microsoft account, if the backend which serves this app offers it.
/// The browser keeps the session in a cookie, the app only knows whether there is one.
/// </summary>
public sealed class AccountService(HttpClient http, SettingsService settings, NavigationManager navigation)
{
    /// <summary>Null if the backend cannot be reached or does not know this function.</summary>
    public async Task<SessionInfo?> GetSessionAsync()
    {
        try
        {
            return await http.GetFromJsonAsync(ApiRoutes.Session, CoreJsonContext.Default.SessionInfo);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or NotSupportedException)
        {
            // A static host without a backend answers with index.html or 404.
            return null;
        }
    }

    /// <summary>
    /// Leaves the app; the backend returns to the settings page. False if the app does not use the server which provides it:
    /// another tab may have changed the server since the button was shown, and the sign-in would undo that.
    /// </summary>
    public async Task<bool> SignInAsync()
    {
        var attempt = Guid.NewGuid();
        var isStarted = false;
        await settings.UpdateAsync(s =>
        {
            isStarted = string.IsNullOrWhiteSpace(s.Sync.ServerUrl);
            return isStarted ? s with { Sync = s.Sync with { SignInAttempt = attempt } } : s;
        });
        if (isStarted)
        {
            navigation.NavigateTo($"{ApiRoutes.SignIn}?{ApiRoutes.SignInAttempt}={attempt}", forceLoad: true);
        }

        return isStarted;
    }

    /// <summary>
    /// Uses the session for the sync from now on and removes the API key. False, and nothing of this happens, if there is
    /// no session or if the address does not belong to the sign-in which the app has started: a foreign link can lead here as well.
    /// </summary>
    public async Task<bool> CompleteSignInAsync()
    {
        var parameters = new Uri(navigation.Uri).Query.TrimStart('?').Split('&');
        if (await GetSessionAsync() is not { IsSignedIn: true })
        {
            return false;
        }

        // Compared with the stored settings while they are changed, because another tab may have started a newer sign-in.
        var isCompleted = false;
        await settings.UpdateAsync(s =>
        {
            isCompleted = s.Sync.SignInAttempt is { } attempt && parameters.Contains($"{ApiRoutes.SignInAttempt}={attempt}");

            // The key is not needed any more, and scripts could read it, unlike the cookie of the session.
            return !isCompleted ? s : s with
            {
                Sync = s.Sync with { Enabled = true, UseAccount = true, ServerUrl = null, ApiKey = null, SignInAttempt = null },
            };
        });
        return isCompleted;
    }

    /// <summary>
    /// Ends the session. If the sync uses it, the sync is turned off and a stored API key is removed as well, because it would
    /// keep the access open.
    /// </summary>
    /// <exception cref="HttpRequestException">The session still exists, because the backend was not reached.</exception>
    public async Task SignOutAsync()
    {
        using var response = await http.PostAsync(ApiRoutes.SignOut, null);
        response.EnsureSuccessStatusCode();

        // Without the account, the sync was set up independently of the session, maybe in another tab, and stays. In both cases
        // a sign-in which has not returned yet must not turn on the sync any more.
        await settings.UpdateAsync(s => s with
        {
            Sync = s.Sync.UseAccount
                ? s.Sync with { Enabled = false, UseAccount = false, ApiKey = null, SignInAttempt = null }
                : s.Sync with { SignInAttempt = null },
        });
    }
}
