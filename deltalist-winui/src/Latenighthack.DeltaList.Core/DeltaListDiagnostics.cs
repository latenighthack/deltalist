using System.Diagnostics;

namespace Latenighthack.DeltaList;

public static class DeltaListDiagnostics
{
    /// <summary>
    /// Raised (DEBUG builds only) on the finalizer thread when a native handle was finalized without being disposed.
    /// The argument is the handle type name.
    /// </summary>
    public static event Action<string>? LeakDetected;

    internal static void ReportLeak(string handleTypeName)
    {
        var handler = LeakDetected; // referenced in every configuration; only DEBUG reports
#if DEBUG
        Debug.WriteLine($"DeltaList: {handleTypeName} was finalized without Dispose(); releasing it on the UI thread.");
        try { handler?.Invoke(handleTypeName); }
        catch (Exception e) { Debug.WriteLine($"DeltaList: LeakDetected handler threw {e.GetType().Name}"); }
#endif
    }
}
