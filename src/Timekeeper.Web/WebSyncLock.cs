using Microsoft.JSInterop;
using Timekeeper.UI.Platform;

// Interop errors are meant to reach the caller, which reports them to the user.
#pragma warning disable BL0016

namespace Timekeeper.Web;

/// <summary>A lock of the Web Locks API, which all tabs of the browser share.</summary>
internal sealed class WebSyncLock(IJSRuntime js) : ISyncLock
{
    // Longer than a usual sync. A slower one only costs an additional request if two tabs overlap then.
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private Task<IJSObjectReference>? _module;

    private Task<IJSObjectReference> Module => _module is { IsFaulted: false }
        ? _module
        : _module = js.InvokeAsync<IJSObjectReference>("import", "./js/sync-lock.js").AsTask();

    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct = default)
    {
        // Not cancelled in JavaScript, because a lock obtained afterwards would never be released.
        var module = await Module;
        var held = new Held(await module.InvokeAsync<IJSObjectReference>("acquire", CancellationToken.None, MaxWait.TotalMilliseconds));
        if (ct.IsCancellationRequested)
        {
            await held.DisposeAsync();
            ct.ThrowIfCancellationRequested();
        }

        return held;
    }

    private sealed class Held(IJSObjectReference handle) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await handle.InvokeVoidAsync("release");
            await handle.DisposeAsync();
        }
    }
}
