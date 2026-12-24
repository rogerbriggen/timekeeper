using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;

namespace Timekeeper.UI.Services;

public sealed class SettingsService(ISettingsStore store)
{
    private AppSettings? _current;

    public event Action? Changed;

    public async Task<AppSettings> GetAsync() => _current ??= await store.LoadAsync();

    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        // Another tab may have changed other settings since this one has loaded them.
        var updated = change(await store.LoadAsync());
        await store.SaveAsync(updated);
        _current = updated;
        Changed?.Invoke();
        return updated;
    }
}
