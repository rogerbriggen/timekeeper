using Microsoft.Extensions.Logging;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Platform;

namespace Timekeeper.UI.Services;

/// <summary>Runs the synchronization in the background. It never throws into the UI.</summary>
public sealed class SyncService : IDisposable
{
    public static readonly TimeSpan Debounce = TimeSpan.FromSeconds(2);

    // Each time another tab has made progress, so more than a few in a row mean that it does the work anyway.
    private const int MaxAttempts = 3;

    private readonly SyncClient _client;
    private readonly SettingsService _settings;
    private readonly IPlatform _platform;
    private readonly ISyncLock _syncLock;
    private readonly TimeProvider _time;
    private readonly ILogger<SyncService> _logger;
    private readonly CancellationTokenSource _disposed = new();
    private readonly Lock _lock = new();
    private ITimer? _debounce;
    private Task? _running;
    private bool _again;
    private bool _started;

    public SyncService(SyncClient client, SettingsService settings, IPlatform platform, ISyncLock syncLock, TimeProvider time, ILogger<SyncService> logger)
    {
        _client = client;
        _settings = settings;
        _platform = platform;
        _syncLock = syncLock;
        _time = time;
        _logger = logger;
    }

    /// <summary>True also while another tab syncs and this one waits for it.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Result of the last attempt; null before the first one.</summary>
    public SyncResult? LastResult { get; private set; }

    /// <summary>True if the last attempt failed for a local reason, for example the storage.</summary>
    public bool HasFailed { get; private set; }

    /// <summary>True if the session of the account has ended.</summary>
    public bool NeedsSignIn { get; private set; }

    public DateTimeOffset? LastSuccess { get; private set; }

    public event Action? StateChanged;

    /// <summary>Raised when entries were received from the backend.</summary>
    public event Action? Changed;

    /// <summary>Syncs once and then whenever the app is resumed. Further calls do nothing.</summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _platform.Resumed += OnResumed;
        _ = SyncNowAsync();
    }

    /// <summary>Syncs shortly, so that several changes in a row lead to one run.</summary>
    public void RequestSync()
    {
        lock (_lock)
        {
            if (_disposed.IsCancellationRequested)
            {
                return;
            }

            _debounce ??= _time.CreateTimer(_ => _ = SyncNowAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _debounce.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    public Task SyncNowAsync()
    {
        lock (_lock)
        {
            if (_running is { IsCompleted: false })
            {
                _again = true;
                return _running;
            }

            return _running = RunAsync();
        }
    }

    public void Dispose()
    {
        _platform.Resumed -= OnResumed;
        lock (_lock)
        {
            _disposed.Cancel();
            _debounce?.Dispose();
        }
    }

    private void OnResumed() => _ = SyncNowAsync();

    private async Task RunAsync()
    {
        // Lets SyncNowAsync store the task before anything can call back into it.
        await Task.Yield();

        while (true)
        {
            await SyncOnceAsync();
            lock (_lock)
            {
                if (!_again || _disposed.IsCancellationRequested)
                {
                    _running = null;
                    return;
                }

                _again = false;
            }
        }
    }

    private async Task SyncOnceAsync()
    {
        var received = 0;
        IsRunning = true;
        Raise(StateChanged);
        try
        {
            await using var held = await _syncLock.AcquireAsync(_disposed.Token);

            SyncSettings settings;
            SyncResult result;
            var attempt = 0;
            do
            {
                // Another tab may have changed the server or turned the sync off, also while this one was waiting or syncing.
                // The entries, which all tabs share, must not go to the old server then.
                settings = (await _settings.ReloadAsync()).Sync;
                result = settings.Enabled
                    ? await _client.SyncAsync(settings, async () => (await _settings.ReloadAsync()).Sync, _disposed.Token)
                    : new SyncResult(SyncStatus.NotConfigured, 0, 0);
                received += result.Received;
            }
            while (result.Status == SyncStatus.Busy && ++attempt < MaxAttempts);

            LastResult = result;
            HasFailed = false;

            // Being offline says nothing about the session.
            if (!settings.Enabled || !settings.UseAccount || result.Status is SyncStatus.Success or SyncStatus.Unauthorized)
            {
                NeedsSignIn = settings.UseAccount && result.Status == SyncStatus.Unauthorized;
            }

            if (result.Status == SyncStatus.Success)
            {
                LastSuccess = _time.GetUtcNow();
            }
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Synchronization failed.");
            HasFailed = true;
        }

        IsRunning = false;
        if (received > 0)
        {
            Raise(Changed);
        }

        Raise(StateChanged);
    }

    private void Raise(Action? handlers)
    {
        try
        {
            handlers?.Invoke();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "A synchronization event handler failed.");
        }
    }
}
