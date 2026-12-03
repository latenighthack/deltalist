using System.Runtime.InteropServices;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>
/// An owned native handle. Dispose() on the UI thread releases it inline. A finalized (undisposed) handle never
/// calls the ABI on the finalizer thread: it posts the release through the runtime's post delegate and, in DEBUG
/// builds, reports the leak through <see cref="DeltaListDiagnostics.LeakDetected"/>.
/// </summary>
public abstract class DeltaListHandle : SafeHandle
{
    private volatile bool _finalizing;

    protected DeltaListHandle(nint owned) : base(0, true)
    {
        SetHandle(owned);
    }

    public override bool IsInvalid => handle == 0;

    /// <summary>Calls the matching dl_*_release. Runs on the UI thread.</summary>
    protected abstract void ReleaseNative(nint native);

    protected override void Dispose(bool disposing)
    {
        if (!disposing) _finalizing = true;
        base.Dispose(disposing);
    }

    protected override bool ReleaseHandle()
    {
        var native = handle;
        if (!_finalizing)
        {
            ReleaseNative(native);
            return true;
        }

        DeltaListDiagnostics.ReportLeak(GetType().Name);
        var post = DeltaListRuntime.Post;
        if (post == null) return true; // the runtime never started; there is nothing to release into
        try { post(() => ReleaseNative(native)); }
        catch { /* the UI thread is gone */ }
        return true;
    }
}

public sealed class ListHandle : DeltaListHandle
{
    public ListHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_list_release(native);
}

public sealed class SectionedListHandle : DeltaListHandle
{
    public SectionedListHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_slist_release(native);
}

public sealed class ViewHandle : DeltaListHandle
{
    public ViewHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_view_release(native);
}

public sealed class SectionedViewHandle : DeltaListHandle
{
    public SectionedViewHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_sview_release(native);
}

public sealed class LeaseHandle : DeltaListHandle
{
    public LeaseHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_lease_release(native);

    /// <summary>The leased item; borrowed, valid while this lease is held.</summary>
    public NativeItem Item => new(Native.dl_lease_item(handle));
}

/// <summary>An owned dl_handle* (for example the item of a DL_HANDLE value).</summary>
public sealed class ItemHandle : DeltaListHandle
{
    public ItemHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_handle_release(native);
}

public sealed class ErrorHandle : DeltaListHandle
{
    public ErrorHandle(nint owned) : base(owned) { }
    protected override void ReleaseNative(nint native) => Native.dl_error_release(native);
}
