using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Auth;

namespace Timekeeper.Server.Tests;

/// <summary>Issues ID tokens like Entra ID, without a network.</summary>
internal sealed class FakeEntra
{
    public const string Tenant = "11111111-1111-1111-1111-111111111111";
    public const string Client = "22222222-2222-2222-2222-222222222222";
    public const string User = "33333333-3333-3333-3333-33333333333a";
    public const string Issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };

    public Dictionary<string, string> Settings { get; } = new()
    {
        ["Timekeeper:Entra:TenantId"] = Tenant,
        ["Timekeeper:Entra:ClientId"] = Client,
        ["Timekeeper:Entra:UserObjectId"] = User,
    };

    public void Configure(IServiceCollection services) =>
        services.PostConfigure<OpenIdConnectOptions>(EntraSignIn.EntraScheme, options =>
        {
            var configuration = new OpenIdConnectConfiguration
            {
                Issuer = Issuer,
                AuthorizationEndpoint = $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/authorize",
            };
            configuration.SigningKeys.Add(_key);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        });

    public string Token(string nonce, string user = User, string issuer = Issuer, string audience = Client, bool foreignKey = false)
    {
        var key = foreignKey ? new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test" } : _key;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            IssuedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Expires = new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Claims = new Dictionary<string, object> { ["sub"] = "subject", ["oid"] = user, ["name"] = "Test User", ["nonce"] = nonce },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }
}

/// <summary>Keeps cookies regardless of their dates, because the clock of the server is a fake.</summary>
internal sealed class Browser(TestServer server) : IDisposable
{
    private readonly HttpClient _client = server.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = false,
        BaseAddress = new Uri("https://time.example"),
    });

    public Dictionary<string, string> Cookies { get; } = [];

    /// <summary>The last Set-Cookie header of each cookie.</summary>
    public Dictionary<string, string> SetCookies { get; } = [];

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        if (Cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", Cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await _client.SendAsync(request);
        foreach (var header in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        {
            var pair = header.Split(';')[0].Split('=', 2);
            SetCookies[pair[0]] = header;
            if (pair[1].Length == 0)
            {
                Cookies.Remove(pair[0]);
            }
            else
            {
                Cookies[pair[0]] = pair[1];
            }
        }

        return response;
    }

    /// <summary>Runs the whole sign-in and returns the address to which the server finally redirects.</summary>
    public async Task<string?> SignInAsync(Func<string, string> createToken, string address = ApiRoutes.SignIn)
    {
        using var start = await SendAsync(HttpMethod.Get, address);
        Assert.True(start.StatusCode == HttpStatusCode.Redirect, await start.Content.ReadAsStringAsync());
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);

        using var end = await SendAsync(HttpMethod.Post, EntraSignIn.CallbackPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["id_token"] = createToken(query["nonce"].ToString()),
            ["state"] = query["state"].ToString(),
        }));
        Assert.Equal(HttpStatusCode.Redirect, end.StatusCode);
        return end.Headers.Location?.OriginalString;
    }

    public void Dispose() => _client.Dispose();
}
