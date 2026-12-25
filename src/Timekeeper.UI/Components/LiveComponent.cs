using Microsoft.AspNetCore.Components;
using Timekeeper.UI.Platform;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Components;

/// <summary>
/// Base of pages showing calculated time: reloads after changes, when the app is resumed and periodically,
/// so that running time and the current day stay correct.
/// </summary>
public abstract class LiveComponent : ComponentBase, IDisposable
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(15);

    private ITimer? _timer;
    private int _version;
    private bool _disposed;

    [Inject] protected EntryService Entries { get; set; } = default!;

    [Inject] private SyncService Sync { get; set; } = default!;

    [Inject] private SettingsService Settings { get; set; } = default!;

    [Inject] private IPlatform Platform { get; set; } = default!;

    [Inject] private TimeProvider Clock { get; set; } = default!;

    /// <summary>Loads the data and returns the action which shows it.</summary>
    protected abstract Task<Action> FetchAsync();

    protected override void OnInitialized()
    {
        Entries.Changed += Refresh;
        Sync.Changed += Refresh;
        Settings.Changed += Refresh;
        Platform.Resumed += Refresh;
        _timer = Clock.CreateTimer(_ => Refresh(), null, RefreshInterval, RefreshInterval);
    }

    protected override Task OnParametersSetAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        var version = ++_version;
        var apply = await FetchAsync();

        // An older load which finishes late must not overwrite a newer one.
        if (version == _version && !_disposed)
        {
            apply();
        }
    }

    private void Refresh() => _ = InvokeAsync(async () =>
    {
        try
        {
            await LoadAsync();
            StateHasChanged();
        }
        catch (Exception e)
        {
            await DispatchExceptionAsync(e);
        }
    });

    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
        Entries.Changed -= Refresh;
        Sync.Changed -= Refresh;
        Settings.Changed -= Refresh;
        Platform.Resumed -= Refresh;
        GC.SuppressFinalize(this);
    }
}
