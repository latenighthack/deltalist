using System.ComponentModel;
using Xunit;
using static Latenighthack.DeltaList.Tests.DemoTestNative;

namespace Latenighthack.DeltaList.Tests;

/// <summary>DeltaCollection over the real native path: a scripted flat list of libdeltalist_demo.</summary>
[Collection(NativeCollection.Name)]
public sealed class NativeFlatTests(NativeFixture fixture)
{
    private void Run(Action body) => fixture.UiThread.Run(body);

    public static IEnumerable<object[]> Modes => NativeTest.ModeData();

    [Theory, MemberData(nameof(Modes))]
    public void InitialReloadBuildsTheSnapshotAsOneReset(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 5, 6, 7);
        Assert.Equal(new[] { "~" }, h.Events.ToArray());
        Assert.Equal(new object[] { 5L, 6L, 7L }, h.C.Select(s => s.Key).ToArray());
        Assert.All(h.C, s => { Assert.True(s.IsLoaded); Assert.Equal(0, s.Kind); Assert.Null(s.Value); });
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void InsertOfManySplitsIntoSingleAdds(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        h.TakeEvents();
        h.Insert(1, 10, 11, 12);
        Assert.Equal(new[] { "+1", "+2", "+3" }, h.TakeEvents());
        h.Insert(6, 20, 21);
        Assert.Equal(new[] { "+6", "+7" }, h.TakeEvents());
        h.Insert(0, 30);
        Assert.Equal(new[] { "+0" }, h.TakeEvents());
        Assert.Equal(new object[] { 30L, 1L, 10L, 11L, 12L, 2L, 3L, 20L, 21L }, h.C.Select(s => s.Key).ToArray());
    });

    [Theory, MemberData(nameof(Modes))]
    public void RemoveOfManySplitsIntoSingleRemoves(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4, 5, 6);
        h.TakeEvents();
        h.Remove(1, 3);
        Assert.Equal(new[] { "-1", "-1", "-1" }, h.TakeEvents());
        h.Remove(2, 1);
        Assert.Equal(new[] { "-2" }, h.TakeEvents());
        Assert.Equal(new object[] { 1L, 5L }, h.C.Select(s => s.Key).ToArray());
    });

    [Theory, MemberData(nameof(Modes))]
    public void MovesInBothDirectionsKeepTheSlotInstance(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4, 5);
        var first = h.C[0];
        var last = h.C[4];
        h.TakeEvents();

        h.Move(0, 3); // forward: 2 3 4 1 5
        Assert.Equal(mode == MoveMode.Move ? new[] { "0>3" } : new[] { "-0", "+3" }, h.TakeEvents());
        Assert.Same(first, h.C[3]);

        h.Move(4, 1); // backward: 2 5 3 4 1
        Assert.Equal(mode == MoveMode.Move ? new[] { "4>1" } : new[] { "-4", "+1" }, h.TakeEvents());
        Assert.Same(last, h.C[1]);
        Assert.Equal(new object[] { 2L, 5L, 3L, 4L, 1L }, h.C.Select(s => s.Key).ToArray());
    });

    [Theory, MemberData(nameof(Modes))]
    public void MoveRangeIsDeliveredAsCountSingleMoves(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4, 5, 6);
        var slots = h.C.ToArray();
        h.TakeEvents();

        // Backward: 3>0, 4>1, a block move.
        h.MoveRange(3, 2, 0);
        Assert.Equal(mode == MoveMode.Move ? new[] { "3>0", "4>1" } : new[] { "-3", "+0", "-4", "+1" }, h.TakeEvents());
        Assert.Equal(new object[] { 4L, 5L, 1L, 2L, 3L, 6L }, h.C.Select(s => s.Key).ToArray());
        Assert.Same(slots[3], h.C[0]);
        Assert.Same(slots[0], h.C[2]);

        h.MoveRange(2, 3, 0); // back again: the items at 2,3,4 go to 0,1,2
        Assert.Equal(mode == MoveMode.Move ? new[] { "2>0", "3>1", "4>2" } : new[] { "-2", "+0", "-3", "+1", "-4", "+2" }, h.TakeEvents());
        Assert.Equal(new object[] { 1L, 2L, 3L, 4L, 5L, 6L }, h.C.Select(s => s.Key).ToArray());

        // Forward: the block [1 2] lands at index 3 of the list without it (3 4 5 [1 2] 6); each move is from -> to + count - 1.
        h.MoveRange(0, 2, 3);
        Assert.Equal(mode == MoveMode.Move ? new[] { "0>4", "0>4" } : new[] { "-0", "+4", "-0", "+4" }, h.TakeEvents());
        Assert.Equal(new object[] { 3L, 4L, 5L, 1L, 2L, 6L }, h.C.Select(s => s.Key).ToArray());
        Assert.Same(slots[0], h.C[3]);
        Assert.Same(slots[1], h.C[4]);

        h.MoveRange(1, 3, 2); // 3 [4 5 1] 2 6: the block lands at 2 of the list without it
        Assert.Equal(new object[] { 3L, 2L, 4L, 5L, 1L, 6L }, h.C.Select(s => s.Key).ToArray());
        h.MoveRange(2, 4, 0); // a backward block of four
        Assert.Equal(new object[] { 4L, 5L, 1L, 6L, 3L, 2L }, h.C.Select(s => s.Key).ToArray());
        for (var i = 0; i < 6; i++) Assert.Contains(slots[i], h.C); // a move never replaces a slot
    });

    [Theory, MemberData(nameof(Modes))]
    public void ReloadIsAResetThatKeepsSurvivingSlots(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        var two = h.C[1];
        var three = h.C[2];
        h.TakeEvents();
        h.ReloadKeys(9, 3, 2, 8);
        Assert.Equal(new[] { "~" }, h.TakeEvents());
        Assert.Same(three, h.C[1]);
        Assert.Same(two, h.C[2]);
        Assert.Equal(4, h.C.Count);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ReplacingTheMiddleIsOneDeltaOfRemovesAndAdds(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4, 5);
        var head = h.C[0];
        var tail = h.C[4];
        h.TakeEvents();
        h.SetKeys(1, 7, 8, 5);
        Assert.Same(head, h.C[0]);
        Assert.Same(tail, h.C[3]);
        Assert.DoesNotContain("~", h.TakeEvents());
    });

    [Theory, MemberData(nameof(Modes))]
    public void UpdateOfARealizedSlotChangesItsValueAndRaisesNoCollectionEvent(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        h.Realize(1);
        var slot = h.C[1];
        var before = slot.Value;
        Assert.NotNull(before);
        var changed = new List<string>();
        slot.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
        var plain = h.C[0];
        var plainChanged = 0;
        plain.PropertyChanged += (_, _) => plainChanged++;
        h.TakeEvents();

        h.UpdateNoWait(1);
        h.UpdateNoWait(0);
        NativeTest.Wait(() => changed.Contains(nameof(DeltaSlot.Value)), "the update");
        h.Settle();

        Assert.Empty(h.TakeEvents());
        Assert.NotEqual(before, slot.Value);
        Assert.Same(slot, h.C[1]);
        Assert.Equal(0, plainChanged); // an unrealized slot has nothing to refresh
        Assert.Equal(1, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void SlotsAreStableByKeyAndTheIndexerNeverAcquires(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4, 5);
        var byKey = h.C.ToDictionary(s => s.Key);
        var live = h.Live;
        for (var pass = 0; pass < 3; pass++)
            for (var i = 0; i < h.C.Count; i++)
            {
                _ = h.C[i];
                _ = ((System.Collections.IList)h.C)[i];
                _ = h.C.IndexOf(h.C[i]);
            }
        foreach (var s in h.C) _ = s.Key;
        Assert.Equal(live, h.Live);

        h.Move(0, 4);
        h.Insert(2, 20);
        h.Remove(1, 1); // key 3
        h.MoveRange(2, 2, 0);
        h.ReloadKeys(5, 4, 3, 2, 1);
        foreach (var s in h.C.Where(s => !Equals(s.Key, 3L) && !Equals(s.Key, 20L))) Assert.Same(byKey[s.Key], s); // key 3 left the list, 20 is new
        Assert.Equal(live, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void RealizeAcquiresAndUnrealizeReleasesWithAPureRefcount(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        var s = h.C[1];
        h.C.Realize(s);
        h.C.Realize(s);
        Assert.NotNull(s.Value);
        Assert.Equal(1, h.Live); // one lease however often it is realized
        h.C.Unrealize(s);
        Assert.NotNull(s.Value);
        Assert.Equal(1, h.Live);
        h.C.Unrealize(s);
        Assert.Null(s.Value);
        Assert.Equal(0, h.Live);
        h.C.Unrealize(s); // clamps at 0
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ALeaseSurvivesMoves(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4);
        h.Realize(0);
        var s = h.C[0];
        var value = s.Value;
        h.Move(0, 3);
        h.MoveRange(2, 2, 0);
        h.Move(1, 3);
        Assert.Equal(1, h.Live);
        Assert.Equal(value, s.Value);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ContainerReuseAcquiresTheNewLeaseBeforeReleasingTheOld(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        var a = h.C[0];
        var b = h.C[1];
        h.C.Realize(a);
        var liveWhenNewValueAppeared = -1L;
        b.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DeltaSlot.Value)) liveWhenNewValueAppeared = h.Live; };

        h.C.Rebind(a, b);

        Assert.Equal(2, liveWhenNewValueAppeared); // both leases were held; the count never dropped to 0
        Assert.Null(a.Value);
        Assert.NotNull(b.Value);
        Assert.Equal(1, h.Live);
        h.C.Rebind(b, null);
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ReloadAcquiresTheSuccessorLeaseBeforeReleasingTheOne(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        h.Realize(1);
        var s = h.C[1];
        var seen = new List<long>();
        s.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DeltaSlot.Value)) seen.Add(h.Live); };
        h.ReloadKeys(3, 2, 1);
        Assert.Same(s, h.C[1]);
        Assert.NotEmpty(seen);
        Assert.All(seen, live => Assert.Equal(2, live)); // never 0 in between
        Assert.Equal(1, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void RemovalAndReloadReleaseTheLeaseAndALateUnrealizeIsHarmless(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3, 4);
        h.Realize(0); h.Realize(1); h.Realize(2);
        var removed = h.C[1];
        var reloaded = h.C[2];
        Assert.Equal(3, h.Live);

        h.Remove(1, 1);
        Assert.Equal(2, h.Live);
        Assert.Null(removed.Value);
        h.C.Unrealize(removed);
        Assert.Equal(2, h.Live);

        h.ReloadKeys(1, 4);
        Assert.Equal(1, h.Live); // key 1 survives, key 3 left
        Assert.Null(reloaded.Value);
        h.C.Unrealize(reloaded);
        Assert.Equal(1, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ReinsertingARealizedKeyReacquiresItsLease(MoveMode mode) => Run(() =>
    {
        using var h = FlatHarness.Ints(mode, 1, 2, 3);
        h.Realize(1);
        var s = h.C[1];
        h.Remove(1, 1);
        Assert.Equal(0, h.Live);
        h.Insert(0, 2);
        Assert.Same(s, h.C[0]);
        Assert.NotNull(s.Value);
        Assert.Equal(1, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void DisposeReleasesEveryLease(MoveMode mode) => Run(() =>
    {
        var h = FlatHarness.Ints(mode, 1, 2, 3, 4, 5, 6);
        for (var i = 0; i < 6; i += 2) h.Realize(i);
        Assert.Equal(3, h.Live);
        var ctl = h.Ctl;
        h.C.Dispose();
        Assert.Equal(0, dltest_ctl_live_leases(h.Ctl));
        Assert.All(h.C, s => Assert.Null(s.Value));

        // The view is gone: later deltas reach nobody and nothing leaks.
        var events = 0;
        h.C.CollectionChanged += (_, _) => events++;
        DemoTestNative.Insert(ctl, 0, 99);
        Ui.Thread.Settle();
        Assert.Equal(0, events);
        Assert.Equal(0, dltest_ctl_live_leases(ctl));
        h.Source.Dispose();
        dltest_ctl_release(ctl);
    });

    [Theory]
    [InlineData(MoveMode.Move, 11)]
    [InlineData(MoveMode.RemoveAdd, 12)]
    [InlineData(MoveMode.Move, 13)]
    public void RandomIntKeyDeltasReplayToTheSnapshot(MoveMode mode, int seed) => Run(() =>
    {
        var rng = new Random(seed);
        var next = 1000L;
        long Fresh() => next++;
        var initial = Enumerable.Range(0, 12).Select(_ => Fresh()).ToArray();
        using var h = FlatHarness.Ints(mode, initial);
        var identity = h.C.ToDictionary(s => s.Key, s => s);
        var ops = new Dictionary<string, int>();

        for (var step = 0; step < 300; step++)
        {
            var n = h.Model.Count;
            var pick = rng.Next(100);
            string op;
            if (n == 0 || pick < 22) { op = "insert"; var cnt = rng.Next(1, 5); h.Insert(rng.Next(n + 1), Enumerable.Range(0, cnt).Select(_ => Fresh()).ToArray()); }
            else if (pick < 40) { op = "remove"; var at = rng.Next(n); h.Remove(at, rng.Next(1, Math.Min(4, n - at) + 1)); }
            else if (pick < 58 && n >= 2) { op = "move"; var from = rng.Next(n); h.Move(from, (from + rng.Next(1, n)) % n); }
            else if (pick < 72 && n >= 2)
            {
                op = "move_range";
                var (from, cnt, to) = NativeTest.RandomRangeMove(rng, n, 4); h.MoveRange(from, cnt, to);
            }
            else if (pick < 80) { op = "update"; h.UpdateNoWait(rng.Next(n)); }
            else if (pick < 86) { op = "reload"; h.ReloadKeys(h.Model.Where(_ => rng.Next(4) != 0).Cast<long>().Concat(new[] { Fresh() }).OrderBy(_ => rng.Next()).ToArray()); }
            else if (pick < 90 && n >= 3) { op = "set"; var keep = h.Model.Cast<long>().ToList(); keep.RemoveAt(1); keep.Insert(rng.Next(keep.Count + 1), Fresh()); h.SetKeys(keep.ToArray()); identity.Clear(); /* the kept middle is removed and re-added: new slots */ }
            else if (pick < 95) { op = "realize"; h.Realize(rng.Next(n)); h.Verify(); }
            else { op = "unrealize"; h.Unrealize(rng.Next(n)); h.Verify(); }
            ops[op] = ops.GetValueOrDefault(op) + 1;

            // Slots persist by key for as long as the key stays in the list.
            identity = identity.Where(kv => h.Model.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            foreach (var s in h.C)
            {
                if (identity.TryGetValue(s.Key, out var known)) Assert.Same(known, s);
                else identity[s.Key] = s;
            }
        }
        h.Settle();
        Assert.True(ops.Count >= 8, "operation mix: " + string.Join(",", ops));
    });

    [Theory, MemberData(nameof(Modes))]
    public void RandomStringKeyDeltasReplayToTheSnapshot(MoveMode mode) => Run(() =>
    {
        var rng = new Random(77);
        var next = 0;
        string Fresh() => "k" + next++;
        using var h = FlatHarness.Strings(mode, Enumerable.Range(0, 6).Select(_ => Fresh()).ToArray());
        for (var step = 0; step < 60; step++)
        {
            var n = h.Model.Count;
            var pick = rng.Next(4);
            if (n == 0 || pick == 0) h.InsertStrings(rng.Next(n + 1), Enumerable.Range(0, rng.Next(1, 4)).Select(_ => Fresh()).ToArray());
            else if (pick == 1) { var at = rng.Next(n); h.Remove(at, rng.Next(1, Math.Min(3, n - at) + 1)); }
            else if (pick == 2 && n >= 2) { var from = rng.Next(n); h.Move(from, (from + rng.Next(1, n)) % n); }
            else if (n >= 2) { var (from, cnt, to) = NativeTest.RandomRangeMove(rng, n, 3); h.MoveRange(from, cnt, to); }
            if (step % 7 == 0) h.Realize(rng.Next(h.C.Count == 0 ? 1 : h.C.Count) % Math.Max(1, h.C.Count));
        }
        Assert.All(h.C, s => Assert.IsType<string>(s.Key));
    });
}
