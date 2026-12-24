using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;

namespace Timekeeper.UI.Services;

public sealed class SettingsService(ISettingsStore store)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings? _current;

    public event Action? Changed;

    public async Task<AppSettings> GetAsync() => _current ??= await store.LoadAsync();

    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated;

        // Without the gate, two quick changes could start from the same settings and undo each other.
        await _gate.WaitAsync();
        try
        {
            // Another tab may have changed other settings since this one has loaded them.
            updated = change(await store.LoadAsync());
            await store.SaveAsync(updated);
            _current = updated;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
        return updated;
    }
}
