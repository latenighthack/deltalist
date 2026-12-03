using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList.Tests;

/// <summary>
/// The dltest_ functions of libdeltalist_demo (demo-native/include/deltalist_demo.h), imported under the logical name
/// "deltalist" like the dl_ ABI. Core's resolver only covers Core's assembly, so this class registers one for the test
/// assembly that loads the same configured library (the OS hands back the same image, hence the same Kotlin runtime).
/// Every call must be made on the UI thread.
/// </summary>
internal static unsafe partial class DemoTestNative
{
    private const string Lib = "deltalist";

    static DemoTestNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(DemoTestNative).Assembly, Resolve);
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return 0;
        var configured = NativeLibraryResolver.ConfiguredName
            ?? throw new DllNotFoundException("DeltaListNativeLibrary / DELTALIST_TEST_NATIVE_LIBRARY is not configured.");
        return NativeLibrary.Load(configured);
    }

    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dltest_ctl_release(nint ctl);

    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_flat_new(long* keys, long n, nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_flat_new_strings(byte** keys, long n, nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_flat_new_soft(long* keys, byte* loaded, long n, nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_soft_new(long count, nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_empty_row_new(nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_failing_new(byte* message, nint* list);

    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_insert(nint ctl, long index, long* keys, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_insert_strings(nint ctl, long index, byte** keys, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_remove(nint ctl, long index, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_move(nint ctl, long from, long to);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_move_range(nint ctl, long from, long count, long to);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_update(nint ctl, long index);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_set(nint ctl, long* keys, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_flat_reload(nint ctl, long* keys, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_fail(nint ctl);

    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dltest_soft_requests(nint ctl, long* indexes, long cap);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dltest_soft_clear_requests(nint ctl);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_soft_load(nint ctl, long index, long count);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dltest_soft_load_requested(nint ctl);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dltest_live_leases();
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dltest_ctl_live_leases(nint ctl);

    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_sectioned_new(nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint dltest_sectioned_failing_new(byte* message, nint* list);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sections_insert(nint ctl, long index, long sectionKey, long* itemKeys, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sections_insert_paged(nint ctl, long index, long sectionKey, long* itemKeys, long n, long loaded);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sections_remove(nint ctl, long index, long count);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sections_move(nint ctl, long from, long to);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_section_header_update(nint ctl, long section);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_section_items_insert(nint ctl, long section, long index, long* keys, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_section_items_remove(nint ctl, long section, long index, long n);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_section_items_move(nint ctl, long section, long from, long count, long to);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_section_items_update(nint ctl, long section, long index);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sectioned_reload(nint ctl);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sectioned_fail(nint ctl);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial int dltest_sectioned_load(nint ctl, long section, long count);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dltest_sectioned_load_requested(nint ctl, long count);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial long dltest_sectioned_requests(nint ctl, long* sections, long* indexes, long cap);
    [LibraryImport(Lib)] [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void dltest_sectioned_clear_requests(nint ctl);

    // ---- Managed conveniences (UI thread only) ---------------------------------------------------------------

    internal static int Check(int rc, string what)
    {
        if (rc != 0) throw new InvalidOperationException($"{what} returned {rc}");
        return rc;
    }

    internal static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    internal static (nint Ctl, nint List) FlatNew(params long[] keys)
    {
        nint list = 0;
        fixed (long* k = keys) { var c = dltest_flat_new(k, keys.Length, &list); return Made(c, list, "dltest_flat_new"); }
    }

    internal static (nint Ctl, nint List) FlatNewStrings(params string[] keys)
    {
        nint list = 0;
        var bufs = keys.Select(Utf8).ToArray();
        var handles = bufs.Select(b => GCHandle.Alloc(b, GCHandleType.Pinned)).ToArray();
        try
        {
            var ptrs = handles.Select(h => (nint)h.AddrOfPinnedObject()).ToArray();
            fixed (nint* p = ptrs) { var c = dltest_flat_new_strings((byte**)p, keys.Length, &list); return Made(c, list, "dltest_flat_new_strings"); }
        }
        finally { foreach (var h in handles) h.Free(); }
    }

    internal static (nint Ctl, nint List) FlatNewSoft(long[] keys, bool[] loaded)
    {
        nint list = 0;
        var flags = loaded.Select(l => (byte)(l ? 1 : 0)).ToArray();
        fixed (long* k = keys) fixed (byte* f = flags) { var c = dltest_flat_new_soft(k, f, keys.Length, &list); return Made(c, list, "dltest_flat_new_soft"); }
    }

    internal static (nint Ctl, nint List) SoftNew(long count)
    {
        nint list = 0;
        var c = dltest_soft_new(count, &list);
        return Made(c, list, "dltest_soft_new");
    }

    internal static (nint Ctl, nint List) EmptyRowNew()
    {
        nint list = 0;
        var c = dltest_empty_row_new(&list);
        return Made(c, list, "dltest_empty_row_new");
    }

    internal static (nint Ctl, nint List) FailingNew(string message)
    {
        nint list = 0;
        var m = Utf8(message);
        fixed (byte* p = m) { var c = dltest_failing_new(p, &list); return Made(c, list, "dltest_failing_new"); }
    }

    internal static (nint Ctl, nint List) SectionedNew()
    {
        nint list = 0;
        var c = dltest_sectioned_new(&list);
        return Made(c, list, "dltest_sectioned_new");
    }

    internal static (nint Ctl, nint List) SectionedFailingNew(string message)
    {
        nint list = 0;
        var m = Utf8(message);
        fixed (byte* p = m) { var c = dltest_sectioned_failing_new(p, &list); return Made(c, list, "dltest_sectioned_failing_new"); }
    }

    private static (nint, nint) Made(nint ctl, nint list, string what)
    {
        if (ctl == 0 || list == 0) throw new InvalidOperationException($"{what} failed");
        return (ctl, list);
    }

    internal static void Insert(nint ctl, long index, params long[] keys)
    {
        fixed (long* k = keys) Check(dltest_flat_insert(ctl, index, k, keys.Length), "dltest_flat_insert");
    }

    internal static void InsertStrings(nint ctl, long index, params string[] keys)
    {
        var bufs = keys.Select(Utf8).ToArray();
        var handles = bufs.Select(b => GCHandle.Alloc(b, GCHandleType.Pinned)).ToArray();
        try
        {
            var ptrs = handles.Select(h => (nint)h.AddrOfPinnedObject()).ToArray();
            fixed (nint* p = ptrs) Check(dltest_flat_insert_strings(ctl, index, (byte**)p, keys.Length), "dltest_flat_insert_strings");
        }
        finally { foreach (var h in handles) h.Free(); }
    }

    internal static void Set(nint ctl, params long[] keys)
    {
        fixed (long* k = keys) Check(dltest_flat_set(ctl, k, keys.Length), "dltest_flat_set");
    }

    internal static void Reload(nint ctl, params long[] keys)
    {
        fixed (long* k = keys) Check(dltest_flat_reload(ctl, k, keys.Length), "dltest_flat_reload");
    }

    internal static long[] SoftRequests(nint ctl)
    {
        var n = dltest_soft_requests(ctl, null, 0);
        var buf = new long[n];
        if (n > 0) fixed (long* p = buf) dltest_soft_requests(ctl, p, n);
        return buf;
    }

    internal static (long Section, long Index)[] SectionedRequests(nint ctl)
    {
        var n = dltest_sectioned_requests(ctl, null, null, 0);
        var s = new long[n];
        var i = new long[n];
        if (n > 0) fixed (long* ps = s) fixed (long* pi = i) dltest_sectioned_requests(ctl, ps, pi, n);
        return s.Zip(i).ToArray();
    }

    internal static void SectionsInsert(nint ctl, long index, long sectionKey, params long[] items)
    {
        fixed (long* k = items) Check(dltest_sections_insert(ctl, index, sectionKey, k, items.Length), "dltest_sections_insert");
    }

    internal static void SectionsInsertPaged(nint ctl, long index, long sectionKey, long[] items, long loaded)
    {
        fixed (long* k = items) Check(dltest_sections_insert_paged(ctl, index, sectionKey, k, items.Length, loaded), "dltest_sections_insert_paged");
    }

    internal static void SectionItemsInsert(nint ctl, long section, long index, params long[] items)
    {
        fixed (long* k = items) Check(dltest_section_items_insert(ctl, section, index, k, items.Length), "dltest_section_items_insert");
    }
}
