using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Latenighthack.DeltaList.Interop;
using Xunit;
using static Latenighthack.DeltaList.Tests.FakeListView;

namespace Latenighthack.DeltaList.Tests;

public sealed class DeltaCollectionTests
{
    /// <summary>A collection over a fake, recording its events and replaying them onto a plain list.</summary>
    private sealed class Rig
    {
        public readonly FakeListView Fake = new();
        public readonly DeltaCollection Collection;
        public readonly List<NotifyCollectionChangedEventArgs> Events = new();
        public readonly List<string> Props = new();
        public readonly List<object> Replay = new();

        public Rig(MoveMode? mode = null, params Entry[] initial)
        {
            Collection = new DeltaCollection(sink => { Fake.Sink = sink; return Fake; });
            if (mode != null) Collection.MoveMode = mode.Value;
            Fake.Reload(initial);
            Replay.AddRange(Collection);
            Collection.CollectionChanged += (_, e) => { Events.Add(e); Apply(e); };
            Collection.PropertyChanged += (_, e) => Props.Add(e.PropertyName!);
        }

        private void Apply(NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    Assert.Single(e.NewItems!);
                    Replay.Insert(e.NewStartingIndex, e.NewItems![0]!);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    Assert.Single(e.OldItems!);
                    Assert.Same(e.OldItems![0], Replay[e.OldStartingIndex]);
                    Replay.RemoveAt(e.OldStartingIndex);
                    break;
                case NotifyCollectionChangedAction.Move:
                    var item = Replay[e.OldStartingIndex];
                    Assert.Same(e.NewItems![0], item);
                    Replay.RemoveAt(e.OldStartingIndex);
                    Replay.Insert(e.NewStartingIndex, item);
                    break;
                case NotifyCollectionChangedAction.Reset:
                    Replay.Clear();
                    Replay.AddRange(Collection);
                    break;
                default: throw new Xunit.Sdk.XunitException("unexpected " + e.Action);
            }
        }

        public void AssertMatchesModel()
        {
            Assert.Equal(Fake.Model.Count, Collection.Count);
            Assert.Equal(Collection.Cast<object>().ToList(), Replay);
            for (var i = 0; i < Fake.Model.Count; i++)
            {
                var m = Fake.Model[i];
                var s = Collection[i];
                Assert.Equal(m.Loaded, s.IsLoaded);
                Assert.Equal(m.Loaded ? m.Kind : -1, s.Kind);
                if (m.Loaded) Assert.Equal(m.Key, s.Key);
                Assert.Equal(i, ((IList)Collection).IndexOf(s));
            }
            Assert.Equal(Collection.Distinct().Count(), Collection.Count);
        }

