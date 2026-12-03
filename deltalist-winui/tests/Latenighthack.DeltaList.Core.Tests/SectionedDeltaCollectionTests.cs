using System.Collections;
using System.Collections.Specialized;
using Xunit;
using static Latenighthack.DeltaList.Tests.FakeSectionedView;

namespace Latenighthack.DeltaList.Tests;

public sealed class SectionedDeltaCollectionTests
{
    private sealed class Rig
    {
        public readonly FakeSectionedView Fake = new();
        public readonly SectionedDeltaCollection Collection;
        public readonly List<NotifyCollectionChangedEventArgs> OuterEvents = new();
        public readonly Dictionary<DeltaSection, List<NotifyCollectionChangedEventArgs>> InnerEvents = new();
        public readonly List<DeltaSection> OuterReplay = new();
        public readonly Dictionary<DeltaSection, List<DeltaSlot>> InnerReplay = new();
        public readonly Dictionary<DeltaSlot, int> Counts = new();
        public readonly HashSet<DeltaSlot> AllSlots = new();

        public Rig(MoveMode? mode = null, params FSection[] initial)
        {
            Collection = new SectionedDeltaCollection(sink => { Fake.Sink = sink; return Fake; });
            if (mode != null) Collection.MoveMode = mode.Value;
            Fake.Reload(initial);
            OuterReplay.AddRange(Collection.Cast<DeltaSection>());
            foreach (var s in Collection) Subscribe(s);
            Collection.CollectionChanged += (_, e) => { OuterEvents.Add(e); ApplyOuter(e); };
            Check();
        }

        private void Subscribe(DeltaSection s)
        {
            if (InnerReplay.ContainsKey(s)) return;
            InnerReplay[s] = s.ToList();
            InnerEvents[s] = new();
            s.CollectionChanged += (_, e) => { InnerEvents[s].Add(e); ApplyInner(s, e); };
        }

        private void ApplyOuter(NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    Assert.Single(e.NewItems!);
                    var added = (DeltaSection)e.NewItems![0]!;
                    OuterReplay.Insert(e.NewStartingIndex, added);
                    Subscribe(added);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    Assert.Single(e.OldItems!);
                    Assert.Same(e.OldItems![0], OuterReplay[e.OldStartingIndex]);
                    OuterReplay.RemoveAt(e.OldStartingIndex);
                    break;
                case NotifyCollectionChangedAction.Move:
                    var item = OuterReplay[e.OldStartingIndex];
                    Assert.Same(e.NewItems![0], item);
                    OuterReplay.RemoveAt(e.OldStartingIndex);
                    OuterReplay.Insert(e.NewStartingIndex, item);
                    break;
                case NotifyCollectionChangedAction.Reset:
                    OuterReplay.Clear();
                    OuterReplay.AddRange(Collection.Cast<DeltaSection>());
                    foreach (var s in OuterReplay) Subscribe(s);
                    break;
                default: throw new Xunit.Sdk.XunitException("unexpected " + e.Action);
            }
        }

