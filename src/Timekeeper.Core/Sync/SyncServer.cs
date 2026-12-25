namespace Timekeeper.Core.Sync;

public enum SyncServerError
{
    None,

    /// <summary>Not a complete address with HTTP or HTTPS.</summary>
    Invalid,

    /// <summary>Anybody on the way to this server could read and change the API key and the entries.</summary>
    NotEncrypted,
}

/// <summary>Decides to which servers the app may send the credentials and the entries.</summary>
public static class SyncServer
{
    /// <summary>
    /// Every server needs HTTPS, except the one which provides the app, and this device. The server allows the browser the same
    /// connections, see ResponseHeaders. A content security policy has no IPv6 addresses, therefore "[::1]" is not accepted here either.
    /// </summary>
    /// <param name="server">The address from the settings; empty for the server which provides the app.</param>
    /// <param name="app">The address of the app, or null if no server provides it.</param>
    /// <param name="address">The address to use, or null in case of an error.</param>
    public static SyncServerError Check(string? server, Uri? app, out Uri? address)
    {
        address = null;
        var result = app;
        if (!string.IsNullOrWhiteSpace(server) && !Uri.TryCreate(server.Trim(), UriKind.Absolute, out result))
        {
            return SyncServerError.Invalid;
        }

        if (result is not { IsAbsoluteUri: true } || (result.Scheme != Uri.UriSchemeHttp && result.Scheme != Uri.UriSchemeHttps))
        {
            return SyncServerError.Invalid;
        }

        if (result.Scheme == Uri.UriSchemeHttp && !IsThisDevice(result) && !IsSameOrigin(result, app))
        {
            return SyncServerError.NotEncrypted;
        }

        address = result;
        return SyncServerError.None;
    }

    private static bool IsThisDevice(Uri address) => address.Host is "localhost" or "127.0.0.1";

    private static bool IsSameOrigin(Uri address, Uri? app) =>
        app is { IsAbsoluteUri: true }
        && Uri.Compare(address, app, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;
}
