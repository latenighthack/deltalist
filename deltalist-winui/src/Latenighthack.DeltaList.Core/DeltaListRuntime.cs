using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

public static unsafe class DeltaListRuntime
{
    private static readonly object Gate = new();
    private static volatile Action<Action>? s_post;

    public static bool IsInitialized => s_post != null;

    /// <summary>The installed post delegate (any thread); null before Initialize.</summary>
    internal static Action<Action>? Post => s_post;

    /// <summary>
    /// Calls dl_runtime_init once per process. Call it on the UI thread, before any other deltalist call.
    /// <paramref name="post"/> queues an action onto the UI thread and may be called from any thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">Already initialized.</exception>
    public static void Initialize(Action<Action> post, string? nativeLibrary = null)
    {
        ArgumentNullException.ThrowIfNull(post);
        lock (Gate)
        {
            if (s_post != null)
                throw new InvalidOperationException("DeltaListRuntime is already initialized; dl_runtime_init runs once per process.");
            NativeLibraryResolver.SetOverride(nativeLibrary);
            s_post = post;
            try
            {
                Native.dl_runtime_init(&PostFromNative, 0);
            }
            catch
            {
                s_post = null;
                throw;
            }
        }
    }

    /// <summary>As <see cref="Initialize(Action{Action}, string?)"/>, for a dispatcher; verifies the caller is on its thread.</summary>
    public static void Initialize(IUiDispatcher dispatcher, string? nativeLibrary = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (!dispatcher.HasThreadAccess)
            throw new InvalidOperationException("DeltaListRuntime.Initialize must be called on the UI thread.");
        Initialize(dispatcher.Post, nativeLibrary);
    }

    /// <summary>The native post function pointer handed to dl_runtime_init (for tests).</summary>
    internal static delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<nint, void>, nint, void> PostPointer => &PostFromNative;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void PostFromNative(delegate* unmanaged[Cdecl]<nint, void> run, nint arg)
    {
        try
        {
            var post = s_post;
            if (post == null) return;
            nint fn = (nint)run;
            post(() => ((delegate* unmanaged[Cdecl]<nint, void>)fn)(arg));
        }
        catch (Exception e)
        {
            Debug.WriteLine($"DeltaList: post failed: {e.GetType().Name}: {e.Message}");
        }
    }
}
