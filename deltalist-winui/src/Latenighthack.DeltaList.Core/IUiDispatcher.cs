namespace Latenighthack.DeltaList;

/// <summary>The UI thread, as the runtime needs it. Implemented over DispatcherQueue by the WinUI assembly.</summary>
public interface IUiDispatcher
{
    /// <summary>Queues <paramref name="action"/> on the UI thread. May be called from any thread.</summary>
    void Post(Action action);

    /// <summary>True when the calling thread is the UI thread.</summary>
    bool HasThreadAccess { get; }
}