        public string[] Keys => Collection.Select(s => s.IsLoaded ? s.Key.ToString()! : "?").ToArray();
    }

    private static Entry[] Items(params string[] keys) => keys.Select(k => E(k)).ToArray();

    [Fact]
    public void Reload_is_a_single_Reset_and_populates()
    {
        var r = new Rig(null, Items("a", "b", "c"));
        Assert.Equal(new[] { "a", "b", "c" }, r.Keys);
        r.Fake.Reload(Items("x", "y"));
        Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(r.Events).Action);
        Assert.Contains("Count", r.Props);
        Assert.Contains("Item[]", r.Props);
        r.AssertMatchesModel();
    }

    [Fact]
    public void Insert_range_splits_into_single_adds_at_running_indexes()
    {
        var r = new Rig(null, Items("a", "b"));
        r.Fake.Delta(o => o.Insert(1, E("x"), E("y"), E("z")));
        Assert.Equal(3, r.Events.Count);
        Assert.All(r.Events, e => Assert.Equal(NotifyCollectionChangedAction.Add, e.Action));
        Assert.Equal(new[] { 1, 2, 3 }, r.Events.Select(e => e.NewStartingIndex));
        Assert.Equal(new[] { "a", "x", "y", "z", "b" }, r.Keys);
        r.AssertMatchesModel();
    }

    [Fact]
    public void Remove_range_splits_into_single_removes_at_the_same_index()
    {
        var r = new Rig(null, Items("a", "b", "c", "d"));
        r.Fake.Delta(o => o.Remove(1, 2));
        Assert.Equal(2, r.Events.Count);
        Assert.All(r.Events, e => { Assert.Equal(NotifyCollectionChangedAction.Remove, e.Action); Assert.Equal(1, e.OldStartingIndex); });
        Assert.Equal(new[] { "a", "d" }, r.Keys);
        r.AssertMatchesModel();
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(3, 0)]
    [InlineData(1, 2)]
    public void Move_mode_raises_one_Move_in_both_directions(int from, int to)
    {
        var r = new Rig(MoveMode.Move, Items("a", "b", "c", "d"));
        var slot = r.Collection[from];
        r.Fake.Delta(o => o.Move(from, to));
        var e = Assert.Single(r.Events);
        Assert.Equal(NotifyCollectionChangedAction.Move, e.Action);
        Assert.Equal(from, e.OldStartingIndex);
        Assert.Equal(to, e.NewStartingIndex);
        Assert.Same(slot, r.Collection[to]);
        r.AssertMatchesModel();
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(3, 0)]
    [InlineData(1, 2)]
    public void RemoveAdd_mode_raises_Remove_then_Add_of_the_same_slot(int from, int to)
    {
        var r = new Rig(MoveMode.RemoveAdd, Items("a", "b", "c", "d"));
        var slot = r.Collection[from];
        r.Fake.Delta(o => o.Move(from, to));
        Assert.Equal(2, r.Events.Count);
        Assert.Equal(NotifyCollectionChangedAction.Remove, r.Events[0].Action);
        Assert.Equal(from, r.Events[0].OldStartingIndex);
        Assert.Equal(NotifyCollectionChangedAction.Add, r.Events[1].Action);
        Assert.Equal(to, r.Events[1].NewStartingIndex);
        Assert.Same(slot, r.Events[0].OldItems![0]);
        Assert.Same(slot, r.Events[1].NewItems![0]);
        r.AssertMatchesModel();
    }

    [Fact]
    public void Default_move_mode_is_Move_and_is_a_static_default()
    {
        Assert.Equal(MoveMode.Move, DeltaCollection.DefaultMoveMode);
        var old = DeltaCollection.DefaultMoveMode;
        try
        {
            DeltaCollection.DefaultMoveMode = MoveMode.RemoveAdd;
            Assert.Equal(MoveMode.RemoveAdd, new Rig().Collection.MoveMode);
        }
        finally { DeltaCollection.DefaultMoveMode = old; }
    }

    [Fact]
    public void Update_changes_slot_properties_without_a_collection_event()
    {
        var r = new Rig(null, E("a", 1), Unloaded(), E("c", 1));
        var placeholder = r.Collection[1];
        var changes = new List<string>();
        placeholder.PropertyChanged += (_, e) => changes.Add(e.PropertyName!);
        Assert.False(placeholder.IsLoaded);
        Assert.Equal(-1, placeholder.Kind);

        r.Fake.Delta(o => o.Update(1, E("b", 7)));
        Assert.Empty(r.Events);
        Assert.Same(placeholder, r.Collection[1]);
        Assert.True(placeholder.IsLoaded);
        Assert.Equal(7, placeholder.Kind);
        Assert.Equal("b", placeholder.Key);
        Assert.Contains("IsLoaded", changes);
        Assert.Contains("Kind", changes);

        // loaded -> unloaded
        r.Fake.Delta(o => o.Update(1, Unloaded()));
        Assert.False(placeholder.IsLoaded);
        Assert.Equal(-1, placeholder.Kind);
        Assert.Empty(r.Events);
        r.AssertMatchesModel();
    }

    [Fact]
    public void Slots_are_stable_by_key_across_moves_updates_and_reload()
    {
        var r = new Rig(null, Items("a", "b", "c"));
        var a = r.Collection[0]; var b = r.Collection[1]; var c = r.Collection[2];
        r.Fake.Delta(o => o.Move(0, 2));
        r.Fake.Delta(o => o.Insert(0, E("n")));
        r.Fake.Delta(o => o.Update(1, E("b", 5)));
        Assert.Same(b, r.Collection[1]);
        Assert.Equal(5, b.Kind);
        r.Fake.Reload(new[] { E("c"), E("z"), E("a"), E("b") });
        Assert.Same(c, r.Collection[0]);
        Assert.Same(a, r.Collection[2]);
        Assert.Same(b, r.Collection[3]);
        r.AssertMatchesModel();
    }

    [Fact]
    public void Placeholders_keep_identity_through_edits_and_have_unique_keys()
    {
        var r = new Rig(null, Unloaded(), Unloaded(), E("c"));
        var p0 = r.Collection[0]; var p1 = r.Collection[1];
        Assert.NotNull(p0.Key);
        Assert.NotEqual(p0.Key, p1.Key);
        r.Fake.Delta(o => o.Insert(0, E("n")));
        Assert.Same(p0, r.Collection[1]);
        r.Fake.Delta(o => o.Move(1, 3));
        Assert.Same(p0, r.Collection[3]);
        // mirror is now [n, p1, c, p0]; a reload reuses the placeholder at the same index
        r.Fake.Reload(new[] { E("n"), Unloaded(), E("c"), Unloaded() });
        Assert.Same(p1, r.Collection[1]);
        Assert.Same(p0, r.Collection[3]);
        r.AssertMatchesModel();
    }

    [Fact]
    public void Indexer_and_IList_reads_never_acquire()
    {
        var r = new Rig(null, Items("a", "b"));
        var list = (IList)r.Collection;
        _ = r.Collection[0]; _ = list[1]; _ = list.IndexOf(r.Collection[1]); _ = list.Contains(r.Collection[0]);
        foreach (var _ in r.Collection) { }
        Assert.Equal(0, r.Fake.AcquireCalls);
        Assert.Null(r.Collection[0].Value);
        Assert.Throws<NotSupportedException>(() => list.Add("x"));
        Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
    }

    [Fact]
    public void Failed_exposes_the_error_and_does_not_throw()
    {
        var r = new Rig(null, Items("a"));
        DeltaListException? seen = null;
        r.Collection.Failed += e => seen = e;
        var err = new DeltaListException(DeltaListErrorCode.Exception, "boom");
        r.Fake.Sink.Failed(err);
        Assert.Same(err, seen);
        Assert.Same(err, r.Collection.Error);
        Assert.Contains("Error", r.Props);
    }

    // ---- randomized replay ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(42)]
    public void Random_deltas_replay_to_the_snapshot_in_both_move_modes(int seed)
    {
        foreach (var mode in new[] { MoveMode.Move, MoveMode.RemoveAdd })
        {
            var rnd = new Random(seed);
            var next = 0;
            Entry New() => rnd.Next(4) == 0 ? Unloaded() : E("k" + next++, rnd.Next(3));
            var r = new Rig(mode, Enumerable.Range(0, 10).Select(_ => New()).ToArray());
            var realizedByTest = new List<DeltaSlot>();
            for (var step = 0; step < 300; step++)
            {
                if (rnd.Next(25) == 0)
                {
                    r.Fake.Reload(Enumerable.Range(0, rnd.Next(0, 12)).Select(_ => New()).ToArray());
                }
                else
                {
                    r.Fake.Delta(o =>
                    {
                        for (var n = rnd.Next(1, 5); n > 0; n--)
                        {
                            var count = r.Fake.Model.Count;
                            switch (rnd.Next(4))
                            {
                                case 0:
                                    o.Insert(rnd.Next(count + 1), Enumerable.Range(0, rnd.Next(1, 4)).Select(_ => New()).ToArray());
                                    break;
                                case 1 when count > 0:
                                    var at = rnd.Next(count);
                                    o.Remove(at, rnd.Next(1, Math.Min(3, count - at) + 1));
                                    break;
                                case 2 when count > 1:
                                    o.Move(rnd.Next(count), rnd.Next(count));
                                    break;
                                case 3 when count > 0:
                                    o.Update(rnd.Next(count), New());
                                    break;
                            }
                        }
                    });
                }
                r.AssertMatchesModel();

                // Realize some slots; the live lease count always equals the slots holding a Value.
                if (r.Collection.Count > 0 && rnd.Next(3) == 0) { var s = r.Collection[rnd.Next(r.Collection.Count)]; r.Collection.Realize(s); realizedByTest.Add(s); }
                if (realizedByTest.Count > 0 && r.Collection.Count > 0 && rnd.Next(5) == 0)
                {
                    // container reuse: realize the new slot first, then unrealize the old one
                    var old = realizedByTest[rnd.Next(realizedByTest.Count)];
                    var @new = r.Collection[rnd.Next(r.Collection.Count)];
                    r.Collection.Rebind(old, @new);
                    realizedByTest.Remove(old);
                    realizedByTest.Add(@new);
                }
                if (realizedByTest.Count > 0 && rnd.Next(4) == 0)
                {
                    var s = realizedByTest[rnd.Next(realizedByTest.Count)];
                    realizedByTest.Remove(s);
                    r.Collection.Unrealize(s);
                }
                var expected = realizedByTest.Distinct().Where(s => ((IList)r.Collection).Contains(s) && s.IsLoaded).ToList();
                Assert.Equal(expected.Count, r.Fake.LiveLeases);
                Assert.All(expected, s => Assert.NotNull(s.Value));
                Assert.All(r.Collection.Where(s => !expected.Contains(s)), s => Assert.Null(s.Value));
            }
            r.Collection.Dispose();
            Assert.Equal(0, r.Fake.LiveLeases);
        }
    }

    // ---- leases ---------------------------------------------------------------------------------------------

    [Fact]
    public void Realize_acquires_and_sets_Value_and_Unrealize_releases_and_clears()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0];
        var changes = new List<string>();
        a.PropertyChanged += (_, e) => changes.Add(e.PropertyName!);
        r.Collection.Realize(a);
        Assert.IsType<NativeItem>(a.Value);
        Assert.Equal(1, r.Fake.LiveLeases);
        Assert.Contains("Value", changes);
        r.Collection.Unrealize(a);
        Assert.Null(a.Value);
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void Realize_twice_acquires_once_and_needs_two_unrealizes()
    {
        var r = new Rig(null, Items("a"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        r.Collection.Realize(a);
        Assert.Equal(1, r.Fake.LiveLeases);
        r.Collection.Unrealize(a);
        Assert.NotNull(a.Value);
        r.Collection.Unrealize(a);
        Assert.Null(a.Value);
        r.Collection.Unrealize(a); // extra is a no-op
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void A_realized_slot_keeps_its_lease_through_moves()
    {
        var r = new Rig(null, Items("a", "b", "c"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        var before = r.Fake.Log.Count;
        r.Fake.Delta(o => o.Move(0, 2));
        r.Fake.Delta(o => o.Move(2, 1));
        Assert.NotNull(a.Value);
        Assert.Equal(1, r.Fake.LiveLeases);
        Assert.Equal(before, r.Fake.Log.Count);
    }

    [Fact]
    public void Container_reuse_acquires_the_successor_before_releasing_the_old_lease()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0]; var b = r.Collection[1];
        r.Collection.Realize(a);
        r.Fake.Log.Clear();
        r.Collection.Rebind(a, b);
        Assert.Equal(new[] { "acquire b", "release a" }, r.Fake.Log);
        Assert.Null(a.Value);
        Assert.NotNull(b.Value);
        Assert.Equal(1, r.Fake.LiveLeases);
        r.Collection.Rebind(b, b);
        Assert.Equal(1, r.Fake.LiveLeases);
    }

    [Fact]
    public void Removal_releases_the_lease_and_clears_Value()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        r.Fake.Delta(o => o.Remove(0, 1));
        Assert.Null(a.Value);
        Assert.Equal(0, r.Fake.LiveLeases);
        r.Collection.Unrealize(a); // safe afterwards
        r.Collection.Realize(a);   // a removed slot is not re-leased
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void Reload_keeps_surviving_slots_leased_and_releases_gone_ones()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0]; var b = r.Collection[1];
        r.Collection.Realize(a); r.Collection.Realize(b);
        r.Fake.Log.Clear();
        r.Fake.Reload(Items("b", "c"));
        Assert.Null(a.Value);
        Assert.NotNull(b.Value);
        Assert.Same(b, r.Collection[0]);
        Assert.Equal(1, r.Fake.LiveLeases);
        // successor first, then the old lease; the gone slot is released
        Assert.Equal(new[] { "release a", "acquire b", "release b" }, r.Fake.Log.Where(l => l != "dispose").ToArray());
        r.Collection.Unrealize(b);
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void Reload_successor_is_acquired_before_the_old_lease_is_released()
    {
        var r = new Rig(null, Items("a", "b"));
        r.Collection.Realize(r.Collection[1]);
        r.Fake.Log.Clear();
        r.Fake.Reload(Items("x", "b"));
        Assert.Equal(new[] { "acquire b", "release b" }, r.Fake.Log);
    }

    [Fact]
    public void Reset_with_new_container_realized_before_the_old_one_is_unrealized_keeps_one_lease()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0];
        r.Collection.Realize(a);                       // old container
        r.Fake.Reload(Items("b", "a"));
        r.Collection.Realize(a);                       // new container prepared first
        r.Collection.Unrealize(a);                     // old container recycled late
        Assert.NotNull(a.Value);
        Assert.Equal(1, r.Fake.LiveLeases);
        r.Collection.Unrealize(a);
        Assert.Null(a.Value);
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void Removal_then_late_Unrealize_releases_nothing_twice()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        r.Fake.Delta(o => o.Remove(0, 1));
        Assert.Equal(0, r.Fake.LiveLeases);
        var releases = r.Fake.Log.Count(l => l == "release a");
        r.Collection.Unrealize(a);
        r.Collection.Unrealize(a); // clamped
        Assert.Equal(releases, r.Fake.Log.Count(l => l == "release a"));
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void A_removed_slot_with_a_live_count_reacquires_when_the_same_key_is_reinserted()
    {
        var r = new Rig(null, Items("a", "b"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        r.Fake.Delta(o => o.Remove(0, 1));
        Assert.Null(a.Value);
        r.Fake.Delta(o => o.Insert(1, E("a", 2)));
        Assert.Same(a, r.Collection[1]);
        Assert.NotNull(a.Value);
        Assert.Equal(1, r.Fake.LiveLeases);
        r.Collection.Unrealize(a);
        Assert.Equal(0, r.Fake.LiveLeases);
    }

    [Fact]
    public void Update_of_a_realized_slot_reacquires_successor_first_and_raises_Value()
    {
        var r = new Rig(null, Items("a"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        var first = a.Value;
        var changes = new List<string>();
        a.PropertyChanged += (_, e) => changes.Add(e.PropertyName!);
        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.Update(0, E("a", 2)));
        Assert.Equal(new[] { "acquire a", "release a" }, r.Fake.Log);
        Assert.Contains("Value", changes);
        Assert.NotEqual(first, a.Value); // a different lease, so a different item
        Assert.Equal(1, r.Fake.LiveLeases);
    }

    [Fact]
    public void Dispose_releases_every_lease_and_the_view()
    {
        var r = new Rig(null, Items("a", "b", "c"));
        foreach (var s in r.Collection) r.Collection.Realize(s);
        Assert.Equal(3, r.Fake.LiveLeases);
        r.Collection.Dispose();
        Assert.Equal(0, r.Fake.LiveLeases);
        Assert.True(r.Fake.Disposed);
        r.Collection.Dispose();
        r.Fake.Sink.Insert(0, 0); // late callbacks are ignored
    }

    // ---- soft slots -----------------------------------------------------------------------------------------

    [Fact]
    public void Realizing_an_unloaded_slot_requests_it_and_requests_again_after_each_delta()
    {
        var r = new Rig(null, E("a"), Unloaded(), Unloaded());
        var p = r.Collection[1];
        r.Fake.Log.Clear();
        r.Collection.Realize(p);
        Assert.Equal(new[] { "request 1" }, r.Fake.Log);
        Assert.Null(p.Value);
        Assert.Equal(0, r.Fake.AcquireCalls);

        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.Insert(0, E("n"))); // the placeholder moves to index 2
        Assert.Equal(new[] { "request 2" }, r.Fake.Log);

        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.Update(3, E("z"))); // a different unloaded slot loads: nothing requested for it
        Assert.Equal(new[] { "request 2" }, r.Fake.Log);
    }

    [Fact]
    public void An_update_that_loads_a_realized_slot_acquires_it()
    {
        var r = new Rig(null, E("a"), Unloaded());
        var p = r.Collection[1];
        r.Collection.Realize(p);
        r.Fake.Delta(o => o.Update(1, E("b", 4)));
        Assert.NotNull(p.Value);
        Assert.Equal(1, r.Fake.LiveLeases);
        Assert.DoesNotContain(r.Fake.Log, l => l == "request 1" && r.Fake.Log.LastIndexOf(l) > r.Fake.Log.IndexOf("acquire b"));
    }

    [Fact]
    public void A_realized_slot_that_becomes_unloaded_drops_its_lease_and_requests()
    {
        var r = new Rig(null, E("a"));
        var a = r.Collection[0];
        r.Collection.Realize(a);
        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.Update(0, Unloaded()));
        Assert.Null(a.Value);
        Assert.Equal(0, r.Fake.LiveLeases);
        Assert.Equal(new[] { "release a", "request 0" }, r.Fake.Log);
    }

    [Fact]
    public void RequestVisible_calls_the_view_and_never_acquires()
    {
        var r = new Rig(null, Items("a", "b"));
        r.Collection.RequestVisible(0, 1);
        Assert.Equal(new[] { "visible 0-1" }, r.Fake.Log);
        Assert.Equal(0, r.Fake.AcquireCalls);
    }

    // ---- ViewModelCollection --------------------------------------------------------------------------------

    private sealed class Row : IDisposable
    {
        public Row(int kind, NativeItem item) { Kind = kind; Item = item; }
        public int Kind { get; }
        public NativeItem Item { get; }
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class Rows : ViewModelCollection<Row>
    {
        public Rows(FakeListView fake, List<Row> made)
            : base(sink => { fake.Sink = sink; return fake; }, (kind, item) => { var row = new Row(kind, item); made.Add(row); return row; }) { }
    }

    [Fact]
    public void ViewModelCollection_creates_rows_on_Realize_and_disposes_them()
    {
        var fake = new FakeListView();
        var made = new List<Row>();
        var rows = new Rows(fake, made);
        fake.Reload(new[] { E("a", 3), E("b", 4), E("c", 5), E("d", 6) });

        Assert.Empty(made); // reads never create rows
        _ = rows[0];
        Assert.Empty(made);

        rows.Realize(rows[0]);
        var row = Assert.Single(made);
        Assert.Equal(3, row.Kind);
        Assert.Equal(1000, row.Item.Handle);
        Assert.Same(row, rows[0].Value);

        rows.Unrealize(rows[0]);
        Assert.True(row.Disposed);
        Assert.Null(rows[0].Value);

        // removal
        rows.Realize(rows[1]);
        var bRow = made[^1];
        fake.Delta(o => o.Remove(1, 1));
        Assert.True(bRow.Disposed);

        // update: new row is created before the old one is disposed
        var c = rows[1];
        rows.Realize(c);
        var cOld = made[^1];
        fake.Delta(o => o.Update(1, E("c", 9)));
        var cNew = made[^1];
        Assert.NotSame(cOld, cNew);
        Assert.Equal(9, cNew.Kind);
        Assert.True(cOld.Disposed);
        Assert.False(cNew.Disposed);

        // dispose
        rows.Realize(rows[2]);
        var dRow = made[^1];
        rows.Dispose();
        Assert.True(cNew.Disposed);
        Assert.True(dRow.Disposed);
        Assert.Equal(0, fake.LiveLeases);
    }
}
