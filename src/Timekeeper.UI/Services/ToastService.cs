namespace Timekeeper.UI.Services;

public sealed record Toast(string Message, string? ActionText = null, Func<Task>? Action = null);

/// <summary>A short message shown above the content; it survives navigation.</summary>
public sealed class ToastService(TimeProvider time) : IDisposable
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(8);

    private ITimer? _timer;

    public Toast? Current { get; private set; }

    public event Action? Changed;

    public void Show(string message, string? actionText = null, Func<Task>? action = null)
    {
        Current = new Toast(message, actionText, action);
        _timer?.Dispose();
        var shown = Current;
        _timer = time.CreateTimer(_ => Dismiss(shown), null, Duration, Timeout.InfiniteTimeSpan);
        Changed?.Invoke();
    }

    public void Dismiss(Toast toast)
    {
        if (!ReferenceEquals(Current, toast))
        {
            return;
        }

        Current = null;
        Changed?.Invoke();
    }

    public void Dispose() => _timer?.Dispose();
}
