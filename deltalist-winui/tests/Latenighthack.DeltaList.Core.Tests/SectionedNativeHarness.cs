using System.Collections.Specialized;
using Xunit;
using static Latenighthack.DeltaList.Tests.DemoTestNative;

namespace Latenighthack.DeltaList.Tests;

/// <summary>
/// A SectionedDeltaCollection over a real scripted sectioned list. Section and item keys across the ABI are
/// SectionedStableIds ids, not the int64 names given to the dltest_ functions, so the harness learns the id of every
/// name the first time it sees it and from then on requires it to stay the same (and unique). It replays the outer
/// events and every section's own events onto plain lists and checks them against the collection after every delta.
/// </summary>
internal sealed class SectionedHarness : IDisposable
{
    public sealed class Sec
    {
        public long Name;
        public List<long> Items = new();
        /// <summary>The contiguous loaded prefix the host sees.</summary>
        public int Visible;
    }

    public readonly nint Ctl;
    public readonly NativeSectionedList Source;
    public readonly SectionedDeltaCollection C;
    public readonly List<Sec> Model = new();
    public readonly List<string> OuterEvents = new();
    public readonly Dictionary<DeltaSection, List<string>> InnerEvents = new();
    private readonly List<DeltaSection> _outerReplay = new();
    private readonly Dictionary<DeltaSection, List<DeltaSlot>> _innerReplay = new();
    private Dictionary<long, object> _sectionIds = new();
    private Dictionary<(long, long), object> _itemIds = new();
    private int _eventCount;
    private int _synced;

    public SectionedHarness(nint ctl, nint list, MoveMode mode)
    {
        Ui.Thread.Drain();
        Ctl = ctl;
        Source = NativeSectionedList.FromOwnedHandle(list);
        C = new SectionedDeltaCollection(Source) { MoveMode = mode };
        C.CollectionChanged += OnOuter;
        NativeTest.Wait(() => _eventCount > 0, "the initial reload");
        _synced = _eventCount;
        Verify();
    }

    public static SectionedHarness New(MoveMode mode)
    {
        var (c, l) = SectionedNew();
        return new SectionedHarness(c, l, mode);
    }

    /// <summary>The native item lease count of this controller's list (dltest_ctl_live_leases).</summary>
    public long Live => dltest_ctl_live_leases(Ctl);
    public string[] TakeOuter() { var r = OuterEvents.ToArray(); OuterEvents.Clear(); return r; }
    public string[] TakeInner(DeltaSection s) { var l = InnerEvents[s]; var r = l.ToArray(); l.Clear(); return r; }

    private void Hook(DeltaSection s)
    {
        if (_innerReplay.ContainsKey(s)) return;
        _innerReplay[s] = s.ToList();
        InnerEvents[s] = new List<string>();
        s.CollectionChanged += (_, e) => OnInner(s, e);
    }

    private void OnOuter(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _eventCount++;
        OuterEvents.Add(NativeTest.Describe(e));
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                var added = (DeltaSection)e.NewItems![0]!;
                _outerReplay.Insert(e.NewStartingIndex, added);
                Hook(added);
                break;
            case NotifyCollectionChangedAction.Remove:
                Assert.Same(e.OldItems![0], _outerReplay[e.OldStartingIndex]);
                _outerReplay.RemoveAt(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Move:
                Assert.Same(e.NewItems![0], _outerReplay[e.OldStartingIndex]);
                var moved = _outerReplay[e.OldStartingIndex];
                _outerReplay.RemoveAt(e.OldStartingIndex);
                _outerReplay.Insert(e.NewStartingIndex, moved);
                break;
            case NotifyCollectionChangedAction.Reset:
                _outerReplay.Clear();
                _outerReplay.AddRange(C);
                foreach (var s in C) Hook(s);
                break;
            default: throw new InvalidOperationException(e.Action.ToString());
        }
    }

