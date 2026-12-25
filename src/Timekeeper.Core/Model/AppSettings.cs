namespace Timekeeper.Core.Model;

/// <summary>Settings of this device. They are stored locally and are not synced.</summary>
public sealed record AppSettings
{
    public WorkSettings Work { get; init; } = new();

    /// <summary>"de", "en", or null to follow the browser.</summary>
    public string? Language { get; init; }

    public SyncSettings Sync { get; init; } = new();
}

public sealed record SyncSettings
{
    public bool Enabled { get; init; }

    /// <summary>Base address of the backend, or null if the backend serves this app.</summary>
    public string? ServerUrl { get; init; }

    public string? ApiKey { get; init; }

    /// <summary>Uses the session of the signed-in Microsoft account instead of the API key.</summary>
    public bool UseAccount { get; init; }

    /// <summary>The app has left for the sign-in and waits for the result. Stored, because the app is loaded again afterwards.</summary>
    public bool SignInStarted { get; init; }
}
