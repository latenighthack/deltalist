using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>The delta callbacks of dl_sectioned_callbacks, in running coordinates. All calls arrive on the UI thread.</summary>
internal interface ISectionedViewSink
{
    void Begin();
    void Reload();
    void SectionsInserted(long index, long count);
    void SectionsRemoved(long index, long count);
    void SectionMoved(long from, long to);
    void SectionUpdated(long index);
    void Items(long section, DlItemsOp op, long a, long b);
    void End();
    void Failed(DeltaListException error);
}

/// <summary>One collection of a sectioned source (a dl_sview*). The seam SectionedDeltaCollection is tested through.</summary>
internal interface ISectionedView : IDisposable
{
    long SectionCount { get; }
    /// <summary>The section key (long); null when out of range.</summary>
    object? SectionKey(long section);
    int HeaderKind(long section);
    /// <summary>The length of the section's contiguous loaded prefix.</summary>
    long ItemCount(long section);
    int ItemKind(long section, long index);
    object? ItemKey(long section, long index);
    ILease? AcquireHeader(long section);
    ILease? AcquireItem(long section, long index);
    void RequestItem(long section, long index);
}

/// <summary>The dl_sview* implementation of <see cref="ISectionedView"/>.</summary>
internal sealed unsafe class NativeSectionedView : ISectionedView
{
    private readonly ISectionedViewSink _sink;
    private readonly SectionedViewHandle _handle;
    private GCHandle _ctx;
    private bool _disposed;

    public NativeSectionedView(NativeSectionedList source, ISectionedViewSink sink)
    {
        ArgumentNullException.ThrowIfNull(source);
        _sink = sink;
        _ctx = GCHandle.Alloc(this, GCHandleType.Weak); // weak: native code must not keep the collection alive
        var callbacks = new DlSectionedCallbacks
        {
            Begin = &OnBegin,
            Reload = &OnReload,
            SectionsInserted = &OnSectionsInserted,
            SectionsRemoved = &OnSectionsRemoved,
            SectionMoved = &OnSectionMoved,
            SectionUpdated = &OnSectionUpdated,
            Items = &OnItems,
            End = &OnEnd,
            Failed = &OnFailed,
        };
        nint view;
        try
        {
            view = Native.dl_sectioned_collect(source.Handle.DangerousGetHandle(), &callbacks, GCHandle.ToIntPtr(_ctx)); // the ABI copies the struct
        }
        catch
        {
            _ctx.Free();
            throw;
        }
        if (view == 0)
        {
            _ctx.Free();
            throw new DeltaListException(DeltaListErrorCode.InvalidArgument, "dl_sectioned_collect returned NULL.");
        }
        _handle = new SectionedViewHandle(view, _ctx); // frees the ctx after the view is released
    }

    private nint View => _handle.DangerousGetHandle();

    public long SectionCount => Native.dl_sview_section_count(View);
    public object? SectionKey(long section) => DlValues.SectionKey(View, section);
    public int HeaderKind(long section) => Native.dl_sview_header_kind(View, section);
    public long ItemCount(long section) => Native.dl_sview_item_count(View, section);
    public int ItemKind(long section, long index) => Native.dl_sview_item_kind(View, section, index);
    public object? ItemKey(long section, long index) => DlValues.ItemKey(View, section, index);

    public ILease? AcquireHeader(long section)
    {
        var lease = Native.dl_sview_acquire_header(View, section);
        return lease == 0 ? null : new NativeLease(new LeaseHandle(lease));
    }

    public ILease? AcquireItem(long section, long index)
    {
        var lease = Native.dl_sview_acquire_item(View, section, index);
        return lease == 0 ? null : new NativeLease(new LeaseHandle(lease));
    }

    public void RequestItem(long section, long index) => Native.dl_sview_request_item(View, section, index);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose(); // callbacks stop before this returns; the handle frees the ctx after dl_*view_release
    }

    private static NativeSectionedView? From(nint ctx) => ctx == 0 ? null : GCHandle.FromIntPtr(ctx).Target as NativeSectionedView;

    private static void Guard(nint ctx, Action<ISectionedViewSink> call)
    {
        try
        {
            var self = From(ctx);
            if (self == null || self._disposed) return;
            call(self._sink);
        }
        catch (Exception e)
        {
            DeltaCollection.ReportUnhandled(e); // no exception may cross into native code
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnBegin(nint ctx) => Guard(ctx, s => s.Begin());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnReload(nint ctx) => Guard(ctx, s => s.Reload());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSectionsInserted(nint ctx, long index, long count) => Guard(ctx, s => s.SectionsInserted(index, count));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSectionsRemoved(nint ctx, long index, long count) => Guard(ctx, s => s.SectionsRemoved(index, count));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSectionMoved(nint ctx, long from, long to) => Guard(ctx, s => s.SectionMoved(from, to));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSectionUpdated(nint ctx, long index) => Guard(ctx, s => s.SectionUpdated(index));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnItems(nint ctx, long section, int op, long a, long b) => Guard(ctx, s => s.Items(section, (DlItemsOp)op, a, b));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnEnd(nint ctx) => Guard(ctx, s => s.End());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnFailed(nint ctx, nint error)
    {
        // The error is owned by the callee: always read and release it.
        DeltaListException e;
        try { e = DeltaListException.FromOwnedError(error); }
        catch (Exception ex) { DeltaCollection.ReportUnhandled(ex); return; }
        Guard(ctx, s => s.Failed(e));
    }
}
