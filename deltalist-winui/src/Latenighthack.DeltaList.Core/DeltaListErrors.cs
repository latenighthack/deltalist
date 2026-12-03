using System.Runtime.InteropServices;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>Mirrors dl_error_code.</summary>
public enum DeltaListErrorCode
{
    None = 0,
    Exception = 1,
    InvalidArgument = 2,
    Cancelled = 3,
    Unsupported = 4,
}

public sealed class DeltaListException : Exception
{
    public DeltaListErrorCode Code { get; }

    public DeltaListException(DeltaListErrorCode code, string message) : base(message)
    {
        Code = code;
    }

    /// <summary>Reads and releases an owned dl_error*. Must run on the UI thread.</summary>
    public static unsafe DeltaListException FromOwnedError(nint error)
    {
        using var handle = new ErrorHandle(error);
        if (error == 0) return new DeltaListException(DeltaListErrorCode.None, "");
        var code = (DeltaListErrorCode)Native.dl_error_kind(error);
        var p = Native.dl_error_message(error);
        var message = p == null ? "" : Marshal.PtrToStringUTF8((nint)p) ?? "";
        return new DeltaListException(code, message);
    }
}
