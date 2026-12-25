using Microsoft.AspNetCore.Components;

namespace Timekeeper.UI.Platform;

/// <summary>What the UI needs from its host.</summary>
public interface IPlatform
{
    /// <summary>Public address of the app with a trailing slash; used to build links for automation.</summary>
    string AppUrl { get; }

    /// <summary>Raised when the app became visible again or the device came online.</summary>
    event Action? Resumed;

    event Action? UpdateAvailable;

    bool IsUpdateAvailable { get; }

    Task ApplyUpdateAsync();

    /// <summary>Saves or shares a file. False if the user has cancelled, as far as the host can tell.</summary>
    Task<bool> SaveFileAsync(string fileName, string contentType, byte[] content);

    Task CopyTextAsync(string text);

    Task ReloadAsync();

    /// <summary>Opens a &lt;dialog&gt; element as modal dialog.</summary>
    Task ShowModalAsync(ElementReference dialog);

    Task CloseModalAsync(ElementReference dialog);
}
