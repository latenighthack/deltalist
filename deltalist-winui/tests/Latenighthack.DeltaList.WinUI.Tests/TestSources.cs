using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace Latenighthack.DeltaList.WinUI.Tests;

/// <summary>A flat list under test: all rows loaded; the counter is the source's live item-lease count.</summary>
public interface IDeltaTestSource : IDisposable
{
    DeltaCollection Collection { get; }

    /// <summary>Item leases currently held (dltest_live_leases; process wide, so tests hold one source at a time per assertion).</summary>
    int LiveLeases { get; }

    /// <summary>Lets the queued native deltas reach the collection (they arrive on a later DispatcherQueue turn).</summary>
    Task SettleAsync();

    void Add(int index);
    void RemoveAt(int index);
    void Move(int from, int to);
    void Reset(int count);
}

/// <summary>A grouped list under test. Header leases are not counted by <see cref="LiveLeases"/>.</summary>
public interface IGroupedTestSource : IDisposable
{
    SectionedDeltaCollection Sections { get; }
    int LiveLeases { get; }
    Task SettleAsync();
    void InsertSection(int index, int items);
    void RemoveSection(int index);
    void AddItem(int section, int index);
    void RemoveItem(int section, int index);
    /// <summary>Removes every item of a section in one native call; the section itself stays. Settle first so Count is current.</summary>
    void RemoveAllItems(int section);
    void UpdateHeader(int section);
    void MoveSection(int from, int to);
}

/// <summary>The scripted lists of the shared Kotlin/Native library (demo-native, deltalist_demo.h).</summary>
internal static unsafe partial class TestNative
{
    // Resolved by the default probing: deltalist_demo.dll sits beside the test executable (see the csproj).
    internal const string Lib = "deltalist_demo";