    private void OnInner(DeltaSection s, NotifyCollectionChangedEventArgs e)
    {
        _eventCount++;
        InnerEvents[s].Add(NativeTest.Describe(e));
        var replay = _innerReplay[s];
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                replay.Insert(e.NewStartingIndex, (DeltaSlot)e.NewItems![0]!);
                break;
            case NotifyCollectionChangedAction.Remove:
                Assert.Same(e.OldItems![0], replay[e.OldStartingIndex]);
                replay.RemoveAt(e.OldStartingIndex);
                break;
            case NotifyCollectionChangedAction.Move:
                Assert.Same(e.NewItems![0], replay[e.OldStartingIndex]);
                var moved = replay[e.OldStartingIndex];
                replay.RemoveAt(e.OldStartingIndex);
                replay.Insert(e.NewStartingIndex, moved);
                break;
            case NotifyCollectionChangedAction.Reset:
                replay.Clear();
                replay.AddRange(s);
                break;
            default: throw new InvalidOperationException(e.Action.ToString());
        }
    }

    public int ExpectedLeases() => C.Sum(s => s.Count(i => i.RealizeCount > 0 && i.IsLoaded));

    /// <summary>Asserts everything; learned ids are committed only when the whole check passed.</summary>
    public void Verify()
    {
        var sectionIds = new Dictionary<long, object>(_sectionIds);
        var itemIds = new Dictionary<(long, long), object>(_itemIds);

        Assert.Equal(Model.Count, C.Count);
        Assert.Equal(C.Count, _outerReplay.Count);
        for (var i = 0; i < C.Count; i++)
        {
            var section = C[i];
            var m = Model[i];
            Assert.Same(section, _outerReplay[i]);
            LearnOrCheck(sectionIds, m.Name, section.Key, sectionIds.Where(kv => kv.Key != m.Name).Select(kv => kv.Value), $"section {m.Name}");
            Assert.NotNull(section.Header.Value); // the collection holds every present section's header lease
            Assert.True(HeaderLeaseHeld(section), $"section {m.Name}: header lease held");
            Assert.Equal(0, section.Header.Kind);
            Assert.Equal(m.Visible, section.Count);
            Assert.True(_innerReplay.ContainsKey(section), "an unhooked section");
            var replay = _innerReplay[section];
            Assert.Equal(section.Count, replay.Count);
            for (var j = 0; j < section.Count; j++)
            {
                Assert.Same(section[j], replay[j]);
                Assert.True(section[j].IsLoaded);
                Assert.Equal(0, section[j].Kind);
                Assert.Same(section, section[j].Owner);
                var name = m.Items[j];
                var key = (m.Name, name);
                LearnOrCheck(itemIds, key, section[j].Key, itemIds.Where(kv => kv.Key.Item1 == m.Name && kv.Key.Item2 != name).Select(kv => kv.Value), $"item {name} of section {m.Name}");
            }
        }
        Assert.Equal(ExpectedLeases(), Live);
        _sectionIds = sectionIds;
        _itemIds = itemIds;
    }

    /// <summary>The section's header lease through Core internals (dltest_live_leases does not count headers).</summary>
    public static bool HeaderLeaseHeld(DeltaSection section) => section.Header.Lease is NativeLease { IsHeld: true };

    private static void LearnOrCheck<TK>(Dictionary<TK, object> ids, TK name, object actual, IEnumerable<object> others, string what) where TK : notnull
    {
        if (ids.TryGetValue(name, out var known)) Assert.True(Equals(known, actual), $"{what}: id changed from {known} to {actual}");
        else
        {
            Assert.DoesNotContain(actual, others);
            ids[name] = actual;
        }
    }

    public void Sync()
    {
        Exception? last = null;
        var ok = Ui.PumpUntil(() =>
        {
            if (_eventCount <= _synced) return false;
            try { Verify(); return true; }
            catch (Xunit.Sdk.XunitException e) { last = e; return false; }
        }, TimeSpan.FromSeconds(10));
        if (!ok) throw new Xunit.Sdk.XunitException("Timed out waiting for a sectioned delta: " + (last?.Message ?? "no event"));
        _synced = _eventCount;
    }

    public void Settle() { Ui.Thread.Settle(); Verify(); }

    // ---- Scripted operations (indexes are positions right now) -----------------------------------------------

    public void InsertSection(int index, long name, params long[] items)
    {
        Model.Insert(index, new Sec { Name = name, Items = items.ToList(), Visible = items.Length });
        SectionsInsert(Ctl, index, name, items);
        Sync();
    }

    public void InsertPagedSection(int index, long name, long[] items, int loaded)
    {
        Model.Insert(index, new Sec { Name = name, Items = items.ToList(), Visible = loaded });
        SectionsInsertPaged(Ctl, index, name, items, loaded);
        Sync();
    }

    public void RemoveSections(int index, int count)
    {
        Model.RemoveRange(index, count);
        Check(dltest_sections_remove(Ctl, index, count), "sections_remove");
        Sync();
    }

    public void MoveSection(int from, int to)
    {
        var s = Model[from]; Model.RemoveAt(from); Model.Insert(to, s);
        Check(dltest_sections_move(Ctl, from, to), "sections_move");
        Sync();
    }

    public void UpdateHeader(int section)
    {
        Check(dltest_section_header_update(Ctl, section), "header_update");
        Sync();
    }

    public void InsertItems(int section, int index, params long[] items)
    {
        var s = Model[section]; s.Items.InsertRange(index, items); s.Visible += items.Length;
        SectionItemsInsert(Ctl, section, index, items);
        Sync();
    }

    public void RemoveItems(int section, int index, int n)
    {
        var s = Model[section]; s.Items.RemoveRange(index, n); s.Visible -= n;
        Check(dltest_section_items_remove(Ctl, section, index, n), "items_remove");
        Sync();
    }

    /// <summary>`to` is the index of the first moved item after the block left `from`; forward or backward.</summary>
    public void MoveItems(int section, int from, int count, int to)
    {
        Assert.InRange(to, 0, Model[section].Items.Count - count);
        var s = Model[section]; var chunk = s.Items.GetRange(from, count); s.Items.RemoveRange(from, count); s.Items.InsertRange(to, chunk);
        Check(dltest_section_items_move(Ctl, section, from, count, to), "items_move");
        Sync();
    }

    public void UpdateItemNoWait(int section, int index) => Check(dltest_section_items_update(Ctl, section, index), "items_update");

    /// <summary>
    /// A Reload re-mints the SectionedStableIds of the items (observed: the ids of unchanged items change), so the
    /// learned item ids are forgotten; section ids are kept and still checked.
    /// </summary>
    public void Reload()
    {
        _itemIds = new Dictionary<(long, long), object>();
        Check(dltest_sectioned_reload(Ctl), "sectioned_reload");
        Sync();
    }

    public void Realize(int section, int index) => C[section].Realize(C[section][index]);
    public void Unrealize(int section, int index) => C[section].Unrealize(C[section][index]);

    public void Dispose()
    {
        C.Dispose();
        Source.Dispose();
        dltest_ctl_release(Ctl);
    }
}
