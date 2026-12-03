using System.Collections.Specialized;
using Xunit;
using static Latenighthack.DeltaList.Tests.DemoTestNative;

namespace Latenighthack.DeltaList.Tests;

/// <summary>Soft (lazily loaded) slots, the empty-state row and failing sources over the real native path.</summary>
[Collection(NativeCollection.Name)]
public sealed class NativeSoftTests(NativeFixture fixture)
{
    private void Run(Action body) => fixture.UiThread.Run(body);

    public static IEnumerable<object[]> Modes => NativeTest.ModeData();

    private static bool Requested(FlatHarness h, params long[] indexes)
    {
        var seen = SoftRequests(h.Ctl);
        return indexes.All(i => seen.Contains(i));
    }

    [Theory, MemberData(nameof(Modes))]
    public void UnloadedPositionsAreDistinctPlaceholdersAndAreNotLeased(MoveMode mode) => Run(() =>
    {
        var (c, l) = FlatNewSoft(new long[] { 10, 11, 12, 13, 14 }, new[] { true, false, false, true, false });
        using var h = new FlatHarness(c, l, mode);
        Assert.Equal(5, h.C.Count);
        Assert.Equal(new[] { true, false, false, true, false }, h.C.Select(s => s.IsLoaded).ToArray());
        Assert.Equal(10L, h.C[0].Key);
        Assert.Equal(13L, h.C[3].Key);
        Assert.Equal(5, h.C.Select(s => s.Key).Distinct().Count()); // every placeholder has its own sentinel key
        Assert.Equal(-1, h.C[1].Kind);
        h.Realize(0); h.Realize(3);
        Assert.Equal(2, h.Live);
        Assert.Empty(SoftRequests(c)); // loaded rows request nothing
    });

    [Theory, MemberData(nameof(Modes))]
    public void RealizingAnUnloadedSlotRequestsItAndLoadingLeasesIt(MoveMode mode) => Run(() =>
    {
        var (c, l) = FlatNewSoft(new long[] { 10, 11, 12, 13, 14 }, new[] { true, false, false, true, false });
        using var h = new FlatHarness(c, l, mode);
        var placeholder = h.C[1];
        var changes = new List<string>();
        placeholder.PropertyChanged += (_, e) => changes.Add(e.PropertyName!);

        h.Realize(1);
        Assert.True(Requested(h, 1));
        Assert.Equal(0, h.Live);
        Assert.Null(placeholder.Value);

        Assert.Equal(1, dltest_soft_load_requested(c));
        NativeTest.Wait(() => placeholder.IsLoaded, "the slot to load");
        Assert.Same(placeholder, h.C[1]); // the same object gained its real key
        Assert.Equal(11L, placeholder.Key);
        Assert.Equal(0, placeholder.Kind);
        Assert.Contains(nameof(DeltaSlot.IsLoaded), changes);
        Assert.Contains(nameof(DeltaSlot.Key), changes);
        Assert.NotNull(placeholder.Value);
        Assert.Equal(1, h.Live);
        h.Verify();

        h.C.Unrealize(placeholder);
        Assert.Equal(0, h.Live);
        Assert.False(h.C[2].IsLoaded); // never realized, never requested
    });

    [Theory, MemberData(nameof(Modes))]
    public void RealizedUnloadedSlotsRequestAgainAfterEveryDelta(MoveMode mode) => Run(() =>
    {
        var (c, l) = DemoTestNative.SoftNew(8);
        using var h = new FlatHarness(c, l, mode);
        h.Realize(2); h.Realize(5);
        Assert.True(Requested(h, 2, 5));

        dltest_soft_clear_requests(c);
        Assert.Empty(SoftRequests(c));
        Check(dltest_soft_load(c, 0, 1), "load"); // an unrelated delta
        NativeTest.Wait(() => h.C[0].IsLoaded && Requested(h, 2, 5), "the re-request after the delta");
        Assert.Equal(0L, h.C[0].Key);
        Assert.Equal(0, h.Live);

        dltest_soft_clear_requests(c);
        Check(dltest_soft_load(c, 6, 1), "load again");
        NativeTest.Wait(() => h.C[6].IsLoaded && Requested(h, 2, 5), "the re-request after the second delta");
        Assert.False(Requested(h, 6));
    });

    [Theory, MemberData(nameof(Modes))]
    public void RequestVisibleRequestsTheRangeAndNeverAcquires(MoveMode mode) => Run(() =>
    {
        var (c, l) = DemoTestNative.SoftNew(20);
        using var h = new FlatHarness(c, l, mode);
        h.C.RequestVisible(4, 8);
        var seen = SoftRequests(c);
        Assert.All(new long[] { 4, 5, 6, 7, 8 }, i => Assert.Contains(i, seen));
        Assert.DoesNotContain(3L, seen);
        Assert.DoesNotContain(9L, seen);
        Assert.Equal(0, h.Live);
        Assert.All(h.C, s => Assert.Null(s.Value));

        Assert.True(dltest_soft_load_requested(c) >= 5);
        NativeTest.Wait(() => h.C[4].IsLoaded && h.C[8].IsLoaded, "the visible range to load");
        Assert.False(h.C[3].IsLoaded);
        Assert.False(h.C[9].IsLoaded);
        Assert.Equal(6L, h.C[6].Key);
        Assert.Equal(0, h.Live); // loaded but nobody realized them
        Assert.Empty(SoftRequests(c)); // load_requested clears the requests

        h.C.Dispose();
        h.C.RequestVisible(0, 5); // after Dispose: ignored
        Assert.Empty(SoftRequests(c));
    });

