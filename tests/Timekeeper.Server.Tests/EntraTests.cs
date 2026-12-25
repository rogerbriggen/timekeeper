using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Auth;

namespace Timekeeper.Server.Tests;

public sealed class EntraTests : IDisposable
{
    private const string SessionCookie = "__Host-timekeeper";

    private readonly TempDatabase _database = new();
    private readonly FakeEntra _entra = new();

    public void Dispose() => _database.Dispose();

    private static async Task<SessionInfo> SessionAsync(Browser browser)
    {
        using var response = await browser.SendAsync(HttpMethod.Get, ApiRoutes.Session);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync(CoreJsonContext.Default.SessionInfo))!;
    }

    private static Task<HttpResponseMessage> SyncAsync(Browser browser) => browser.SendAsync(
        HttpMethod.Post, ApiRoutes.Sync, JsonContent.Create(new SyncRequest(null, 0, []), CoreJsonContext.Default.SyncRequest));

    private static async Task<HttpStatusCode> SyncStatusAsync(Browser browser)
    {
        using var response = await SyncAsync(browser);
        return response.StatusCode;
    }

    [Fact]
    public async Task WithoutConfigurationThereIsNoSignIn()
    {
        await using var server = new TestServer(_database);
        using var browser = new Browser(server);

        using var signIn = await browser.SendAsync(HttpMethod.Get, ApiRoutes.SignIn);
        using var callback = await browser.SendAsync(HttpMethod.Post, EntraSignIn.CallbackPath);
        using var signOut = await browser.SendAsync(HttpMethod.Post, ApiRoutes.SignOut);

        Assert.Equal(new SessionInfo(false, false, null), await SessionAsync(browser));
        Assert.Equal(HttpStatusCode.NotFound, signIn.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, callback.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(_database.Path)!, "keys")));
    }

    [Fact]
    public async Task TheSignInAsksOnlyForAnIdToken()
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var browser = new Browser(server);

        using var response = await browser.SendAsync(HttpMethod.Get, ApiRoutes.SignIn);

        var location = response.Headers.Location!;
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.StartsWith($"https://login.microsoftonline.com/{FakeEntra.Tenant}/", location.OriginalString);
        Assert.Equal("id_token", query["response_type"]);
        Assert.Equal("form_post", query["response_mode"]);
        Assert.Equal(FakeEntra.Client, query["client_id"]);
        Assert.Equal("https://time.example/api/auth/callback", query["redirect_uri"]);
        Assert.Equal("openid profile", query["scope"]);
    }

    [Fact]
    public async Task TheAllowedUserGetsTheSameDataAsTheApiKey()
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var shortcut = server.CreateApiClient();
        using var stamp = await shortcut.PostAsync(ApiRoutes.Stamps, null);
        using var browser = new Browser(server);
        Assert.Equal(new SessionInfo(true, false, null), await SessionAsync(browser));
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(browser));

        Assert.Equal(EntraSignIn.SucceededUrl, await browser.SignInAsync(nonce => _entra.Token(nonce)));

        Assert.Equal(new SessionInfo(true, true, "Test User"), await SessionAsync(browser));
        using var sync = await SyncAsync(browser);
        var response = await sync.Content.ReadFromJsonAsync(CoreJsonContext.Default.SyncResponse);
        Assert.Single(response!.Changes);

        var cookie = browser.SetCookies[SessionCookie].ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/;", cookie + ";");
        Assert.DoesNotContain("domain=", cookie);
        Assert.Contains("expires=", cookie);
    }

    [Theory]
    [InlineData("11111111-2222-3333-4444-555555555555", "&attempt=11111111-2222-3333-4444-555555555555")]
    [InlineData("https://foreign.example", "")]
    [InlineData("", "")]
    public async Task OnlyAValidAttemptIsReturnedToTheApp(string attempt, string expected)
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var browser = new Browser(server);

        var location = await browser.SignInAsync(
            nonce => _entra.Token(nonce), $"{ApiRoutes.SignIn}?{ApiRoutes.SignInAttempt}={Uri.EscapeDataString(attempt)}");

        Assert.Equal(EntraSignIn.SucceededUrl + expected, location);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("signature")]
    [InlineData("nonce")]
    public async Task OtherTokensAreRejected(string wrong)
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var browser = new Browser(server);
        const string other = "99999999-9999-9999-9999-999999999999";

        var location = await browser.SignInAsync(nonce => wrong switch
        {
            "user" => _entra.Token(nonce, user: other),
            "issuer" => _entra.Token(nonce, issuer: FakeEntra.Issuer.Replace(FakeEntra.Tenant, other)),
            "audience" => _entra.Token(nonce, audience: other),
            "signature" => _entra.Token(nonce, foreignKey: true),
            _ => _entra.Token("another-nonce"),
        });

        Assert.Equal(EntraSignIn.FailedUrl, location);
        Assert.False(browser.Cookies.ContainsKey(SessionCookie));
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(browser));
    }

    [Fact]
    public async Task ASessionCannotCallTheStampEndpoint()
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var browser = new Browser(server);
        await browser.SignInAsync(nonce => _entra.Token(nonce));

        using var response = await browser.SendAsync(HttpMethod.Post, ApiRoutes.Stamps);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SigningOutEndsTheSession()
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var browser = new Browser(server);
        await browser.SignInAsync(nonce => _entra.Token(nonce));

        using var response = await browser.SendAsync(HttpMethod.Post, ApiRoutes.SignOut);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False((await SessionAsync(browser)).IsSignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(browser));
    }

    [Fact]
    public async Task ARequestWithoutTheSessionCookieDoesNotDeleteIt()
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var foreignPage = new Browser(server);

        using var response = await foreignPage.SendAsync(HttpMethod.Post, ApiRoutes.SignOut);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task TheSessionEndsAfterItsLifetimeEvenIfItIsUsed()
    {
        await using var server = new TestServer(_database, entra: _entra);
        using var browser = new Browser(server);
        await browser.SignInAsync(nonce => _entra.Token(nonce));

        server.Clock.Now += EntraSignIn.SessionLifetime - TimeSpan.FromMinutes(1);
        Assert.Equal(HttpStatusCode.OK, await SyncStatusAsync(browser));

        server.Clock.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(browser));
    }

    [Fact]
    public async Task TheSessionSurvivesARestartButNotAnotherUser()
    {
        Dictionary<string, string> cookies;
        await using (var server = new TestServer(_database, entra: _entra))
        {
            using var browser = new Browser(server);
            await browser.SignInAsync(nonce => _entra.Token(nonce));
            cookies = browser.Cookies;
        }

        await using (var restarted = new TestServer(_database, entra: _entra))
        {
            using var browser = new Browser(restarted);
            browser.Cookies[SessionCookie] = cookies[SessionCookie];
            Assert.Equal(HttpStatusCode.OK, await SyncStatusAsync(browser));
        }

        _entra.Settings["Timekeeper:Entra:UserObjectId"] = "99999999-9999-9999-9999-999999999999";
        await using var changed = new TestServer(_database, entra: _entra);
        using var rejected = new Browser(changed);
        rejected.Cookies[SessionCookie] = cookies[SessionCookie];
        Assert.Equal(HttpStatusCode.Unauthorized, await SyncStatusAsync(rejected));
    }

    [Fact]
    public async Task EntraWorksWithoutAnApiKey()
    {
        await using var server = new TestServer(_database, apiKey: "", entra: _entra);
        using var browser = new Browser(server);
        await browser.SignInAsync(nonce => _entra.Token(nonce));

        using var key = server.CreateApiClient("anything-at-all-0123456789");
        using var rejected = await key.PostSyncAsync(new SyncRequest(null, 0, []));

        Assert.Equal(HttpStatusCode.OK, await SyncStatusAsync(browser));
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    [Theory]
    [InlineData("TenantId", "common")]
    [InlineData("ClientId", "")]
    [InlineData("UserObjectId", "")]
    public async Task AnIncompleteConfigurationStopsTheStart(string setting, string value)
    {
        _entra.Settings[$"Timekeeper:Entra:{setting}"] = value;
        await using var server = new TestServer(_database, entra: _entra);

        var error = Assert.ThrowsAny<Exception>(() => server.CreateClient());

        Assert.Contains($"Timekeeper:Entra:{setting}", error.ToString());
    }
}
