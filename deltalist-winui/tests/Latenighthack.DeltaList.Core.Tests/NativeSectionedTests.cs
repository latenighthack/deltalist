using Xunit;
using static Latenighthack.DeltaList.Tests.DemoTestNative;

namespace Latenighthack.DeltaList.Tests;

/// <summary>SectionedDeltaCollection and DeltaSection over the real native path (scripted sectioned lists).</summary>
[Collection(NativeCollection.Name)]
public sealed class NativeSectionedTests(NativeFixture fixture)
{
    private void Run(Action body) => fixture.UiThread.Run(body);

    public static IEnumerable<object[]> Modes => NativeTest.ModeData();

    [Theory, MemberData(nameof(Modes))]
    public void SectionInsertRemoveAndMoveRaiseOuterEvents(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        Assert.Equal(new[] { "~" }, h.TakeOuter());
        Assert.Empty(h.C);

        h.InsertSection(0, 100, 1, 2);
        h.InsertSection(1, 200, 3);
        h.InsertSection(1, 150);        // an empty section
        h.InsertSection(3, 300, 4, 5, 6);
        Assert.Equal(new[] { "+0", "+1", "+1", "+3" }, h.TakeOuter());
        Assert.Equal(new[] { 2, 0, 1, 3 }, h.C.Select(s => s.Count).ToArray());

        var s100 = h.C[0]; var s300 = h.C[3];
        h.MoveSection(0, 3);
        Assert.Equal(mode == MoveMode.Move ? new[] { "0>3" } : new[] { "-0", "+3" }, h.TakeOuter());
        Assert.Same(s100, h.C[3]);
        h.MoveSection(3, 0);
        h.TakeOuter();
        Assert.Same(s300, h.C[3]);
        h.MoveSection(3, 1);
        Assert.Same(s300, h.C[1]);

        h.InsertSection(4, 400, 7);
        h.TakeOuter();
        h.RemoveSections(1, 2);
        Assert.Equal(new[] { "-1", "-1" }, h.TakeOuter());
        Assert.Equal(3, h.C.Count);
    });

    [Theory, MemberData(nameof(Modes))]
    public void AnEmptySectionKeepsItsHeaderLeaseAndSlot(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.TakeOuter();

        // A section inserted with n = 0.
        h.InsertSection(0, 100);
        h.InsertSection(1, 200, 1, 2);
        Assert.Equal(new[] { "+0", "+1" }, h.TakeOuter());
        var empty = h.C[0];
        Assert.Empty(empty);
        Assert.NotNull(empty.Header.Value);
        Assert.True(SectionedHarness.HeaderLeaseHeld(empty));

        // Emptying a section raises no outer event, single inner Removes, and keeps the same header slot and lease.
        var section = h.C[1];
        var header = section.Header;
        var value = header.Value;
        var lease = section.Header.Lease;
        Assert.NotNull(value);
        var headerEvents = 0;
        header.PropertyChanged += (_, _) => headerEvents++;
        var props = new List<string?>();
        section.PropertyChanged += (_, e) => props.Add(e.PropertyName);
        h.TakeInner(section);

        h.RemoveItems(1, 0, 2);

        Assert.Empty(h.TakeOuter());
        Assert.Equal(new[] { "-0", "-0" }, h.TakeInner(section));
        Assert.Equal(new[] { "Count", "Item[]", "Count", "Item[]" }, props);
        Assert.Empty(section);
        Assert.Same(section, h.C[1]);
        Assert.Same(header, section.Header);
        Assert.Equal(value, header.Value);
        Assert.Same(lease, section.Header.Lease);
        Assert.True(SectionedHarness.HeaderLeaseHeld(section));
        Assert.Equal(0, headerEvents);
        Assert.Equal(0, h.Live);

        // Inserting back: inner Adds only, the header does not move.
        h.InsertItems(1, 0, 7, 8);
        Assert.Empty(h.TakeOuter());
        Assert.Equal(new[] { "+0", "+1" }, h.TakeInner(section));
        Assert.Same(section, h.C[1]);
        Assert.Same(header, section.Header);
        Assert.Same(lease, section.Header.Lease);
        Assert.True(SectionedHarness.HeaderLeaseHeld(section));
        Assert.Equal(0, headerEvents);

        // The section that started empty fills and empties as well.
        h.InsertItems(0, 0, 5);
        h.RemoveItems(0, 0, 1);
        Assert.Empty(h.TakeOuter());
        Assert.True(SectionedHarness.HeaderLeaseHeld(empty));

        // Removing an empty section releases its header lease.
        h.RemoveItems(1, 0, 2);
        var removedLease = (NativeLease)section.Header.Lease!;
        h.RemoveSections(1, 1);
        Assert.Equal(new[] { "-1" }, h.TakeOuter());
        Assert.False(removedLease.IsHeld);
        Assert.Null(section.Header.Lease);
        Assert.Null(section.Header.Value);
    });

    [Theory, MemberData(nameof(Modes))]
    public void HeaderUpdateRereadsTheSectionWithoutOuterEvents(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2);
        h.InsertSection(1, 200, 3);
        var section = h.C[1];
        var header = section.Header;
        var oldValue = header.Value;
        Assert.NotNull(oldValue);
        var valueChanges = 0;
        var liveWhenReplaced = new List<long>();
        header.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DeltaSlot.Value)) { valueChanges++; liveWhenReplaced.Add(h.Live); } };
        h.TakeOuter();
        h.TakeInner(section);

        h.UpdateHeader(1);

        Assert.Empty(h.TakeOuter());
        Assert.Equal(new[] { "~" }, h.TakeInner(section));
        Assert.Same(section, h.C[1]);
        Assert.Equal(1, valueChanges);
        Assert.NotNull(header.Value);
        Assert.NotEqual(oldValue, header.Value);
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ItemDeltasKeepTheInnerCollectionConsistent(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2, 3, 4);
        h.InsertSection(1, 200, 10, 11);
        var a = h.C[0];
        var b = h.C[1];
        h.TakeInner(a); h.TakeInner(b); h.TakeOuter();
        var slots = a.ToArray();

        h.InsertItems(0, 2, 5, 6, 7);
        Assert.Equal(new[] { "+2", "+3", "+4" }, h.TakeInner(a));
        h.RemoveItems(0, 1, 2);
        Assert.Equal(new[] { "-1", "-1" }, h.TakeInner(a));
        h.MoveItems(0, 3, 2, 0); // block move of the items at 3,4 to the front
        Assert.Equal(mode == MoveMode.Move ? new[] { "3>0", "4>1" } : new[] { "-3", "+0", "-4", "+1" }, h.TakeInner(a));
        h.MoveItems(0, 0, 2, 3); // forward: the block at 0,1 lands at 3 of the list without it, each move 0 -> 4
        Assert.Equal(mode == MoveMode.Move ? new[] { "0>4", "0>4" } : new[] { "-0", "+4", "-0", "+4" }, h.TakeInner(a));
        h.InsertItems(1, 0, 12);
        h.RemoveItems(1, 2, 1);

        Assert.Empty(h.TakeOuter());
        Assert.DoesNotContain("~", h.TakeInner(b));
        Assert.Same(a, h.C[0]);
        Assert.Same(b, h.C[1]);
        Assert.Contains(slots[0], a); // key 1 survived (slot instance stable by key)
        Assert.Equal(5, a.Count);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ItemUpdateChangesARealizedValueWithoutCollectionEvents(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2, 3);
        var section = h.C[0];
        h.Realize(0, 1);
        var slot = section[1];
        var before = slot.Value;
        Assert.NotNull(before);
        Assert.Equal(1, h.Live);
        var changed = false;
        slot.PropertyChanged += (_, e) => changed |= e.PropertyName == nameof(DeltaSlot.Value);
        h.TakeInner(section); h.TakeOuter();

        h.UpdateItemNoWait(0, 1);
        h.UpdateItemNoWait(0, 0);
        NativeTest.Wait(() => changed, "the item update");
        h.Settle();

        Assert.NotEqual(before, slot.Value);
        Assert.Empty(h.TakeInner(section));
        Assert.Empty(h.TakeOuter());
        Assert.Equal(1, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ReloadIsAResetOfTheOuterAndReusedSections(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2);
        h.InsertSection(1, 200, 3);
        var s0 = h.C[0]; var s1 = h.C[1];
        h.Realize(0, 1);
        var item = s0[1];
        h.TakeOuter(); h.TakeInner(s0);

        h.Reload();

        Assert.Equal(new[] { "~" }, h.TakeOuter());
        Assert.Same(s0, h.C[0]);
        Assert.Same(s1, h.C[1]);
        // Observed: a Reload re-mints the item ids, so the item slots are new (a slot is stable by key, and the key is
        // the id); the realized row's lease went with the old slot. Sections are matched by their (stable) ids.
        Assert.NotSame(item, s0[1]);
        Assert.Null(item.Value);
        Assert.Equal(h.ExpectedLeases(), h.Live);
        Assert.Equal(0, h.Live);
        Assert.NotNull(s0.Header.Value);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ItemLeasesFollowRealizeMovesAndSectionRemoval(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2, 3);
        h.InsertSection(1, 200, 4, 5);
        h.InsertSection(2, 300, 6);
        Assert.Equal(0, h.Live); // headers are not counted and items are not leased until realized

        h.Realize(0, 0); h.Realize(0, 2); h.Realize(1, 0); h.Realize(1, 1); h.Realize(2, 0);
        Assert.Equal(5, h.Live);
        var s1 = h.C[1];
        var items1 = s1.ToArray();

        h.MoveSection(0, 2);   // section moves keep their leases
        Assert.Equal(5, h.Live);
        h.MoveItems(0, 1, 1, 0); // within section 100's neighbour (now index 0 = section 200): 5 before 4
        Assert.Equal(5, h.Live);

        h.RemoveSections(0, 1); // section 200 leaves with two leases
        Assert.Equal(3, h.Live);
        Assert.All(items1, i => Assert.Null(i.Value));
        Assert.NotNull(h.C[0].Header.Value);
        Assert.Null(s1.Header.Value);              // its header lease was released too (not countable via dltest, see notes)

        var removedSection = s1;
        removedSection.Unrealize(items1[0]);        // late unrealize of a removed row: harmless
        Assert.Equal(3, h.Live);

        h.Reload(); // item ids are re-minted, so the realized rows' slots are replaced and their leases are released
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void ContainerReuseWithinASectionAcquiresBeforeReleasing(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2, 3);
        var section = h.C[0];
        var a = section[0]; var b = section[1];
        section.Realize(a);
        var seen = -1L;
        b.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DeltaSlot.Value)) seen = h.Live; };
        section.Rebind(a, b);
        Assert.Equal(2, seen);
        Assert.Equal(1, h.Live);
        Assert.Null(a.Value);
        section.Rebind(b, null);
        Assert.Equal(0, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void DisposeReleasesEveryItemAndHeaderLease(MoveMode mode) => Run(() =>
    {
        var h = SectionedHarness.New(mode);
        h.InsertSection(0, 100, 1, 2);
        h.InsertSection(1, 200, 3, 4);
        h.Realize(0, 0); h.Realize(0, 1); h.Realize(1, 1);
        Assert.Equal(3, h.Live);
        var sections = h.C.ToArray();
        var ctl = h.Ctl;

        h.C.Dispose();

        Assert.Equal(0, dltest_ctl_live_leases(ctl));
        Assert.All(sections, s =>
        {
            Assert.Null(s.Header.Value); // best effort: header leases are not countable through dltest_live_leases
            Assert.All(s, i => Assert.Null(i.Value));
        });
        var events = 0;
        h.C.CollectionChanged += (_, _) => events++;
        SectionsInsert(ctl, 2, 300, 9);
        Ui.Thread.Settle();
        Assert.Equal(0, events);
        Assert.Equal(0, dltest_ctl_live_leases(ctl));
        h.Source.Dispose();
        dltest_ctl_release(ctl);
    });

    [Theory, MemberData(nameof(Modes))]
    public void APagedSectionGrowsWhenItsEndIsRequested(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertPagedSection(0, 100, Enumerable.Range(0, 10).Select(i => (long)i).ToArray(), 3);
        var section = h.C[0];
        Assert.Equal(3, section.Count);
        var live = h.Live;

        section.RequestVisible(0, 1);          // the end is not on screen: nothing to ask
        Assert.Empty(SectionedRequests(h.Ctl));
        section.RequestVisible(0, 2);          // the last row is visible: ask for the row after it
        Assert.Equal(new[] { (0L, 3L) }, SectionedRequests(h.Ctl));
        Assert.Equal(live, h.Live);   // requesting never acquires

        Assert.Equal(1, dltest_sectioned_load_requested(h.Ctl, 4));
        h.Model[0].Visible = 7;
        h.Sync();
        Assert.Same(section, h.C[0]);
        Assert.Equal(7, section.Count);
        Assert.Empty(SectionedRequests(h.Ctl)); // load_requested clears them

        // A section inserted before it shifts its index; the request carries the section's CURRENT index.
        h.InsertSection(0, 50, 1);
        var paged = h.C[1];
        Assert.Same(section, paged);
        paged.RequestVisible(0, 6);
        Assert.Equal(new[] { (1L, 7L) }, SectionedRequests(h.Ctl));
        Assert.Equal(1, dltest_sectioned_load_requested(h.Ctl, 100));
        h.Model[1].Visible = 10;
        h.Sync();
        Assert.Equal(10, paged.Count);

        // Fully loaded: asking for more finds nothing to load.
        paged.RequestVisible(0, 9);
        Assert.Equal(0, dltest_sectioned_load_requested(h.Ctl, 5));
        Assert.Equal(10, paged.Count);
        Assert.Equal(live, h.Live);
    });

    [Theory, MemberData(nameof(Modes))]
    public void TwoPagedSectionsLoadIndependently(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertPagedSection(0, 100, new long[] { 1, 2, 3, 4, 5 }, 2);
        h.InsertPagedSection(1, 200, new long[] { 6, 7, 8, 9 }, 1);
        h.C[0].RequestVisible(0, 1);
        h.C[1].RequestVisible(0, 0);
        Assert.Equal(new[] { (0L, 2L), (1L, 1L) }, SectionedRequests(h.Ctl));
        Assert.Equal(2, dltest_sectioned_load_requested(h.Ctl, 2));
        h.Model[0].Visible = 4;
        h.Model[1].Visible = 3;
        h.Sync();
        NativeTest.Wait(() => h.C[0].Count == 4 && h.C[1].Count == 3, "both sections to grow");
        h.Verify();
    });

    [Theory, MemberData(nameof(Modes))]
    public void ItemsOfAPagedSectionCanBeRealizedAndAreReleasedWhenTheSectionLeaves(MoveMode mode) => Run(() =>
    {
        using var h = SectionedHarness.New(mode);
        h.InsertPagedSection(0, 100, new long[] { 1, 2, 3, 4 }, 2);
        h.Realize(0, 0); h.Realize(0, 1);
        Assert.Equal(2, h.Live);
        h.RemoveSections(0, 1);
        Assert.Equal(0, h.Live);
    });

    [Fact]
    public void AFailingSectionedSourceRaisesFailedWithTheMessageAndCode() => Run(() =>
    {
        var (c, l) = SectionedFailingNew("sectioned source exploded");
        using var h = new SectionedHarness(c, l, MoveMode.Move);
        var failures = new List<DeltaListException>();
        h.C.Failed += failures.Add;
        Assert.Null(h.C.Error);
        Check(dltest_sectioned_fail(c), "fail");
        NativeTest.Wait(() => failures.Count > 0, "the failure");
        var error = Assert.Single(failures);
        Assert.Contains("sectioned source exploded", error.Message);
        Assert.Equal(DeltaListErrorCode.Exception, error.Code);
        Assert.Same(error, h.C.Error);
        Ui.Thread.Settle();
        Assert.Single(failures);
    });

    [Theory]
    [InlineData(MoveMode.Move, 21)]
    [InlineData(MoveMode.RemoveAdd, 22)]
    [InlineData(MoveMode.Move, 23)]
    public void RandomSectionedDeltasKeepOuterAndInnerCollectionsConsistent(MoveMode mode, int seed) => Run(() =>
    {
        var rng = new Random(seed);
        var nextSection = 100L;
        var nextItem = 5000L;
        using var h = SectionedHarness.New(mode);
        var ops = new Dictionary<string, int>();

        long[] Items(int n) => Enumerable.Range(0, n).Select(_ => nextItem++).ToArray();

        for (var step = 0; step < 200; step++)
        {
            var sc = h.Model.Count;
            var pick = rng.Next(100);
            string op;
            if (sc == 0 || pick < 12) { op = "section+"; h.InsertSection(rng.Next(sc + 1), nextSection++, Items(rng.Next(0, 5))); }
            else if (pick < 20) { op = "section-"; var at = rng.Next(sc); h.RemoveSections(at, rng.Next(1, Math.Min(2, sc - at) + 1)); }
            else if (pick < 28 && sc >= 2) { op = "section>"; var from = rng.Next(sc); h.MoveSection(from, (from + rng.Next(1, sc)) % sc); }
            else if (pick < 34) { op = "header"; h.UpdateHeader(rng.Next(sc)); }
            else if (pick < 50) { var s = rng.Next(sc); op = "item+"; h.InsertItems(s, rng.Next(h.Model[s].Items.Count + 1), Items(rng.Next(1, 4))); }
            else if (pick < 62) { var s = rng.Next(sc); var n = h.Model[s].Items.Count; if (n == 0) continue; op = "item-"; var at = rng.Next(n); h.RemoveItems(s, at, rng.Next(1, Math.Min(3, n - at) + 1)); }
            else if (pick < 72) { var s = rng.Next(sc); var n = h.Model[s].Items.Count; if (n < 2) continue; op = "item>"; var (from, cnt, to) = NativeTest.RandomRangeMove(rng, n, 3); h.MoveItems(s, from, cnt, to); }
            else if (pick < 78) { var s = rng.Next(sc); var n = h.Model[s].Items.Count; if (n == 0) continue; op = "item~"; h.UpdateItemNoWait(s, rng.Next(n)); }
            else if (pick < 82) { op = "reload"; h.Reload(); }
            else if (pick < 92)
            {
                var s = rng.Next(sc); var n = h.Model[s].Items.Count; if (n == 0) continue;
                op = "realize"; h.Realize(s, rng.Next(n)); h.Verify();
            }
            else
            {
                var s = rng.Next(sc); var n = h.Model[s].Items.Count; if (n == 0) continue;
                op = "unrealize"; h.Unrealize(s, rng.Next(n)); h.Verify();
            }
            ops[op] = ops.GetValueOrDefault(op) + 1;
        }
        h.Settle();
        Assert.True(ops.Count >= 9, "operation mix: " + string.Join(",", ops));
    });
}
