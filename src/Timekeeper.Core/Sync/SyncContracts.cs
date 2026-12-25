using Timekeeper.Core.Model;

namespace Timekeeper.Core.Sync;

/// <summary>Contract between app and backend. Shared by both sides.</summary>
public static class ApiRoutes
{
    public const string Sync = "/api/v1/sync";
    public const string Stamps = "/api/v1/stamps";
    public const string Session = "/api/v1/session";
    public const string SignIn = "/api/auth/signin";
    public const string SignOut = "/api/auth/signout";

    /// <summary>
    /// Query parameter of <see cref="SignIn"/> with a GUID. The backend returns it after a successful sign-in, so that the app
    /// recognizes the sign-in which it has started.
    /// </summary>
    public const string SignInAttempt = "attempt";

    public const string ApiKeyHeader = "X-Api-Key";
}

public static class SyncLimits
{
    /// <summary>Maximum number of entries in one request and in one page of a response.</summary>
    public const int PageSize = 500;
}

/// <param name="DatasetId">Data set the cursor belongs to, or null on first contact.</param>
/// <param name="Cursor">Highest revision the client has received; 0 for everything.</param>
/// <param name="Changes">Local changes, at most <see cref="SyncLimits.PageSize"/>.</param>
public sealed record SyncRequest(Guid? DatasetId, long Cursor, IReadOnlyList<TimeEntry> Changes);

/// <param name="ResetRequired">
/// The cursor belongs to another data set. Nothing was stored; the client has to reset its sync state and start again.
/// </param>
/// <param name="Changes">
/// Entries with a revision above the cursor, plus the current version of each pushed entry that lost a conflict.
/// </param>
public sealed record SyncResponse(Guid DatasetId, bool ResetRequired, long Cursor, bool HasMore, IReadOnlyList<TimeEntry> Changes);

/// <param name="CanSignIn">The backend offers the sign-in with a Microsoft account.</param>
/// <param name="Name">Display name of the signed-in user, if known.</param>
public sealed record SessionInfo(bool CanSignIn, bool IsSignedIn, string? Name);

/// <summary>Body of the stamp endpoint; every property is optional.</summary>
/// <param name="Time">Time with UTC offset; the current time in the time zone of the server configuration if missing.</param>
/// <param name="Inactive">The timestamp does not count until the user activates it in the app.</param>
public sealed record StampRequest(DateTimeOffset? Time, string? Note, bool Inactive = false);
