using System.Runtime.CompilerServices;
using Latenighthack.DeltaList.Interop;
using Xunit;
using static Latenighthack.DeltaList.Tests.DemoTestNative;

namespace Latenighthack.DeltaList.Tests;

/// <summary>
/// Undisposed native handles over a real list: the finalizer thread never calls the ABI. It posts the release, which
/// runs on the UI thread (a release from any other thread aborts the debug Kotlin binary, so a wrong-thread release
/// would take the test process down), and in Debug builds it reports the leak.
/// The native callback ctx is a weak GCHandle, so an undisposed (dropped) DeltaCollection / SectionedDeltaCollection is
/// collected; its ViewHandle and the leases of its realized slots then finalize like any other handle.
/// </summary>
[Collection(NativeCollection.Name)]
public sealed class NativeFinalizationTests(NativeFixture fixture)
{
    private sealed class NullSink : IListViewSink
    {
        public void Begin() { }
        public void Reload(long count) { }
        public void Insert(long index, long count) { }
        public void Remove(long index, long count) { }
        public void Move(long from, long to) { }
        public void Update(long index, long count) { }
        public void End() { }
        public void Failed(DeltaListException error) { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly nint Ctl;
        public readonly NativeList Source;
        public readonly NativeListView View;

        public Rig()
        {
            var (ctl, list) = FlatNew(1, 2, 3);
            Ctl = ctl;
            Source = NativeList.FromOwnedHandle(list);
            View = new NativeListView(Source, new NullSink());
            Assert.True(Ui.PumpUntil(() => View.Count == 3 || View.Slot(0) == DlSlot.Loaded, TimeSpan.FromSeconds(10)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void AbandonLease() => _ = View.Acquire(1);

        public void Dispose()
        {
            View.Dispose();
            Source.Dispose();
            dltest_ctl_release(Ctl);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbandonList(nint list) => _ = NativeList.FromOwnedHandle(list);

    private static void CollectOffTheUiThread()
    {
        Assert.False(Ui.Thread.HasThreadAccess);
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }


    [Fact]
    public void AFinalizedLeaseReleasesOnTheUiThreadAndReportsTheLeak()
    {
        var leaks = new List<(string Type, int Thread)>();
        void OnLeak(string t) { lock (leaks) leaks.Add((t, Environment.CurrentManagedThreadId)); }
        DeltaListDiagnostics.LeakDetected += OnLeak;
        try
        {
            var (rig, baseline, uiThread) = fixture.UiThread.Run(() =>
            {
                Ui.Thread.Drain();
                var before = NativeTest.Live;
                var r = new Rig();
                return (r, before, Environment.CurrentManagedThreadId);
            });
            fixture.UiThread.Run(() =>
            {
                rig.AbandonLease();
                Assert.Equal(baseline + 1, NativeTest.Live); // the lease is held natively
            });

            CollectOffTheUiThread(); // the finalizer runs here, off the UI thread

            fixture.UiThread.Run(() =>
            {
                Assert.True(Ui.PumpUntil(() => NativeTest.Live == baseline, TimeSpan.FromSeconds(10)),
                    $"the lease was not released (live {NativeTest.Live - baseline} above baseline)");
                rig.Dispose();
                Assert.Equal(baseline, NativeTest.Live);
            });
#if DEBUG
            lock (leaks)
            {
                var leak = Assert.Single(leaks, l => l.Type == nameof(LeaseHandle));
                Assert.NotEqual(uiThread, leak.Thread); // reported from the finalizer thread, never the UI thread
            }
#else
            Assert.NotEqual(0, uiThread);
            Assert.Empty(leaks); // leak reports are Debug-only
#endif
        }
        finally { DeltaListDiagnostics.LeakDetected -= OnLeak; }
    }

    [Fact]
    public void AFinalizedListHandlePostsItsReleaseAndTheProcessSurvives()
    {
        var leaks = new List<string>();
        void OnLeak(string t) { lock (leaks) leaks.Add(t); }
        DeltaListDiagnostics.LeakDetected += OnLeak;
        try
        {
            var (ctl, baseline, executedBefore) = fixture.UiThread.Run(() =>
            {
                Ui.Thread.Drain();
                var (c, l) = FlatNew(1, 2, 3);
                AbandonList(l);
                return (c, NativeTest.Live, Ui.Thread.ExecutedCount);
            });

            CollectOffTheUiThread();

            fixture.UiThread.Run(() =>
            {
                // The release is a post: it runs on the UI thread (the idle UI loop may already have run it).
                Assert.True(Ui.PumpUntil(() => Ui.Thread.ExecutedCount > executedBefore, TimeSpan.FromSeconds(10)), "no release was posted");
                Ui.Thread.Settle();
                dltest_ctl_release(ctl);
                Assert.Equal(baseline, NativeTest.Live);
            });
#if DEBUG
            lock (leaks) Assert.Contains(nameof(ListHandle), leaks);
#else
            Assert.Empty(leaks);
#endif
        }
        finally { DeltaListDiagnostics.LeakDetected -= OnLeak; }
    }

    [Fact]
    public void DisposedCollectionsAndHandlesRaiseNoLeak()
    {
        var leaks = new List<string>();
        void OnLeak(string t) { lock (leaks) leaks.Add(t); }
        DeltaListDiagnostics.LeakDetected += OnLeak;
        try
        {
            fixture.UiThread.Run(() =>
            {
                Ui.Thread.Drain();
                using (var h = FlatHarness.Ints(MoveMode.Move, 1, 2, 3))
                {
                    h.Realize(0); h.Realize(2);
                }
                using (var s = SectionedHarness.New(MoveMode.Move))
                {
                    s.InsertSection(0, 100, 1, 2);
                    s.Realize(0, 1);
                }
            });
            CollectOffTheUiThread();
            fixture.UiThread.Run(() => Ui.Thread.Settle());
            lock (leaks)
            {
                Assert.DoesNotContain(nameof(LeaseHandle), leaks);
                Assert.DoesNotContain(nameof(ViewHandle), leaks);
                Assert.DoesNotContain(nameof(ListHandle), leaks);
                Assert.DoesNotContain(nameof(SectionedViewHandle), leaks);
                Assert.DoesNotContain(nameof(SectionedListHandle), leaks);
            }
        }
        finally { DeltaListDiagnostics.LeakDetected -= OnLeak; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbandonCollection(nint list, nint ctl)
    {
        var source = NativeList.FromOwnedHandle(list);
        var c = new DeltaCollection(source);
        NativeTest.Wait(() => c.Count == 3, "the initial reload");
        c.Realize(c[0]);
        c.Realize(c[2]);
        Keep.Add(source); // the list handle is not what this test drops
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbandonSectionedCollection(nint list, nint ctl)
    {
        var source = NativeSectionedList.FromOwnedHandle(list);
        var c = new SectionedDeltaCollection(source);
        NativeTest.Wait(() => true, "");
        SectionsInsert(ctl, 0, 100, 1, 2);
        SectionsInsert(ctl, 1, 200, 3);
        NativeTest.Wait(() => c.Count == 2, "the sections");
        c[0].Realize(c[0][0]);
        c[0].Realize(c[0][1]);
        c[1].Realize(c[1][0]);
        KeepSectioned.Add(source);
    }

    private static readonly List<NativeList> Keep = new();
    private static readonly List<NativeSectionedList> KeepSectioned = new();

    private void DroppedCollection(bool sectioned)
    {
        var leaks = new List<(string Type, int Thread)>();
        void OnLeak(string t) { lock (leaks) leaks.Add((t, Environment.CurrentManagedThreadId)); }
        var unhandled = new List<Exception>();
        void OnUnhandled(Exception e) { lock (unhandled) unhandled.Add(e); }
        DeltaListDiagnostics.LeakDetected += OnLeak;
        DeltaCollection.UnhandledException += OnUnhandled;
        try
        {
            var (ctl, baseline, uiThread, uiUnhandled) = fixture.UiThread.Run(() =>
            {
                Ui.Thread.Drain();
                var before = NativeTest.Live;
                var (c, l) = sectioned ? SectionedNew() : FlatNew(1, 2, 3);
                if (sectioned) AbandonSectionedCollection(l, c); else AbandonCollection(l, c);
                Assert.Equal(before + (sectioned ? 3 : 2), NativeTest.Live);
                return (c, before, Environment.CurrentManagedThreadId, Ui.Thread.UnhandledExceptions.Count);
            });

            CollectOffTheUiThread();

            fixture.UiThread.Run(() =>
            {
                Assert.True(Ui.PumpUntil(() => NativeTest.Live == baseline, TimeSpan.FromSeconds(10)),
                    $"leases not released (live {NativeTest.Live - baseline} above baseline)");
                Ui.Thread.Settle(); // the view release was posted too
                // A further delta reaches no collection: the view is released and nothing crashes.
                if (sectioned) SectionsInsert(ctl, 2, 300, 9); else DemoTestNative.Insert(ctl, 0, 99);
                Ui.Thread.Settle();
                Assert.Equal(baseline, NativeTest.Live);
                Assert.Equal(uiUnhandled, Ui.Thread.UnhandledExceptions.Count);
                if (sectioned) foreach (var s in KeepSectioned) s.Dispose(); else foreach (var s in Keep) s.Dispose();
                Keep.Clear(); KeepSectioned.Clear();
                dltest_ctl_release(ctl);
            });
            lock (unhandled) Assert.Empty(unhandled);
#if DEBUG
            lock (leaks)
            {
                var view = Assert.Single(leaks, l => l.Type == (sectioned ? nameof(SectionedViewHandle) : nameof(ViewHandle)));
                Assert.NotEqual(uiThread, view.Thread);
                Assert.Contains(leaks, l => l.Type == nameof(LeaseHandle));
            }
#endif
        }
        finally
        {
            DeltaListDiagnostics.LeakDetected -= OnLeak;
            DeltaCollection.UnhandledException -= OnUnhandled;
        }
    }

    [Fact] public void ADroppedDeltaCollectionIsCollectedAndItsViewAndLeasesAreReleasedOnTheUiThread() => DroppedCollection(false);

    [Fact] public void ADroppedSectionedDeltaCollectionIsCollectedAndItsViewAndLeasesAreReleasedOnTheUiThread() => DroppedCollection(true);
}
