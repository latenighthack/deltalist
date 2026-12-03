using System.Text;

namespace Latenighthack.DeltaList.Interop;

internal static unsafe class DlValues
{
    /// <summary>
    /// Decodes without freeing: null, bool, long, double, string (UTF-8), byte[]; DL_HANDLE as a borrowed NativeItem.
    /// </summary>
    internal static object? Decode(in DlValue v)
    {
        switch (v.Kind)
        {
            case DlKind.Null: return null;
            case DlKind.Bool: return v.Bool != 0;
            case DlKind.Int: return v.Int;
            case DlKind.Double: return v.Double;
            case DlKind.String:
                return v.Len <= 0 || v.Ptr == 0 ? "" : Encoding.UTF8.GetString((byte*)v.Ptr, checked((int)v.Len));
            case DlKind.Bytes:
                return v.Len <= 0 || v.Ptr == 0 ? Array.Empty<byte>() : new ReadOnlySpan<byte>((void*)v.Ptr, checked((int)v.Len)).ToArray();
            case DlKind.Handle: return new NativeItem(v.Handle);
            default: throw new InvalidOperationException($"Unknown dl_kind {(int)v.Kind}.");
        }
    }

    /// <summary>
    /// Reads an owned dl_value written by the ABI into a managed object and always frees it. A DL_HANDLE becomes an
    /// owned <see cref="ItemHandle"/> (the value's ownership moves to it). UI thread only.
    /// </summary>
    internal static object? Consume(DlValue* v)
    {
        try
        {
            if (v->Kind == DlKind.Handle)
            {
                var owned = v->Handle;
                v->Kind = DlKind.Null;
                v->Handle = 0;
                return owned == 0 ? null : new ItemHandle(owned);
            }
            return Decode(*v);
        }
        finally
        {
            Native.dl_value_free(v);
        }
    }

    /// <summary>A stable nominal key: long (DL_INT), string (DL_STRING) or null.</summary>
    internal static object? ViewKey(nint view, long index)
    {
        DlValue v = default;
        Native.dl_view_key(view, index, &v);
        return Consume(&v);
    }

    internal static object? SectionKey(nint sview, long section)
    {
        DlValue v = default;
        Native.dl_sview_section_key(sview, section, &v);
        return Consume(&v);
    }

    internal static object? ItemKey(nint sview, long section, long index)
    {
        DlValue v = default;
        Native.dl_sview_item_key(sview, section, index, &v);
        return Consume(&v);
    }
}
