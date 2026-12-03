using System.Text;
using Latenighthack.DeltaList.Interop;
using Xunit;

namespace Latenighthack.DeltaList.Tests;

[Collection(NativeCollection.Name)]
public sealed unsafe class AbiTests
{
    [Fact]
    public void StructSizesMatchTheHeader()
    {
        Assert.Equal(8, IntPtr.Size);
        Assert.Equal(24, sizeof(DlValue));
        Assert.Equal(8 * sizeof(nint), sizeof(DlListCallbacks));
        Assert.Equal(9 * sizeof(nint), sizeof(DlSectionedCallbacks));
    }

    [Fact]
    public void DlValueFieldOffsets()
    {
        DlValue v = default;
        var b = (byte*)&v;
        Assert.Equal(0, (int)((byte*)&v.Kind - b));
        Assert.Equal(8, (int)((byte*)&v.Int - b));
        Assert.Equal(8, (int)((byte*)&v.Ptr - b));
        Assert.Equal(16, (int)((byte*)&v.Len - b));
        v.Kind = DlKind.Int;
        v.Int = 0x1122334455667788;
        Assert.Equal(0x88, b[8]);
    }

    [Fact]
    public void ErrorCodesMirrorTheHeader()
    {
        var header = HeaderText.Read();
        var parsed = HeaderText.EnumValues(header, "DL_ERROR_");
        Assert.Equal(5, parsed.Count);
        foreach (var (name, value) in parsed)
            Assert.Equal(value, (int)Enum.Parse<DeltaListErrorCode>(HeaderText.Pascal(name)));
        foreach (var (name, value) in HeaderText.EnumValues(header, "DL_ITEMS_"))
            Assert.Equal(value, (int)Enum.Parse<DlItemsOp>(HeaderText.Pascal(name)));
        Assert.Equal(0, (int)DlSlot.Loaded);
        Assert.Equal(1, (int)DlSlot.NotLoaded);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6 }, Enum.GetValues<DlKind>().Select(k => (int)k).ToArray());
    }

    [Fact]
    public void EveryHeaderFunctionHasAnImport()
    {
        var names = HeaderText.FunctionNames(HeaderText.Read());
        Assert.True(names.Count >= 30, $"parsed only {names.Count} functions");
        var imports = typeof(Native).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic |
                                                System.Reflection.BindingFlags.Public).Select(m => m.Name).ToHashSet();
        var missing = names.Where(n => !imports.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "missing imports: " + string.Join(", ", missing));
    }

    [Fact]
    public void DecodeReadsEveryKind()
    {
        Assert.Null(DlValues.Decode(default));
        Assert.Equal(true, DlValues.Decode(new DlValue { Kind = DlKind.Bool, Bool = 1 }));
        Assert.Equal(-5L, DlValues.Decode(new DlValue { Kind = DlKind.Int, Int = -5 }));
        Assert.Equal(1.5, DlValues.Decode(new DlValue { Kind = DlKind.Double, Double = 1.5 }));
        Assert.Equal(new NativeItem(42).Handle, ((NativeItem)DlValues.Decode(new DlValue { Kind = DlKind.Handle, Handle = 42 })!).Handle);

        var text = Encoding.UTF8.GetBytes("héllo☃ tail"); // not NUL terminated; read only 6 chars worth
        fixed (byte* p = text)
        {
            var len = Encoding.UTF8.GetByteCount("héllo☃");
            Assert.Equal("héllo☃", DlValues.Decode(new DlValue { Kind = DlKind.String, Ptr = (nint)p, Len = len }));
            Assert.Equal(text.Take(3).ToArray(), (byte[])DlValues.Decode(new DlValue { Kind = DlKind.Bytes, Ptr = (nint)p, Len = 3 })!);
        }
        Assert.Equal("", DlValues.Decode(new DlValue { Kind = DlKind.String }));
    }

    [Fact]
    public void ValueFreeAndReleasesOfNullAreNoOps()
    {
        Ui.Run(() =>
        {
            Native.dl_value_free(null);
            DlValue v = default;
            Native.dl_value_free(&v);
            Assert.Equal(DlKind.Null, v.Kind);
            Assert.Null(DlValues.Consume(&v));

            DlValue n = new() { Kind = DlKind.Int, Int = 9 };
            Assert.Equal(9L, DlValues.Consume(&n));
            Assert.Equal(DlKind.Null, n.Kind);

            Native.dl_handle_release(0);
            Native.dl_error_release(0);
            Native.dl_list_release(0);
            Native.dl_slist_release(0);
            Native.dl_view_release(0);
            Native.dl_sview_release(0);
            Native.dl_lease_release(0);
        });
    }

    [Fact]
    public void ReadsOfAMissingViewYieldNull()
    {
        Ui.Run(() =>
        {
            Assert.Null(DlValues.ViewKey(0, 0));
            Assert.Null(DlValues.SectionKey(0, 0));
            Assert.Null(DlValues.ItemKey(0, 0, 0));
        });
    }

    [Fact]
    public void NullHandlesOfEveryTypeDisposeSafelyTwice()
    {
        Ui.Run(() =>
        {
            DeltaListHandle[] handles =
            {
                new ListHandle(0), new SectionedListHandle(0), new ViewHandle(0), new SectionedViewHandle(0),
                new LeaseHandle(0), new ItemHandle(0), new ErrorHandle(0),
            };
            foreach (var h in handles)
            {
                Assert.True(h.IsInvalid);
                h.Dispose();
                h.Dispose();
            }
            Assert.Equal(DeltaListErrorCode.None, DeltaListException.FromOwnedError(0).Code);
        });
    }

    [Fact]
    public void WrappersRejectNullAndDisposeCleanly()
    {
        Assert.Throws<ArgumentException>(() => NativeList.FromOwnedHandle(0));
        Assert.Throws<ArgumentException>(() => NativeSectionedList.FromOwnedHandle(0));
        Assert.True(new NativeItem(0).IsNull);
    }
}
