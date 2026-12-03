using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace DeltaList.Demo;

/// <summary>
/// Every call into the demo's Kotlin/Native library (demo-native, header deltalist_demo.h) lives here and nowhere else.
/// All export names and signatures below are assumptions: each is marked TODO(demo-native) until demo-native lands.
/// Like every dl_ function, each is called on the UI thread after DeltaListWinUI.Initialize.
/// Lists come back as owned dl_list* / dl_slist*; wrap them with NativeList.FromOwnedHandle /
/// NativeSectionedList.FromOwnedHandle. Models are owned opaque pointers released with their *_release.
/// </summary>
internal static unsafe partial class DemoNative
{
    /// <summary>The logical name, mapped to the configured DeltaListNativeLibrary like Core's own imports.</summary>
    private const string Lib = "deltalist";

    // Row kinds the demo-native exports assign with forDesktop(kind = ...). TODO(demo-native): confirm.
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

    // ---- Flat / empty-row lists (ListViewModel) -------------------------------------------------------------

    // TODO(demo-native): confirm export name. Creates a ListViewModel; returns an owned model pointer.
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_create")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint FlatModelCreate();

    // TODO(demo-native): confirm export name. Releases the model.
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_release")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelRelease(nint model);

    // TODO(demo-native): confirm export name. Owned dl_list* of the model's items (kind KindItem), key = item id.
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_items")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint FlatModelItems(nint model);

    // TODO(demo-native): confirm export name. Owned dl_list* of itemsWithEmptyState: KindItem rows, or one KindEmpty
    // row (EmptyStateRow) while the model has no items.
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_items_with_empty_state")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint FlatModelItemsWithEmptyState(nint model);

    // TODO(demo-native): confirm export name. ListViewModel.addItem().
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_add")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelAdd(nint model);

    // TODO(demo-native): confirm export name. ListViewModel.batchAdd() (five items in one delta).
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_batch_add")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelBatchAdd(nint model);

    // TODO(demo-native): confirm export name. ListViewModel.removeItem(index).
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_remove")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelRemove(nint model, int index);

    // TODO(demo-native): confirm export name. Moves the item at from to to (one delta).
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_move")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelMove(nint model, int from, int to);

    // TODO(demo-native): confirm export name. Shuffles the items (moves).
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_shuffle")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelShuffle(nint model);

    // TODO(demo-native): confirm export name. ListViewModel.clear().
    [LibraryImport(Lib, EntryPoint = "demo_flat_model_clear")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void FlatModelClear(nint model);

    // ---- Paginated list (PaginatedListViewModel) ------------------------------------------------------------

    // TODO(demo-native): confirm export name. Creates a PaginatedListViewModel; returns an owned model pointer.
    [LibraryImport(Lib, EntryPoint = "demo_paginated_model_create")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint PaginatedModelCreate();

    // TODO(demo-native): confirm export name.
    [LibraryImport(Lib, EntryPoint = "demo_paginated_model_release")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void PaginatedModelRelease(nint model);

    // TODO(demo-native): confirm export name. Owned dl_list* of paginatedNumbers (2000 estimated, unloaded slots
    // until requested), kind KindItem.
    [LibraryImport(Lib, EntryPoint = "demo_paginated_model_numbers")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint PaginatedModelNumbers(nint model);

    // TODO(demo-native): confirm export name. Reads the Int of a paginated row's item handle.
    [LibraryImport(Lib, EntryPoint = "demo_number_value")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial long NumberValue(nint item);

    // ---- Sectioned list (SectionedListViewModel) ------------------------------------------------------------

    // TODO(demo-native): confirm export name. Creates a SectionedListViewModel; returns an owned model pointer.
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_create")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint SectionedModelCreate();

    // TODO(demo-native): confirm export name.
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_release")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedModelRelease(nint model);

    // TODO(demo-native): confirm export name. Owned dl_slist* of sections: header kind KindItem (SectionHeader),
    // item kind KindItem (Item).
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_sections")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint SectionedModelSections(nint model);

    // TODO(demo-native): confirm export name. SectionedListViewModel.addSection().
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_add_section")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedModelAddSection(nint model);

    // TODO(demo-native): confirm export name. SectionedListViewModel.removeSection(index).
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_remove_section")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedModelRemoveSection(nint model, int index);

    // TODO(demo-native): confirm export name. SectionedListViewModel.addItemToSection(sectionIndex).
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_add_item")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedModelAddItem(nint model, int section);

    // TODO(demo-native): confirm export name. SectionedListViewModel.moveSection(from, to).
    [LibraryImport(Lib, EntryPoint = "demo_sectioned_model_move_section")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void SectionedModelMoveSection(nint model, int from, int to);

    // ---- Reading items (dl_handle*, borrowed from a lease) -------------------------------------------------

    // TODO(demo-native): confirm export name. Copies the UTF-8 title of an Item handle into buf (capacity cap bytes,
    // no terminator) and returns the full byte length; callers retry with a larger buffer when it exceeds cap.
    [LibraryImport(Lib, EntryPoint = "demo_item_title")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static partial int ItemTitleRaw(nint item, byte* buf, int cap);

    // TODO(demo-native): confirm export name. Same contract as demo_item_title, for a SectionHeader handle.
    [LibraryImport(Lib, EntryPoint = "demo_header_title")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static partial int HeaderTitleRaw(nint header, byte* buf, int cap);

    // TODO(demo-native): confirm export name. SectionHeader.color as 0xAARRGGBB.
    [LibraryImport(Lib, EntryPoint = "demo_header_color")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial long HeaderColor(nint header);

    internal static string ItemTitle(nint item) => ReadString(item, &ItemTitleRaw);

    internal static string HeaderTitle(nint header) => ReadString(header, &HeaderTitleRaw);

    private static string ReadString(nint handle, delegate*<nint, byte*, int, int> read)
    {
        var cap = 128;
        while (true)
        {
            var buf = new byte[cap];
            int length;
            fixed (byte* p = buf) length = read(handle, p, cap);
            if (length <= cap) return Encoding.UTF8.GetString(buf, 0, Math.Max(length, 0));
            cap = length;
        }
    }
}
