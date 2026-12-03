using System.Runtime.CompilerServices;
using Latenighthack.DeltaList.Interop;
using Xunit;

namespace Latenighthack.DeltaList.Tests;

/// <summary>A handle over the real base class whose native release is observable (no list source is needed).</summary>
public sealed class ProbeHandle : DeltaListHandle
{
    public static int Releases;
    public static int LastReleaseThread;
    public static nint LastReleased;

    public ProbeHandle(nint owned) : base(owned) { }

    protected override void ReleaseNative(nint native)
    {
        LastReleased = native;
        LastReleaseThread = Environment.CurrentManagedThreadId;
        Interlocked.Increment(ref Releases);
    }
}

[Collection(NativeCollection.Name)]
public sealed class HandleFinalizationTests(NativeFixture fixture)
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbandonHandle(nint value) => _ = new ProbeHandle(value);

    [Fact]
    public void DisposeReleasesInlineOnceAndRaisesNoLeak()
    {
        var leaks = new List<string>();
        void OnLeak(string t) { lock (leaks) leaks.Add(t); }
        DeltaListDiagnostics.LeakDetected += OnLeak;
        try
        {
            fixture.UiThread.Run(() =>
            {
                var before = Volatile.Read(ref ProbeHandle.Releases);
                var h = new ProbeHandle(0x1000);
                h.Dispose();
                h.Dispose();
                Assert.Equal(before + 1, Volatile.Read(ref ProbeHandle.Releases));
                Assert.Equal(Environment.CurrentManagedThreadId, ProbeHandle.LastReleaseThread);
                Assert.Equal((nint)0x1000, ProbeHandle.LastReleased);
            });
            Assert.DoesNotContain(leaks, t => t == nameof(ProbeHandle));
        }
        finally { DeltaListDiagnostics.LeakDetected -= OnLeak; }
    }

    [Fact]
    public void FinalizedHandlePostsItsReleaseToTheUiThread()
    {
        var leakThreads = new List<(string Type, int Thread)>();
        void OnLeak(string t) { lock (leakThreads) leakThreads.Add((t, Environment.CurrentManagedThreadId)); }
        DeltaListDiagnostics.LeakDetected += OnLeak;
        try
        {
            ProbeHandle.LastReleased = 0;
            var before = Volatile.Read(ref ProbeHandle.Releases);
            AbandonHandle(0x2000);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            var uiId = fixture.UiThread.Run(() =>
            {
                Assert.True(fixture.UiThread.PumpUntil(() => Volatile.Read(ref ProbeHandle.Releases) > before));
                return Environment.CurrentManagedThreadId;
            });

            Assert.Equal(uiId, ProbeHandle.LastReleaseThread); // released on the UI thread, never the finalizer's
            Assert.Equal((nint)0x2000, ProbeHandle.LastReleased);
#if DEBUG
            lock (leakThreads)
            {
                var leak = Assert.Single(leakThreads, l => l.Type == nameof(ProbeHandle));
                Assert.NotEqual(uiId, leak.Thread); // reported from the finalizer thread
            }
#endif
        }
        finally { DeltaListDiagnostics.LeakDetected -= OnLeak; }
    }
}