        private void ApplyInner(DeltaSection s, NotifyCollectionChangedEventArgs e)
        {
            var list = InnerReplay[s];
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    Assert.Single(e.NewItems!);
                    list.Insert(e.NewStartingIndex, (DeltaSlot)e.NewItems![0]!);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    Assert.Single(e.OldItems!);
                    Assert.Same(e.OldItems![0], list[e.OldStartingIndex]);
                    list.RemoveAt(e.OldStartingIndex);
                    break;
                case NotifyCollectionChangedAction.Move:
                    var item = list[e.OldStartingIndex];
                    Assert.Same(e.NewItems![0], item);
                    list.RemoveAt(e.OldStartingIndex);
                    list.Insert(e.NewStartingIndex, item);
                    break;
                case NotifyCollectionChangedAction.Reset:
                    list.Clear();
                    list.AddRange(s);
                    break;
                default: throw new Xunit.Sdk.XunitException("unexpected " + e.Action);
            }
        }

        public void Realize(DeltaSlot slot)
        {
            Counts[slot] = Counts.GetValueOrDefault(slot) + 1;
            ((DeltaSection)slot.Owner!).Realize(slot);
        }

        public void Unrealize(DeltaSlot slot)
        {
            Counts[slot] = Math.Max(0, Counts.GetValueOrDefault(slot) - 1);
            ((DeltaSection)slot.Owner!).Unrealize(slot);
        }

        public int ExpectedItemLeases()
        {
            var n = 0;
            foreach (var s in Collection)
                foreach (var slot in s)
                    if (Counts.GetValueOrDefault(slot) > 0) n++;
            return n;
        }

        public void Check()
        {
            Assert.Equal(Fake.Model.Count, Collection.Count);
            Assert.Equal(Collection.Cast<DeltaSection>().ToList(), OuterReplay);
            Assert.Equal(Collection.Distinct().Count(), Collection.Count);
            for (var i = 0; i < Fake.Model.Count; i++)
            {
                var m = Fake.Model[i];
                var s = Collection[i];
                Assert.Equal(m.Key, s.Key);
                Assert.Equal(i, ((IList)Collection).IndexOf(s));
                Assert.Same(Collection, s.Collection);
                Assert.Equal(m.HeaderKind, s.Header.Kind);
                Assert.Equal(m.Key, s.Header.Key);
                Assert.Null(s.Header.Owner);
                Assert.Equal(new NativeItem(1000 + m.HeaderVersion), Assert.IsType<NativeItem>(s.Header.Value));
                Assert.Equal(m.Items.Count, s.Count);
                Assert.Equal(s.ToList(), InnerReplay[s]);
                Assert.Equal(s.Distinct().Count(), s.Count);
                for (var j = 0; j < m.Items.Count; j++)
                {
                    var slot = s[j];
                    Assert.Same(s, slot.Owner);
                    Assert.True(slot.IsLoaded);
                    Assert.Equal(m.Items[j].Key, slot.Key);
                    Assert.Equal(m.Items[j].Kind, slot.Kind);
                    Assert.Equal(j, ((IList)s).IndexOf(slot));
                    AllSlots.Add(slot);
                    if (Counts.GetValueOrDefault(slot) > 0) Assert.Equal(new NativeItem(1000 + m.Items[j].Version), Assert.IsType<NativeItem>(slot.Value));
                    else Assert.Null(slot.Value);
                }
            }
            Assert.Equal(Fake.Model.Count, Fake.LiveHeaderLeases);
            Assert.Equal(ExpectedItemLeases(), Fake.LiveItemLeases);
        }
    }

    private static FSection Sec(long key, params string[] items) => S(key, items.Select(k => I(k)).ToArray());
    private static string[] Keys(DeltaSection s) => s.Select(x => x.Key.ToString()!).ToArray();
    private static long[] SecKeys(SectionedDeltaCollection c) => c.Select(s => (long)s.Key).ToArray();

    [Fact]
    public void Initial_reload_populates_sections_and_header_leases()
    {
        var r = new Rig(null, Sec(1, "a", "b"), Sec(2), Sec(3, "c"));
        Assert.Equal(new long[] { 1, 2, 3 }, SecKeys(r.Collection));
        Assert.Equal(new[] { "a", "b" }, Keys(r.Collection[0]));
        Assert.Equal(3, r.Fake.LiveHeaderLeases);
        Assert.Equal(0, r.Fake.LiveItemLeases);
        Assert.Equal(0, r.Fake.AcquireItemCalls);
    }

    [Fact]
    public void Section_insert_and_remove_split_into_single_events()
    {
        var r = new Rig(null, Sec(1, "a"), Sec(4, "d"));
        r.Fake.Delta(o => o.InsertSections(1, Sec(2, "b"), Sec(3, "c")));
        Assert.Equal(new[] { 1, 2 }, r.OuterEvents.Select(e => e.NewStartingIndex));
        r.Check();
        r.OuterEvents.Clear();
        r.Fake.Delta(o => o.RemoveSections(0, 2));
        Assert.Equal(2, r.OuterEvents.Count);
        Assert.All(r.OuterEvents, e => Assert.Equal(0, e.OldStartingIndex));
        Assert.Equal(new long[] { 3, 4 }, SecKeys(r.Collection));
        r.Check();
    }

    [Fact]
    public void Empty_section_keeps_its_header_lease_and_slot_through_emptying_and_refilling()
    {
        // Item deltas never look at MoveMode (only Move does), so one mode covers insert and remove.
        var r = new Rig(null, Sec(1, "a"));

        // (a) a section inserted with 0 items is present, with its header value and lease.
        r.Fake.Delta(o => o.InsertSections(1, Sec(2)));
        var empty = r.Collection[1];
        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, r.OuterEvents.Select(e => e.Action));
        Assert.Equal(1, r.OuterEvents[0].NewStartingIndex);
        Assert.Empty(empty);
        Assert.NotNull(empty.Header.Value);
        Assert.Equal(2, r.Fake.LiveHeaderLeases);
        r.Check();

        // (b) emptying a section: no outer event, single inner Removes, header untouched and not re-acquired.
        r.Fake.Delta(o => o.InsertItems(0, 1, I("b"), I("c")));
        r.Check();
        var section = r.Collection[0];
        var header = section.Header;
        var value = header.Value;
        Assert.NotNull(value);
        r.OuterEvents.Clear();
        r.InnerEvents[section].Clear();
        r.Fake.Log.Clear();
        var props = new List<string?>();
        section.PropertyChanged += (_, e) => props.Add(e.PropertyName);
        var headerProps = new List<string?>();
        header.PropertyChanged += (_, e) => headerProps.Add(e.PropertyName);

        r.Fake.Delta(o => o.RemoveItems(0, 0, 3));

        Assert.Empty(r.OuterEvents);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Remove },
            r.InnerEvents[section].Select(e => e.Action));
        Assert.All(r.InnerEvents[section], e => { Assert.Equal(0, e.OldStartingIndex); Assert.Single(e.OldItems!); });
        Assert.Empty(section);
        Assert.Equal(new[] { "Count", "Item[]", "Count", "Item[]", "Count", "Item[]" }, props);
        Assert.Empty(headerProps);
        Assert.Same(section, r.Collection[0]);
        Assert.Same(header, section.Header);
        Assert.NotNull(header.Value);
        Assert.Equal(value, header.Value);
        Assert.Equal(2, r.Fake.LiveHeaderLeases);
        Assert.DoesNotContain(r.Fake.Log, l => l.Contains("H1"));
        r.Check();

        // (c) refilling: inner Adds, the header stays put, the slot instance is the same, nothing re-acquired.
        r.InnerEvents[section].Clear();
        r.Fake.Delta(o => o.InsertItems(0, 0, I("x"), I("y")));
        Assert.Empty(r.OuterEvents);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Add }, r.InnerEvents[section].Select(e => e.Action));
        Assert.Equal(new[] { 0, 1 }, r.InnerEvents[section].Select(e => e.NewStartingIndex));
        Assert.Same(section, r.Collection[0]);
        Assert.Same(header, section.Header);
        Assert.Equal(value, header.Value);
        Assert.Empty(headerProps);
        Assert.Equal(2, r.Fake.LiveHeaderLeases);
        Assert.DoesNotContain(r.Fake.Log, l => l.Contains("H1"));
        r.Check();

        // (d) removing the empty section releases its header lease.
        r.OuterEvents.Clear();
        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.RemoveSections(1, 1));
        Assert.Equal(NotifyCollectionChangedAction.Remove, Assert.Single(r.OuterEvents).Action);
        Assert.Contains("release H2", r.Fake.Log);
        Assert.Equal(1, r.Fake.LiveHeaderLeases);
        Assert.Null(empty.Header.Value);
        r.Check();
    }

    [Fact]
    public void Section_emptied_by_the_last_item_while_realized_keeps_its_header()
    {
        var r = new Rig(null, Sec(1, "a", "b"));
        var section = r.Collection[0];
        r.Realize(section[0]);
        r.Realize(section[1]);
        r.Fake.Delta(o => o.RemoveItems(0, 0, 2));
        Assert.Empty(section);
        Assert.Equal(0, r.Fake.LiveItemLeases);
        Assert.Equal(1, r.Fake.LiveHeaderLeases);
        Assert.NotNull(section.Header.Value);
        r.Check();
    }

    [Theory]
    [InlineData(MoveMode.Move, 0, 3)]
    [InlineData(MoveMode.Move, 3, 0)]
    [InlineData(MoveMode.RemoveAdd, 0, 3)]
    [InlineData(MoveMode.RemoveAdd, 3, 1)]
    public void Section_move(MoveMode mode, int from, int to)
    {
        var r = new Rig(mode, Sec(1, "a"), Sec(2, "b"), Sec(3, "c"), Sec(4, "d"));
        var moved = r.Collection[from];
        r.Realize(moved[0]);
        r.Fake.Delta(o => o.MoveSection(from, to));
        if (mode == MoveMode.Move) Assert.Equal(NotifyCollectionChangedAction.Move, Assert.Single(r.OuterEvents).Action);
        else Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add }, r.OuterEvents.Select(e => e.Action));
        Assert.Same(moved, r.Collection[to]);
        Assert.Equal(1, r.Fake.LiveItemLeases);
        r.Check();
    }

    [Theory]
    [InlineData(MoveMode.Move)]
    [InlineData(MoveMode.RemoveAdd)]
    public void Item_ops_keep_sections_consistent(MoveMode mode)
    {
        var r = new Rig(mode, Sec(1, "a", "b", "c"), Sec(2, "x", "y"));
        var s0 = r.Collection[0];
        r.Realize(s0[1]);
        r.Fake.Delta(o => o.InsertItems(0, 1, I("n1"), I("n2")));
        Assert.Equal(new[] { 1, 2 }, r.InnerEvents[s0].Select(e => e.NewStartingIndex));
        Assert.Equal(new[] { "a", "n1", "n2", "b", "c" }, Keys(s0));
        r.Check();
        r.Fake.Delta(o => o.MoveItem(0, 3, 0));
        r.Check();
        r.Fake.Delta(o => o.MoveItem(0, 0, 4));
        r.Check();
        r.Fake.Delta(o => o.UpdateItem(0, 3, kind: 5));
        Assert.Equal(5, s0[3].Kind);
        r.Check();
        r.Fake.Delta(o => o.RemoveItems(0, 1, 2));
        r.Check();
        Assert.Empty(r.InnerEvents[r.Collection[1]]);
        Assert.Equal(1, r.Fake.LiveItemLeases);
    }

    [Fact]
    public void Item_update_reacquires_successor_first_and_keeps_the_slot()
    {
        var r = new Rig(null, Sec(1, "a", "b"));
        var slot = r.Collection[0][1];
        r.Realize(slot);
        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.UpdateItem(0, 1));
        Assert.Equal(new[] { "acquire 1/b", "release 1/b" }, r.Fake.Log);
        Assert.Same(slot, r.Collection[0][1]);
        r.Check();
    }

    [Fact]
    public void Section_updated_rereads_header_and_rows_reusing_slots_by_key()
    {
        var r = new Rig(null, Sec(1, "a", "b", "c"), Sec(2, "x"));
        var s = r.Collection[0];
        var a = s[0]; var b = s[1]; var c = s[2];
        r.Realize(b); r.Realize(c);
        r.Fake.Log.Clear();
        r.Fake.Delta(o => o.UpdateSection(0, new List<FItem> { I("c"), I("n"), I("b"), I("d") }, headerKind: 9));
        Assert.Equal(new[] { "c", "n", "b", "d" }, Keys(s));
        Assert.Same(c, s[0]);
        Assert.Same(b, s[2]);
        Assert.Equal(9, s.Header.Kind);
        Assert.Equal(NotifyCollectionChangedAction.Reset, Assert.Single(r.InnerEvents[s]).Action);
        Assert.Empty(r.InnerEvents[r.Collection[1]]);
        Assert.Equal(NotifyCollectionChangedAction.Reset, r.InnerEvents[s][0].Action);
        // header successor first, then the survivors; the dropped slot "a" is not leased
        Assert.Equal("acquire H1", r.Fake.Log[0]);
        Assert.Equal("release H1", r.Fake.Log[1]);
        Assert.Equal(new[] { "acquire 1/b", "release 1/b", "acquire 1/c", "release 1/c" }.OrderBy(x => x), r.Fake.Log.Skip(2).OrderBy(x => x));
        Assert.Equal(2, r.Fake.LiveItemLeases);
        Assert.False(((IList)s).Contains(a));
        r.Check();
    }

    [Fact]
    public void Section_updated_that_extends_the_prefix_makes_new_rows()
    {
        var r = new Rig(null, Sec(1, "a", "b"));
        var s = r.Collection[0];
        var a = s[0];
        r.Fake.Delta(o => o.UpdateSection(0, new List<FItem> { I("a"), I("b"), I("c"), I("d") }));
        Assert.Equal(4, s.Count);
        Assert.Same(a, s[0]);
        r.Check();
    }

    [Fact]
    public void Reload_reuses_sections_and_slots_by_key_and_releases_the_rest()
    {
        var r = new Rig(null, Sec(1, "a", "b"), Sec(2, "x"), Sec(3, "q"));
        var s1 = r.Collection[0]; var s2 = r.Collection[1]; var s3 = r.Collection[2];
        var b = s1[1];
        r.Realize(b); r.Realize(s3[0]);
        r.Fake.Log.Clear();
        r.Fake.Reload(new[] { Sec(2, "x", "z"), Sec(5), Sec(1, "b") });
        Assert.Equal(NotifyCollectionChangedAction.Reset, r.OuterEvents.Last().Action);
        Assert.Same(s2, r.Collection[0]);
        Assert.Same(s1, r.Collection[2]);
        Assert.NotSame(s3, r.Collection[1]);
        Assert.Same(b, s1[0]);
        Assert.Equal(1, r.Fake.LiveItemLeases); // b survives; s3's item was released
        Assert.Equal(3, r.Fake.LiveHeaderLeases);
        r.Check();
        // The survivor's successor was acquired before the old lease was released.
        var ia = r.Fake.Log.IndexOf("acquire 1/b");
        var ir = r.Fake.Log.IndexOf("release 1/b");
        Assert.True(ia >= 0 && ia < ir);
        // Reload before the outer Reset
        Assert.Equal(NotifyCollectionChangedAction.Reset, r.OuterEvents.Count == 1 ? r.OuterEvents[0].Action : r.OuterEvents.Last().Action);
    }

    [Fact]
    public void Header_leases_are_held_while_a_section_exists_and_released_when_it_leaves()
    {
        var r = new Rig(null, Sec(1, "a"), Sec(2, "b"), Sec(3, "c"));
        Assert.Equal(3, r.Fake.LiveHeaderLeases);
        r.Fake.Delta(o => o.RemoveSections(1, 1));
        Assert.Equal(2, r.Fake.LiveHeaderLeases);
        r.Fake.Reload(new[] { Sec(1, "a") });
        Assert.Equal(1, r.Fake.LiveHeaderLeases);
        r.Fake.Delta(o => o.InsertSections(0, Sec(9)));
        Assert.Equal(2, r.Fake.LiveHeaderLeases);
        r.Check();
        r.Realize(r.Collection[1][0]);
        r.Collection.Dispose();
        Assert.Equal(0, r.Fake.LiveHeaderLeases);
        Assert.Equal(0, r.Fake.LiveItemLeases);
        Assert.True(r.Fake.Disposed);
    }

    [Fact]
    public void Removed_section_releases_item_leases_and_late_unrealize_is_harmless()
    {
        var r = new Rig(null, Sec(1, "a", "b"), Sec(2, "c"));
        var gone = r.Collection[0];
        var slot = gone[0];
        r.Realize(slot);
        r.Fake.Delta(o => o.RemoveSections(0, 1));
        Assert.Equal(0, r.Fake.LiveItemLeases);
        Assert.Null(slot.Value);
        gone.Realize(slot); // count 2, still no lease
        Assert.Equal(0, r.Fake.LiveItemLeases);
        r.Unrealize(slot); r.Unrealize(slot); r.Unrealize(slot);
        r.Check();
    }

    [Fact]
    public void Realize_is_a_refcount_and_removal_keeps_it()
    {
        var r = new Rig(null, Sec(1, "a", "b"));
        var s = r.Collection[0];
        var a = s[0];
        r.Realize(a); r.Realize(a);
        Assert.Equal(1, r.Fake.AcquireItemCalls);
        r.Unrealize(a);
        Assert.Equal(1, r.Fake.LiveItemLeases);
        r.Fake.Delta(o => o.RemoveItems(0, 0, 1));
        Assert.Equal(0, r.Fake.LiveItemLeases);
        r.Fake.Delta(o => o.InsertItems(0, 0, I("a")));
        Assert.Same(a, s[0]); // the removed slot with a count is re-attached by key
        Assert.Equal(1, r.Fake.LiveItemLeases);
        r.Unrealize(a);
        Assert.Equal(0, r.Fake.LiveItemLeases);
        r.Check();
    }

    [Fact]
    public void Realize_on_a_header_slot_or_foreign_slot_is_ignored()
    {
        var r = new Rig(null, Sec(1, "a"), Sec(2, "b"));
        r.Collection[0].Realize(r.Collection[0].Header);
        r.Collection[0].Realize(r.Collection[1][0]);
        Assert.Equal(0, r.Fake.LiveItemLeases);
        Assert.Equal(0, r.Fake.AcquireItemCalls);
    }

    [Fact]
    public void Section_RequestVisible_requests_the_next_page_only_at_the_end_and_never_acquires()
    {
        var r = new Rig(null, Sec(1, "a", "b", "c"), Sec(2, "x"));
        var s = r.Collection[0];
        s.RequestVisible(0, 1);
        Assert.Empty(r.Fake.Requests);
        s.RequestVisible(0, 2);
        Assert.Equal(new[] { "request 0,3" }, r.Fake.Requests);
        r.Collection[1].RequestVisible(0, 5);
        Assert.Equal(new[] { "request 0,3", "request 1,1" }, r.Fake.Requests);
        Assert.Equal(0, r.Fake.AcquireItemCalls);
        Assert.Equal(0, r.Fake.LiveItemLeases);
        IDeltaRealizer realizer = s;
        Assert.Equal(3, realizer.Count);
        Assert.Equal(1, realizer.IndexOf(s[1]));
        Assert.Equal(-1, realizer.IndexOf(r.Collection[1][0]));
    }

    [Fact]
    public void Empty_section_RequestVisible_requests_position_zero()
    {
        var r = new Rig(null, Sec(1));
        r.Collection[0].RequestVisible(0, 0);
        Assert.Equal(new[] { "request 0,0" }, r.Fake.Requests);
    }

    [Fact]
    public void Slot_owner_is_the_section_and_a_flat_slot_owner_is_its_collection()
    {
        var r = new Rig(null, Sec(1, "a"));
        Assert.Same(r.Collection[0], r.Collection[0][0].Owner);
        Assert.Null(r.Collection[0].Header.Owner);
        var fake = new FakeListView();
        var flat = new DeltaCollection(sink => { fake.Sink = sink; return fake; });
        fake.Reload(new[] { FakeListView.E("a"), FakeListView.Unloaded() });
        Assert.Same(flat, flat[0].Owner);
        Assert.Same(flat, flat[1].Owner);
        IDeltaRealizer realizer = flat;
        Assert.Equal(1, realizer.IndexOf(flat[1]));
    }

    [Fact]
    public void Created_values_use_the_virtual_pair_and_are_released()
    {
        var fake = new FakeSectionedView();
        var c = new Values(sink => { fake.Sink = sink; return fake; });
        fake.Reload(new[] { Sec(1, "a") });
        Assert.Equal(new[] { "H7" }, c.Created);
        c[0].Realize(c[0][0]);
        Assert.Equal(new[] { "H7", "V0" }, c.Created);
        c.Dispose();
        Assert.Equal(new[] { "H7", "V0" }.OrderBy(x => x), c.Released.OrderBy(x => x));
    }

    private sealed class Values : SectionedDeltaCollection
    {
        public readonly List<string> Created = new();
        public readonly List<string> Released = new();
        public Values(Func<ISectionedViewSink, ISectionedView> f) : base(f) { }
        protected override object? CreateHeaderValue(int kind, NativeItem item) { Created.Add("H" + kind); return "H" + kind + "#" + Created.Count; }
        protected override object? CreateValue(int kind, NativeItem item) { Created.Add("V" + kind); return "V" + kind + "#" + Created.Count; }
        protected override void ReleaseValue(object? value) => Released.Add(((string)value!).Split('#')[0]);
    }

    [Fact]
    public void Failure_is_reported()
    {
        var r = new Rig(null, Sec(1));
        DeltaListException? seen = null;
        r.Collection.Failed += e => seen = e;
        var ex = new DeltaListException(DeltaListErrorCode.InvalidArgument, "boom");
        r.Fake.Sink.Failed(ex);
        Assert.Same(ex, seen);
        Assert.Same(ex, r.Collection.Error);
    }

    // ---- randomized -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, MoveMode.Move)]
    [InlineData(2, MoveMode.RemoveAdd)]
    [InlineData(3, MoveMode.Move)]
    [InlineData(4, MoveMode.RemoveAdd)]
    [InlineData(5, MoveMode.Move)]
    [InlineData(6, MoveMode.RemoveAdd)]
    public void Randomized_deltas_with_interleaved_realization(int seed, MoveMode mode)
    {
        var rng = new Random(seed);
        var nextKey = 0;
        string NewItemKey() => "i" + nextKey++;
        FItem NewItem() => I(NewItemKey(), rng.Next(3));
        FSection NewSection() => S(1000 + nextKey++, Enumerable.Range(0, rng.Next(0, 5)).Select(_ => NewItem()).ToArray());
        var r = new Rig(mode, Enumerable.Range(0, 3).Select(_ => NewSection()).ToArray());
        var m = r.Fake.Model;

        for (var step = 0; step < 400; step++)
        {
            switch (rng.Next(10))
            {
                case 0:
                    r.Fake.Delta(o => o.InsertSections(rng.Next(m.Count + 1), Enumerable.Range(0, rng.Next(1, 3)).Select(_ => NewSection()).ToArray()));
                    break;
                case 1 when m.Count > 0:
                    {
                        var i = rng.Next(m.Count);
                        r.Fake.Delta(o => o.RemoveSections(i, Math.Min(rng.Next(1, 3), m.Count - i)));
                        break;
                    }
                case 2 when m.Count > 1:
                    r.Fake.Delta(o => o.MoveSection(rng.Next(m.Count), rng.Next(m.Count)));
                    break;
                case 3 when m.Count > 0:
                    {
                        var i = rng.Next(m.Count);
                        List<FItem>? rows = null;
                        if (rng.Next(2) == 0)
                        {
                            rows = m[i].Items.Where(_ => rng.Next(4) != 0).ToList();
                            foreach (var it in rows) if (rng.Next(3) == 0) it.Version++;
                            for (var k = rng.Next(3); k > 0; k--) rows.Insert(rng.Next(rows.Count + 1), NewItem());
                            rows = rows.OrderBy(_ => rng.Next(3) == 0 ? rng.Next() : 0).ToList();
                        }
                        r.Fake.Delta(o => o.UpdateSection(i, rows, rng.Next(3) == 0 ? rng.Next(5) : null));
                        break;
                    }
                case 4 when m.Count > 0:
                    {
                        var i = rng.Next(m.Count);
                        r.Fake.Delta(o => o.InsertItems(i, rng.Next(m[i].Items.Count + 1), Enumerable.Range(0, rng.Next(1, 4)).Select(_ => NewItem()).ToArray()));
                        break;
                    }
                case 5:
                    {
                        var i = rng.Next(Math.Max(1, m.Count));
                        if (m.Count == 0 || m[i].Items.Count == 0) break;
                        var at = rng.Next(m[i].Items.Count);
                        r.Fake.Delta(o => o.RemoveItems(i, at, Math.Min(rng.Next(1, 3), m[i].Items.Count - at)));
                        break;
                    }
                case 6:
                    {
                        var i = rng.Next(Math.Max(1, m.Count));
                        if (m.Count == 0 || m[i].Items.Count < 2) break;
                        r.Fake.Delta(o => o.MoveItem(i, rng.Next(m[i].Items.Count), rng.Next(m[i].Items.Count)));
                        break;
                    }
                case 7:
                    {
                        var i = rng.Next(Math.Max(1, m.Count));
                        if (m.Count == 0 || m[i].Items.Count == 0) break;
                        r.Fake.Delta(o => o.UpdateItem(i, rng.Next(m[i].Items.Count)));
                        break;
                    }
                case 8:
                    {
                        var next = m.Where(_ => rng.Next(3) != 0).ToList();
                        foreach (var s in next)
                        {
                            s.HeaderVersion++;
                            if (rng.Next(2) == 0) s.Items = s.Items.Where(_ => rng.Next(4) != 0).ToList();
                            if (rng.Next(2) == 0) s.Items.Add(NewItem());
                        }
                        for (var k = rng.Next(3); k > 0; k--) next.Insert(rng.Next(next.Count + 1), NewSection());
                        r.Fake.Reload(next.OrderBy(_ => rng.Next(3) == 0 ? rng.Next() : 0).ToList());
                        break;
                    }
            }

            for (var k = rng.Next(4); k > 0; k--)
            {
                if (rng.Next(3) != 0 && r.AllSlots.Count > 0)
                {
                    var slot = r.AllSlots.ElementAt(rng.Next(r.AllSlots.Count));
                    r.Realize(slot);
                }
                else
                {
                    var held = r.Counts.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
                    if (held.Count > 0) r.Unrealize(held[rng.Next(held.Count)]);
                }
            }
            r.Check();
        }

        r.Collection.Dispose();
        Assert.Equal(0, r.Fake.LiveHeaderLeases);
        Assert.Equal(0, r.Fake.LiveItemLeases);
    }
}