    [LibraryImport(Lib, EntryPoint = "dltest_ctl_release")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial void CtlRelease(nint ctl);

    [LibraryImport(Lib, EntryPoint = "dltest_flat_range_new")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint FlatRangeNew(long n, out nint list);

    [LibraryImport(Lib, EntryPoint = "dltest_flat_insert")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int FlatInsert(nint ctl, long index, long* keys, long n);

    [LibraryImport(Lib, EntryPoint = "dltest_flat_remove")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int FlatRemove(nint ctl, long index, long n);

    [LibraryImport(Lib, EntryPoint = "dltest_flat_move")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int FlatMove(nint ctl, long from, long to);

    [LibraryImport(Lib, EntryPoint = "dltest_flat_move_range")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int FlatMoveRange(nint ctl, long from, long count, long to);

    [LibraryImport(Lib, EntryPoint = "dltest_flat_reload")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int FlatReload(nint ctl, long* keys, long n);

    [LibraryImport(Lib, EntryPoint = "dltest_sectioned_new")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial nint SectionedNew(out nint list);

    [LibraryImport(Lib, EntryPoint = "dltest_sections_insert")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int SectionsInsert(nint ctl, long index, long sectionKey, long* itemKeys, long n);

    [LibraryImport(Lib, EntryPoint = "dltest_sections_remove")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int SectionsRemove(nint ctl, long index, long count);

    [LibraryImport(Lib, EntryPoint = "dltest_sections_move")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int SectionsMove(nint ctl, long from, long to);

    [LibraryImport(Lib, EntryPoint = "dltest_section_header_update")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int SectionHeaderUpdate(nint ctl, long section);

    [LibraryImport(Lib, EntryPoint = "dltest_section_items_insert")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int SectionItemsInsert(nint ctl, long section, long index, long* keys, long n);

    [LibraryImport(Lib, EntryPoint = "dltest_section_items_remove")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial int SectionItemsRemove(nint ctl, long section, long index, long n);

    [LibraryImport(Lib, EntryPoint = "dltest_live_leases")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    internal static partial long LiveLeases();

    /// <summary>The dltest_ functions return 0 when applied and -1 for an invalid argument or controller.</summary>
    internal static void Ok(int result, string call)
    {
        if (result != 0) throw new InvalidOperationException($"{call} rejected its arguments (returned {result}).");
    }

    internal static long[] Keys(long first, int count)
    {
        var keys = new long[count];
        for (var i = 0; i < count; i++) keys[i] = first + i;
        return keys;
    }
}

/// <summary>Flat rows are plain markers; the collections' values are not what the tests look at.</summary>
internal sealed class TestCollection : ViewModelCollection<string>
{
    public TestCollection(NativeList source) : base(source, (_, _) => "row") { }
}

internal sealed class TestSections : SectionedDeltaCollection
{
    public TestSections(NativeSectionedList source) : base(source) { }

    protected override object? CreateValue(int kind, NativeItem item) => "row";

    protected override object? CreateHeaderValue(int kind, NativeItem item) => "header";
}

/// <summary>A scripted flat list of keys 0..count-1 (dltest_flat_range_new).</summary>
internal sealed unsafe class NativeFlatSource : IDeltaTestSource
{
    private readonly NativeList _list;
    private nint _ctl;
    private long _nextKey;

    public NativeFlatSource(int count)
    {
        _ctl = TestNative.FlatRangeNew(count, out var list);
        if (_ctl == 0 || list == 0) throw new InvalidOperationException("dltest_flat_range_new failed.");
        _nextKey = count;
        _list = NativeList.FromOwnedHandle(list);
        Collection = new TestCollection(_list);
    }

    public DeltaCollection Collection { get; }

    public int LiveLeases => (int)TestNative.LiveLeases();

    public Task SettleAsync() => Ui.PumpAsync();

    public void Add(int index)
    {
        var key = _nextKey++;
        TestNative.Ok(TestNative.FlatInsert(_ctl, index, &key, 1), nameof(TestNative.FlatInsert));
    }

    public void RemoveAt(int index) => TestNative.Ok(TestNative.FlatRemove(_ctl, index, 1), nameof(TestNative.FlatRemove));

    public void Move(int from, int to) => TestNative.Ok(TestNative.FlatMove(_ctl, from, to), nameof(TestNative.FlatMove));

    /// <summary>dltest_flat_reload: the collection receives reload(count).</summary>
    public void Reset(int count)
    {
        var keys = TestNative.Keys(0, count);
        fixed (long* p = keys) TestNative.Ok(TestNative.FlatReload(_ctl, p, count), nameof(TestNative.FlatReload));
        _nextKey = Math.Max(_nextKey, count);
    }

    public void Dispose()
    {
        if (_ctl == 0) return;
        Collection.Dispose(); // releases the leases and the view first
        _list.Dispose();
        TestNative.CtlRelease(_ctl);
        _ctl = 0;
    }
}

/// <summary>A scripted sectioned list (dltest_sectioned_new); section index and item index are positions.</summary>
internal sealed unsafe class NativeGroupedSource : IGroupedTestSource
{
    private readonly NativeSectionedList _list;
    private nint _ctl;
    private long _nextSectionKey;
    private long _nextItemKey;

    public NativeGroupedSource(int sections, int itemsPerSection)
    {
        _ctl = TestNative.SectionedNew(out var list);
        if (_ctl == 0 || list == 0) throw new InvalidOperationException("dltest_sectioned_new failed.");
        _list = NativeSectionedList.FromOwnedHandle(list);
        Sections = new TestSections(_list);
        for (var i = 0; i < sections; i++) InsertSection(i, itemsPerSection);
    }

    public SectionedDeltaCollection Sections { get; }

    /// <summary>Items only: dltest_live_leases does not count section headers.</summary>
    public int LiveLeases => (int)TestNative.LiveLeases();

    public Task SettleAsync() => Ui.PumpAsync();

    public void InsertSection(int index, int items)
    {
        var keys = TestNative.Keys(_nextItemKey, items);
        _nextItemKey += items;
        fixed (long* p = keys)
            TestNative.Ok(TestNative.SectionsInsert(_ctl, index, _nextSectionKey++, p, items), nameof(TestNative.SectionsInsert));
    }

    public void RemoveSection(int index) => TestNative.Ok(TestNative.SectionsRemove(_ctl, index, 1), nameof(TestNative.SectionsRemove));

    public void MoveSection(int from, int to) => TestNative.Ok(TestNative.SectionsMove(_ctl, from, to), nameof(TestNative.SectionsMove));

    public void UpdateHeader(int section) => TestNative.Ok(TestNative.SectionHeaderUpdate(_ctl, section), nameof(TestNative.SectionHeaderUpdate));

    public void AddItem(int section, int index)
    {
        var key = _nextItemKey++;
        TestNative.Ok(TestNative.SectionItemsInsert(_ctl, section, index, &key, 1), nameof(TestNative.SectionItemsInsert));
    }

    public void RemoveItem(int section, int index) =>
        TestNative.Ok(TestNative.SectionItemsRemove(_ctl, section, index, 1), nameof(TestNative.SectionItemsRemove));

    public void RemoveAllItems(int section)
    {
        var n = Sections[section].Count;
        if (n > 0) TestNative.Ok(TestNative.SectionItemsRemove(_ctl, section, 0, n), nameof(TestNative.SectionItemsRemove));
    }

    public void Dispose()
    {
        if (_ctl == 0) return;
        Sections.Dispose();
        _list.Dispose();
        TestNative.CtlRelease(_ctl);
        _ctl = 0;
    }
}

public static class TestSources
{
    /// <summary>The shared library's file name; the csproj copies it beside the test executable.</summary>
    public const string NativeLibrary = "deltalist_demo.dll";

    /// <summary>Called once on the UI thread when the test app launched: dl_runtime_init with this window's queue.</summary>
    public static void OnAppLaunched(DispatcherQueue queue)
    {
        if (!DeltaListRuntime.IsInitialized) DeltaListWinUI.Initialize(queue, NativeLibrary);
    }

    /// <summary>Creates a flat source of <c>count</c> rows (keys 0..count-1, kind 0). Call on the UI thread.</summary>
    public static IDeltaTestSource CreateFlat(int count) => new NativeFlatSource(count);

    /// <summary>Creates a grouped source of <c>sections</c> sections with <c>itemsPerSection</c> rows each. Call on the UI thread.</summary>
    public static IGroupedTestSource CreateGrouped(int sections, int itemsPerSection) => new NativeGroupedSource(sections, itemsPerSection);
}
