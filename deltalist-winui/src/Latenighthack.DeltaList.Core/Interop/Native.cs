using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Latenighthack.DeltaList.Interop;

/// <summary>
/// The raw deltalist.h ABI. Method names are the C names so a test can check every header function has an import.
/// Opaque pointers are nint; dl_slot is returned as int (see <see cref="DlSlot"/>). Every call is on the UI thread.
/// </summary>
internal static unsafe partial class Native
{
    internal const string LibraryName = "deltalist";

    static Native()
    {
        NativeLibraryResolver.Install(typeof(Native).Assembly);
    }

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_runtime_init(delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<nint, void>, nint, void> post, nint reserved);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_value_free(DlValue* value);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_handle_release(nint handle);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial byte* dl_error_message(nint error);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dl_error_kind(nint error);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_error_release(nint error);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dl_list_collect(nint list, DlListCallbacks* callbacks, nint ctx);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_view_release(nint view);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_list_release(nint list);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dl_view_count(nint view);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dl_view_slot(nint view, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dl_view_kind(nint view, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_view_key(nint view, long index, DlValue* @out);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dl_view_acquire(nint view, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dl_lease_item(nint lease);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_lease_release(nint lease);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_view_request(nint view, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_view_visible_range(nint view, long first, long last);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dl_sectioned_collect(nint list, DlSectionedCallbacks* callbacks, nint ctx);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_sview_release(nint sview);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_slist_release(nint slist);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dl_sview_section_count(nint sview);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_sview_section_key(nint sview, long section, DlValue* @out);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dl_sview_header_kind(nint sview, long section);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dl_sview_item_count(nint sview, long section);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dl_sview_item_slot(nint sview, long section, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dl_sview_item_kind(nint sview, long section, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_sview_item_key(nint sview, long section, long index, DlValue* @out);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dl_sview_acquire_header(nint sview, long section);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dl_sview_acquire_item(nint sview, long section, long index);

    [LibraryImport(LibraryName)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dl_sview_request_item(nint sview, long section, long index);
}
