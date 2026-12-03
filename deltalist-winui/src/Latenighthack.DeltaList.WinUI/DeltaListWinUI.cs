using Microsoft.UI.Dispatching;

namespace Latenighthack.DeltaList.WinUI;

/// <summary>An <see cref="IUiDispatcher"/> over a WinUI <see cref="DispatcherQueue"/>.</summary>
public sealed class DispatcherQueueUiDispatcher : IUiDispatcher
{
    private readonly DispatcherQueue _queue;

    public DispatcherQueueUiDispatcher(DispatcherQueue queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        _queue = queue;
    }

    public bool HasThreadAccess => _queue.HasThreadAccess;

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _queue.TryEnqueue(() => action());
    }
}

/// <summary>Entry point for WinUI apps.</summary>
public static class DeltaListWinUI
{
    /// <summary>
    /// Initializes the deltalist runtime with <paramref name="queue"/> as the UI thread. Call once, on the UI thread,
    /// before any other deltalist call (typically in App.OnLaunched).
    /// </summary>
    public static void Initialize(DispatcherQueue queue, string? nativeLibrary = null)
    {
        ArgumentNullException.ThrowIfNull(queue);
        DeltaListRuntime.Initialize(action => queue.TryEnqueue(() => action()), nativeLibrary);
    }
}
