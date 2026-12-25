using System.Text.Json;
using Timekeeper.Core.Model;
using Timekeeper.Core.Storage;
using Timekeeper.Core.Sync;

namespace Timekeeper.UI.Services;

public sealed class SettingsService(ISettingsStore store)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings? _current;

    /// <summary>Raised after a change in this tab, and when <see cref="ReloadAsync"/> finds one from another tab.</summary>
    public event Action? Changed;

    /// <summary>
    /// The language setting with which this tab has started. Its texts stay in this language until the app is loaded again,
    /// also if another tab changes the setting.
    /// </summary>
    public string? LanguageAtStart { get; private set; }

    /// <summary>The settings as this tab knows them. Another tab may have changed them since.</summary>
    public async Task<AppSettings> GetAsync() => _current ?? await ReloadAsync();

    /// <summary>Reads the settings from the store again, because all tabs share it.</summary>
    public async Task<AppSettings> ReloadAsync()
    {
        AppSettings loaded;
        bool changed;

        // Without the gate, a version read before a change could replace the changed one.
        await _gate.WaitAsync();
        try
        {
            loaded = await store.LoadAsync();
            if (_current is null)
            {
                LanguageAtStart = loaded.Language;
            }

            changed = _current is { } known && !IsSame(known, loaded);
            _current = loaded;
        }
        finally
        {
            _gate.Release();
        }

        if (changed)
        {
            Changed?.Invoke();
        }

        return loaded;
    }

    /// <summary>
    /// Changes the settings in one step for all tabs. If another tab saves at the same time, <paramref name="change"/> runs again on the
    /// newer settings, so only its last run counts.
    /// </summary>
    public async Task<AppSettings> UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated;

        // Without the gate, a reload which runs at the same time could bring back older settings.
        await _gate.WaitAsync();
        try
        {
            _current = updated = await store.UpdateAsync(change);
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke();
        return updated;
    }

    // The equality of the records compares the list of workdays only by reference.
    private static bool IsSame(AppSettings a, AppSettings b) => Json(a) == Json(b);

    private static string Json(AppSettings settings) => JsonSerializer.Serialize(settings, CoreJsonContext.Default.AppSettings);
}
