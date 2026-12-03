using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Latenighthack.DeltaList.Interop;
using Xunit;

namespace Latenighthack.DeltaList.Tests;

[Collection(NativeCollection.Name)]
public sealed class RuntimeTests(NativeFixture fixture)
{
    [Fact]
    public void RuntimeIsInitializedOnUiThread()
    {
        Assert.True(DeltaListRuntime.IsInitialized);
        Assert.NotNull(DeltaListRuntime.Post);
    }

    [Fact]
    public void LibraryNameComesFromRuntimeConfigOption()
    {
        var configured = AppContext.GetData(NativeLibraryResolver.ConfigKey) as string;
        Assert.False(string.IsNullOrEmpty(configured));
        Assert.Equal(configured, NativeLibraryResolver.ConfiguredName);
        Assert.True(File.Exists(configured), $"native library not found: {configured}");
    }

    [Fact]
    public void ImportsResolveThroughTheConfiguredName()
    {
        // Resolving and calling a real export proves the logical name "deltalist" mapped to the configured library.
        fixture.UiThread.Run(() => PostProbe.FreeNull());
        Assert.Empty(fixture.UiThread.UnhandledExceptions);
    }

    [Fact]
    public void SecondInitializeThrows()
    {
        Assert.Throws<InvalidOperationException>(() => DeltaListRuntime.Initialize(_ => { }));
        fixture.UiThread.Run(() =>
            Assert.Throws<InvalidOperationException>(() => DeltaListRuntime.Initialize(fixture.UiThread)));
        Assert.True(DeltaListRuntime.IsInitialized);
    }

    [Fact]
    public void ChoosePrefersOverrideThenConfiguredThenNull()
    {
        Assert.Equal("a", NativeLibraryResolver.Choose("a", "b"));
        Assert.Equal("b", NativeLibraryResolver.Choose(null, "b"));
        Assert.Equal("b", NativeLibraryResolver.Choose("  ", "b"));
        Assert.Null(NativeLibraryResolver.Choose(null, ""));
    }

    [Fact]
    public void UnconfiguredLibraryIsAClearError()
    {
        var e = Assert.Throws<DllNotFoundException>(() => NativeLibraryResolver.Require(null, null));
        Assert.Contains("DeltaListNativeLibrary", e.Message);
        Assert.Contains(NativeLibraryResolver.ConfigKey, e.Message);
    }

    [Fact]
    public async Task NativePostFromAnyThreadRunsOnTheUiThread()
    {
        PostProbe.RanOnThread = 0;
        var caller = await Task.Run(() =>
        {
            PostProbe.CallPostFromThisThread();
            return Environment.CurrentManagedThreadId;
        });
        var uiId = fixture.UiThread.Run(() =>
        {
            Assert.True(fixture.UiThread.PumpUntil(() => Volatile.Read(ref PostProbe.RanOnThread) != 0));
            return Environment.CurrentManagedThreadId;
        });
        Assert.Equal(uiId, PostProbe.RanOnThread);
        Assert.NotEqual(caller, PostProbe.RanOnThread);
        Assert.Equal(7, PostProbe.Arg);
    }

    [Fact]
    public async Task RunAsyncResumesOnTheUiThread()
    {
        var ok = await Ui.RunAsync(async () =>
        {
            await Task.Yield();
            return Ui.Thread.HasThreadAccess;
        });
        Assert.True(ok);
    }
}

internal static unsafe class PostProbe
{
    public static int RanOnThread;
    public static int Arg;

    public static void FreeNull() => Native.dl_value_free(null);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Run(nint arg)
    {
        Arg = (int)arg;
        Volatile.Write(ref RanOnThread, Environment.CurrentManagedThreadId);
    }

    public static void CallPostFromThisThread()
    {
        DeltaListRuntime.PostPointer(&Run, 7);
    }
}
