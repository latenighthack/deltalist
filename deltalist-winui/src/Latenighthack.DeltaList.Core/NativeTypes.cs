namespace Latenighthack.DeltaList;

/// <summary>Owns a dl_list*.</summary>
public sealed class NativeList : IDisposable
{
    private NativeList(ListHandle handle) { Handle = handle; }

    /// <summary>Takes ownership of a dl_list* returned by an app export.</summary>
    public static NativeList FromOwnedHandle(nint owned)
    {
        if (owned == 0) throw new ArgumentException("A null dl_list*.", nameof(owned));
        return new NativeList(new ListHandle(owned));
    }

    public ListHandle Handle { get; }
    public bool IsDisposed => Handle.IsClosed;
    public void Dispose() => Handle.Dispose();
}

/// <summary>Owns a dl_slist*.</summary>
public sealed class NativeSectionedList : IDisposable
{
    private NativeSectionedList(SectionedListHandle handle) { Handle = handle; }

    /// <summary>Takes ownership of a dl_slist* returned by an app export.</summary>
    public static NativeSectionedList FromOwnedHandle(nint owned)
    {
        if (owned == 0) throw new ArgumentException("A null dl_slist*.", nameof(owned));
        return new NativeSectionedList(new SectionedListHandle(owned));
    }

    public SectionedListHandle Handle { get; }
    public bool IsDisposed => Handle.IsClosed;
    public void Dispose() => Handle.Dispose();
}

/// <summary>A borrowed dl_handle*, valid only while the lease it came from is held.</summary>
public readonly struct NativeItem
{
    public NativeItem(nint handle) { Handle = handle; }
    public nint Handle { get; }
    public bool IsNull => Handle == 0;
}
