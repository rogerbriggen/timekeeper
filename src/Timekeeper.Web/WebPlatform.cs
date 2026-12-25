using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Timekeeper.UI.Platform;

// Interop errors are meant to reach the caller, which reports them to the user.
#pragma warning disable BL0016

namespace Timekeeper.Web;

public sealed class WebPlatform(IJSRuntime js, string appUrl) : IPlatform
{
    private IJSObjectReference? _module;

    public string AppUrl { get; } = appUrl;

    public event Action? Resumed;

    public event Action? UpdateAvailable;

    public bool IsUpdateAvailable { get; private set; }

    /// <summary>Must complete before the app is rendered.</summary>
    public async Task InitializeAsync()
    {
        _module = await js.InvokeAsync<IJSObjectReference>("import", "./js/platform.js");

        // The reference lives as long as the page.
        await _module.InvokeVoidAsync("watch", DotNetObjectReference.Create(this));
    }

    [JSInvokable]
    public void OnResumed() => Resumed?.Invoke();

    [JSInvokable]
    public void OnUpdateAvailable()
    {
        IsUpdateAvailable = true;
        UpdateAvailable?.Invoke();
    }

    public async Task<IReadOnlyList<string>> GetLanguagesAsync() =>
        (await Module.InvokeAsync<string>("languages")).Split(',', StringSplitOptions.RemoveEmptyEntries);

    public async Task SetDocumentLanguageAsync(string language) => await Module.InvokeVoidAsync("setLanguage", language);

    public async Task ApplyUpdateAsync() => await Module.InvokeVoidAsync("applyUpdate");

    public async Task<bool> SaveFileAsync(string fileName, string contentType, byte[] content) =>
        await Module.InvokeAsync<bool>("saveFile", fileName, contentType, content);

    public async Task CopyTextAsync(string text) => await Module.InvokeVoidAsync("copyText", text);

    public async Task ReloadAsync() => await Module.InvokeVoidAsync("reload");

    public async Task ShowModalAsync(ElementReference dialog) => await Module.InvokeVoidAsync("showModal", dialog);

    public async Task CloseModalAsync(ElementReference dialog) => await Module.InvokeVoidAsync("closeModal", dialog);

    private IJSObjectReference Module => _module ?? throw new InvalidOperationException("The platform is not initialized.");
}
