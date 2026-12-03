using System.Runtime.InteropServices;

namespace Latenighthack.DeltaList.Interop;

internal enum DlKind : int { Null = 0, Bool = 1, Int = 2, Double = 3, String = 4, Bytes = 5, Handle = 6 }

internal enum DlSlot : int { Loaded = 0, NotLoaded = 1 }

internal enum DlItemsOp : int { Insert = 0, Remove = 1, Move = 2, Update = 3 }

/// <summary>dl_value on a 64-bit target: kind at 0, the union at 8, bytes.len at 16; 24 bytes.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct DlValue
{
    [FieldOffset(0)] public DlKind Kind;
    [FieldOffset(8)] public byte Bool;
    [FieldOffset(8)] public long Int;
    [FieldOffset(8)] public double Double;
    [FieldOffset(8)] public nint Ptr;
    [FieldOffset(16)] public long Len;
    [FieldOffset(8)] public nint Handle;
}

internal unsafe struct DlListCallbacks
{
    public delegate* unmanaged[Cdecl]<nint, void> Begin;
    public delegate* unmanaged[Cdecl]<nint, long, void> Reload;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> Insert;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> Remove;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> Move;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> Update;
    public delegate* unmanaged[Cdecl]<nint, void> End;
    public delegate* unmanaged[Cdecl]<nint, nint, void> Failed;
}

internal unsafe struct DlSectionedCallbacks
{
    public delegate* unmanaged[Cdecl]<nint, void> Begin;
    public delegate* unmanaged[Cdecl]<nint, void> Reload;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> SectionsInserted;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> SectionsRemoved;
    public delegate* unmanaged[Cdecl]<nint, long, long, void> SectionMoved;
    public delegate* unmanaged[Cdecl]<nint, long, void> SectionUpdated;
    public delegate* unmanaged[Cdecl]<nint, long, int, long, long, void> Items;
    public delegate* unmanaged[Cdecl]<nint, void> End;
    public delegate* unmanaged[Cdecl]<nint, nint, void> Failed;
}