    [Theory, MemberData(nameof(Modes))]
    public void LoadingRealizedSlotsAcquiresTheirLeasesInOneDelta(MoveMode mode) => Run(() =>
    {
        var (c, l) = DemoTestNative.SoftNew(10);
        using var h = new FlatHarness(c, l, mode);
        for (var i = 3; i < 7; i++) h.Realize(i);
        Assert.Equal(0, h.Live);
        Assert.True(dltest_soft_load_requested(c) >= 4);
        NativeTest.Wait(() => h.C[3].IsLoaded && h.C[6].IsLoaded, "the slots to load");
        Assert.Equal(4, h.Live);
        Assert.All(Enumerable.Range(3, 4), i => Assert.NotNull(h.C[i].Value));
        h.Verify();
        h.C.Dispose();
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void SoftListsKeepPlaceholdersThroughInsertsAndMoves(MoveMode mode) => Run(() =>
    {
        var (c, l) = FlatNewSoft(new long[] { 10, 11, 12 }, new[] { false, true, false });
        using var h = new FlatHarness(c, l, mode);
        var p0 = h.C[0];
        var p2 = h.C[2];
        DemoTestNative.Insert(c, 1, 50);
        NativeTest.Wait(() => h.C.Count == 4, "the insert");
        Assert.Same(p0, h.C[0]);
        Assert.Same(p2, h.C[3]);
        Assert.Equal(50L, h.C[1].Key);
        h.Realize(3);
        Check(dltest_flat_move(c, 3, 0), "move");
        NativeTest.Wait(() => ReferenceEquals(h.C[0], p2), "the move");
        Assert.True(Requested(h, 0)); // the realized placeholder asks for its new position
        Assert.Equal(0, h.Live);
    });

    // ---- The empty-state row ---------------------------------------------------------------------------------

    // dltest_live_leases does not count the leases of the lazyMap -> ifEmpty list (its rows are mapped values, not the
    // scripted items), so for these lists the tests assert Value and the stability of the count, not +1/-1. A gap in the
    // shared library, reported.
    [Theory, MemberData(nameof(Modes))]
    public void TheEmptyRowIsAnOrdinaryRowThatReloadsAwayWhenItemsArrive(MoveMode mode) => Run(() =>
    {
        var (c, l) = DemoTestNative.EmptyRowNew();
        using var h = new FlatHarness(c, l, mode) { CheckLeases = false };
        Assert.Single(h.C);
        var row = h.C[0];
        Assert.Equal(1, row.Kind);
        Assert.Equal("empty-row", row.Key);
        Assert.True(row.IsLoaded);
        Assert.Null(row.Value);

        h.C.Realize(row);
        Assert.NotNull(row.Value); // leased like any row
        Assert.Equal(0, h.Live);   // ... but not counted by dltest_live_leases

        // Items arrive: a reload replaces the empty row.
        h.TakeEvents();
        DemoTestNative.Insert(c, 0, 1, 2);
        NativeTest.Wait(() => h.C.Count == 2, "items to replace the empty row");
        Assert.Equal(new[] { "~" }, h.Events.ToArray());
        Assert.Equal(new object[] { 1L, 2L }, h.C.Select(s => s.Key).ToArray());
        Assert.All(h.C, s => { Assert.Equal(0, s.Kind); Assert.Null(s.Value); });
        Assert.DoesNotContain(row, h.C);
        Assert.Null(row.Value); // the removed row's lease was released

        // The realized count is the binding's: clearing brings the same empty-row slot (and a new lease) back.
        h.TakeEvents();
        Check(dltest_flat_remove(c, 0, 2), "remove");
        NativeTest.Wait(() => h.C.Count == 1 && h.C[0].Kind == 1, "the empty row to return");
        Assert.Equal(new[] { "~" }, h.Events.ToArray());
        Assert.Same(row, h.C[0]);
        Assert.NotNull(row.Value);

        h.C.Unrealize(row);
        Assert.Null(row.Value);
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ItemsOfAnEmptyRowListAreLeasedAndReleasedWithTheCollection(MoveMode mode) => Run(() =>
    {
        var (c, l) = DemoTestNative.EmptyRowNew();
        using var h = new FlatHarness(c, l, mode) { CheckLeases = false };
        DemoTestNative.Insert(c, 0, 7);
        NativeTest.Wait(() => h.C.Count == 1 && h.C[0].Kind == 0, "the item");
        Assert.Equal(7L, h.C[0].Key);
        h.Realize(0);
        var slot = h.C[0];
        Assert.NotNull(slot.Value);
        h.C.Dispose();
        Assert.Null(slot.Value);
        Assert.Equal(0, h.Live);
    });

    // ---- Failing sources -------------------------------------------------------------------------------------

    [Fact]
    public void AFailingSourceRaisesFailedWithTheMessageAndCode() => Run(() =>
    {
        var (c, l) = FailingNew("flat source exploded");
        using var h = new FlatHarness(c, l, MoveMode.Move);
        var failures = new List<DeltaListException>();
        var errorChanged = 0;
        h.C.Failed += failures.Add;
        h.C.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DeltaCollection.Error)) errorChanged++; };
        Assert.Null(h.C.Error);

        Check(dltest_fail(c), "fail");
        NativeTest.Wait(() => failures.Count > 0, "the failure");
        var error = Assert.Single(failures);
        Assert.Contains("flat source exploded", error.Message);
        Assert.Equal(DeltaListErrorCode.Exception, error.Code);
        Assert.Same(error, h.C.Error);
        Assert.Equal(1, errorChanged);

        Ui.Thread.Settle();
        Assert.Single(failures); // once
        Assert.Equal(0, h.Live);
    });
}
