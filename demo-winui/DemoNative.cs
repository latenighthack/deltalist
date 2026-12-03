using System.Reflection;
using System.Runtime.InteropServices;
using Latenighthack.DeltaList;

namespace DeltaList.Demo;

/// <summary>
/// Every call into the demo's Kotlin/Native library (demo-native, header deltalist_demo.h) lives here and nowhere else.
/// The names and signatures mirror demo-native/include/deltalist_demo.h (int64_t is long). Like every dl_ function,
/// each is called on the UI thread after DeltaListWinUI.Initialize. The demo uses ONE shared session: the flat and
/// empty-row lists show the same items. Lists come back as owned dl_list* / dl_slist*; wrap them with
/// NativeList.FromOwnedHandle / NativeSectionedList.FromOwnedHandle.
/// </summary>
internal static unsafe partial class DemoNative
{
    /// <summary>The logical name, mapped to the configured DeltaListNativeLibrary like Core's own imports.</summary>
    private const string Lib = "deltalist";

    // Row kinds (deltalist_demo.h): 0 for every row except the empty-state row (1).
    internal const int KindItem = 0;
    internal const int KindEmpty = 1;

    static DemoNative()
    {
        // Core's resolver is registered for Core's assembly only. The demo library is the same shared library, so
        // resolve this assembly's "deltalist" imports to the configured file, the same value Core resolves.
        NativeLibrary.SetDllImportResolver(typeof(DemoNative).Assembly, Resolve);
    }

    private static nint s_loaded;

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != Lib) return 0;
        if (s_loaded != 0) return s_loaded;
        var name = AppContext.GetData("Latenighthack.DeltaList.NativeLibrary") as string
            ?? throw new DllNotFoundException("DeltaListNativeLibrary is not configured (see DemoWinUI.csproj).");
        if (NativeLibrary.TryLoad(name, assembly, searchPath, out var h)) return s_loaded = h;
        if (!Path.IsPathRooted(name) && NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, name), out h)) return s_loaded = h;
        throw new DllNotFoundException($"Could not load the demo native library '{name}'.");
    }

    // ---- Session and lists ----------------------------------------------------------------------------------

    // Forgets the session; later calls start from fresh view models. Lists already handed out keep their old model.
    [LibraryImport(Lib, EntryPoint = "demo_reset")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void Reset();

    // ListViewModel.items: key = the item id (string), kind 0.
    [LibraryImport(Lib, EntryPoint = "demo_flat_list")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint FlatList();

    // itemsWithEmptyState: kind 0 items, or one kind 1 row (key "empty-row") after DemoFlatClear.
    [LibraryImport(Lib, EntryPoint = "demo_empty_row_list")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint EmptyRowList();

    // paginatedNumbers: 2000 soft slots loaded on request; key = the number (int64), kind 0.
    [LibraryImport(Lib, EntryPoint = "demo_paginated_list")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint PaginatedList();

    // SectionedListViewModel.sections (dl_slist*): header kind 0, item kind 0.
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_list")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint SectionedList();

    // ---- Actions -----------------------------------------------------------------------------------------------

    // Appends one item.
    [LibraryImport(Lib, EntryPoint = "demo_flat_add")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatAdd();

    // Removes the item at index (ignored when out of range).
    [LibraryImport(Lib, EntryPoint = "demo_flat_remove")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatRemove(long index);

    [LibraryImport(Lib, EntryPoint = "demo_flat_insert_before")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatInsertBefore(long index);

    [LibraryImport(Lib, EntryPoint = "demo_flat_insert_after")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatInsertAfter(long index);

    // Appends 5 items in one delta.
    [LibraryImport(Lib, EntryPoint = "demo_flat_batch_add")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatBatchAdd();

    // Removes every item (the empty-row list shows its empty row).
    [LibraryImport(Lib, EntryPoint = "demo_flat_clear")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatClear();

    // Adds/removes "hide multiples of divisor".
    [LibraryImport(Lib, EntryPoint = "demo_paginated_toggle_divisor")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void PaginatedToggleDivisor(long divisor);

    [LibraryImport(Lib, EntryPoint = "demo_sectioned_add_section")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedAddSection();

    [LibraryImport(Lib, EntryPoint = "demo_sectioned_remove_section")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedRemoveSection(long index);

    [LibraryImport(Lib, EntryPoint = "demo_sectioned_add_item")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedAddItem(long section);

    [LibraryImport(Lib, EntryPoint = "demo_sectioned_remove_item")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedRemoveItem(long section, long index);

    [LibraryImport(Lib, EntryPoint = "demo_sectioned_move_section")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedMoveSection(long from, long to);

    // Reloads with no sections.
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_clear")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedClear();

    // ---- Reading items ----------------------------------------------------------------------------------------

    // TODO(demo_item_title): deltalist_demo.h has no item readback yet (demo_item_title / demo_header_title are blocked
    // on a public deltalist-native API that reads a lease's dl_handle*). Until then a host can read keys and kinds only,
    // so rows display DeltaSlot.Key. When the exports land, import them here and return the title; this is the single
    // place the title code path hangs off (DemoModels.cs calls only this method, with the leased item).
    internal static string? TitleOf(NativeItem item) => null;
}
