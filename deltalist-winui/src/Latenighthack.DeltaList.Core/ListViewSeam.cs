using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>A held lease. Dispose releases it (once).</summary>
internal interface ILease : IDisposable
{
    /// <summary>The leased item; borrowed, valid until Dispose.</summary>
    NativeItem Item { get; }
}

/// <summary>The delta callbacks of dl_list_callbacks, in running coordinates. All calls arrive on the UI thread.</summary>
internal interface IListViewSink
{
    void Begin();
    void Reload(long count);
    void Insert(long index, long count);
    void Remove(long index, long count);
    void Move(long from, long to);
    void Update(long index, long count);
    void End();
    void Failed(DeltaListException error);
}

/// <summary>One collection of a source (a dl_view*). The seam DeltaCollection is tested through.</summary>
internal interface IListView : IDisposable
{
    long Count { get; }
    DlSlot Slot(long index);
    int Kind(long index);
    /// <summary>The stable key (long or string); null when the position is not loaded.</summary>
    object? Key(long index);
    /// <summary>Pins the item; null when not loaded.</summary>
    ILease? Acquire(long index);
    void Request(long index);
    void VisibleRange(long first, long last);
}

internal sealed class NativeLease : ILease
{
    private readonly LeaseHandle _handle;
    public NativeLease(LeaseHandle handle) { _handle = handle; }
    public NativeItem Item => _handle.Item;
    /// <summary>True while the native lease is held (not invalid, not closed). For tests.</summary>
    internal bool IsHeld => !_handle.IsInvalid && !_handle.IsClosed;
    public void Dispose() => _handle.Dispose();
}

/// <summary>The dl_view* implementation of <see cref="IListView"/>.</summary>
internal sealed unsafe class NativeListView : IListView
{
    private readonly IListViewSink _sink;
    private readonly ViewHandle _handle;
    private GCHandle _ctx;
    private bool _disposed;

    public NativeListView(NativeList source, IListViewSink sink)
    {
        ArgumentNullException.ThrowIfNull(source);
        _sink = sink;
        _ctx = GCHandle.Alloc(this, GCHandleType.Weak); // weak: native code must not keep the collection alive
        var callbacks = new DlListCallbacks
        {
            Begin = &OnBegin,
            Reload = &OnReload,
            Insert = &OnInsert,
            Remove = &OnRemove,
            Move = &OnMove,
            Update = &OnUpdate,
            End = &OnEnd,
            Failed = &OnFailed,
        };
        nint view;
        try
        {
            view = Native.dl_list_collect(source.Handle.DangerousGetHandle(), &callbacks, GCHandle.ToIntPtr(_ctx)); // the ABI copies the struct
        }
        catch
        {
            _ctx.Free();
            throw;
        }
        if (view == 0)
        {
            _ctx.Free();
            throw new DeltaListException(DeltaListErrorCode.InvalidArgument, "dl_list_collect returned NULL.");
        }
        _handle = new ViewHandle(view, _ctx); // frees the ctx after the view is released
    }

    private nint View => _handle.DangerousGetHandle();

    public long Count => Native.dl_view_count(View);
    public DlSlot Slot(long index) => (DlSlot)Native.dl_view_slot(View, index);
    public int Kind(long index) => Native.dl_view_kind(View, index);
    public object? Key(long index) => DlValues.ViewKey(View, index);

    public ILease? Acquire(long index)
    {
        var lease = Native.dl_view_acquire(View, index);
        return lease == 0 ? null : new NativeLease(new LeaseHandle(lease));
    }

    public void Request(long index) => Native.dl_view_request(View, index);
    public void VisibleRange(long first, long last) => Native.dl_view_visible_range(View, first, last);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose(); // callbacks stop before this returns; the handle frees the ctx after dl_*view_release
    }

    private static NativeListView? From(nint ctx) => ctx == 0 ? null : GCHandle.FromIntPtr(ctx).Target as NativeListView;

    private static void Guard(nint ctx, Action<IListViewSink> call)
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
    private static void OnReload(nint ctx, long count) => Guard(ctx, s => s.Reload(count));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnInsert(nint ctx, long index, long count) => Guard(ctx, s => s.Insert(index, count));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnRemove(nint ctx, long index, long count) => Guard(ctx, s => s.Remove(index, count));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnMove(nint ctx, long from, long to) => Guard(ctx, s => s.Move(from, to));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnUpdate(nint ctx, long index, long count) => Guard(ctx, s => s.Update(index, count));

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
