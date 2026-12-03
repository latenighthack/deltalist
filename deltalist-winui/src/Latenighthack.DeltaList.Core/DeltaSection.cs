using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>
/// One section of a <see cref="SectionedDeltaCollection"/>: a header slot plus an observable list of the section's
/// contiguous loaded prefix. Item slots are always loaded; they follow the lease rules of <see cref="DeltaCollection"/>
/// (a pure refcount owned by the binding; a lease is held iff count above 0 and the slot is present). The header lease
/// is held by the collection for as long as the section exists. The section object is reused across a reload when its
/// key survives.
/// </summary>
public sealed class DeltaSection : IDeltaRealizer, IList, IEnumerable<DeltaSlot>, INotifyCollectionChanged, INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs CountArgs = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerArgs = new("Item[]");

    private readonly List<DeltaSlot> _slots = new();
    private readonly Dictionary<object, DeltaSlot> _byKey = new();
    private readonly HashSet<DeltaSlot> _realized = new();
    private readonly Dictionary<object, DeltaSlot> _removed = new();

    internal DeltaSection(SectionedDeltaCollection collection, object key, int headerKind)
    {
        Collection = collection;
        Key = key;
        Header = new DeltaSlot(key, headerKind, true, true, null);
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The collection this section belongs to.</summary>
    public SectionedDeltaCollection Collection { get; }

    /// <summary>The section key (a long).</summary>
    public object Key { get; }

    /// <summary>The header slot. Its lease is held by the collection while the section exists; Owner is null.</summary>
    public DeltaSlot Header { get; }

    internal bool Attached { get; set; } = true;
    internal int IndexHint { get; set; }

    public int Count => _slots.Count;
    public DeltaSlot this[int index] => _slots[index];

    public int IndexOf(DeltaSlot slot)
    {
        if (slot == null) return -1;
        var hint = slot.IndexHint;
        if (hint >= 0 && hint < _slots.Count && ReferenceEquals(_slots[hint], slot)) return hint;
        var index = _slots.IndexOf(slot);
        if (index >= 0) slot.IndexHint = index;
        return index;
    }

    /// <summary>
    /// Asks the source for the next page when the end of the section is on screen (<paramref name="last"/> at or past
    /// the last row): dl_sview_request_item(section, Count). Never acquires.
    /// </summary>
    public void RequestVisible(int first, int last)
    {
        if (Collection.IsDisposed || !Attached) return;
        if (last < Count - 1) return;
        var si = Collection.IndexOfSection(this);
        if (si < 0) return;
        Collection.View.RequestItem(si, Count);
    }

    // ---- Leases ---------------------------------------------------------------------------------------------

    public void Realize(DeltaSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (Collection.IsDisposed || !ReferenceEquals(slot.Owner, this)) return;
        if (slot.RealizeCount++ > 0) return;
        _realized.Add(slot);
        if (!slot.InCollection)
        {
            if (slot.HasKey) _removed[slot.Key] = slot;
            return;
        }
        var index = IndexOf(slot);
        if (index >= 0) Reacquire(slot, index);
    }

    public void Unrealize(DeltaSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (!ReferenceEquals(slot.Owner, this) || slot.RealizeCount == 0) return;
        if (--slot.RealizeCount > 0) return;
        _realized.Remove(slot);
        if (!slot.InCollection && slot.HasKey && _removed.TryGetValue(slot.Key, out var r) && ReferenceEquals(r, slot)) _removed.Remove(slot.Key);
        DropLease(slot);
    }

    /// <summary>A container moves from <paramref name="old"/> to <paramref name="new"/>: the new lease is acquired first.</summary>
    public void Rebind(DeltaSlot? old, DeltaSlot? @new)
    {
        if (ReferenceEquals(old, @new)) return;
        if (@new != null) Realize(@new);
        if (old != null) Unrealize(old);
    }

    private void Reacquire(DeltaSlot slot, int index)
    {
        var si = Collection.IndexOfSection(this);
        if (si < 0 || !Attached) return;
        var lease = Collection.View.AcquireItem(si, index);
        if (lease == null) { DropLease(slot); return; }
        object? value;
        try { value = Collection.MakeValue(slot.Kind, lease.Item); }
        catch (Exception e)
        {
            lease.Dispose();
            DeltaCollection.ReportUnhandled(e);
            return;
        }
        var oldLease = slot.Lease;
        var oldValue = slot.RawValue;
        slot.Lease = lease;
        slot.SetValue(value);
        oldLease?.Dispose(); // the successor is held first
        if (!ReferenceEquals(oldValue, value)) Collection.FreeValue(oldValue);
    }

    private void DropLease(DeltaSlot slot)
    {
        var lease = slot.Lease;
        var value = slot.RawValue;
        slot.Lease = null;
        if (lease == null && value == null) return;
        if (value != null) slot.SetValue(null);
        lease?.Dispose();
        Collection.FreeValue(value);
    }

    private void Detach(DeltaSlot slot)
    {
        slot.InCollection = false;
        if (slot.HasKey && _byKey.TryGetValue(slot.Key, out var cached) && ReferenceEquals(cached, slot)) _byKey.Remove(slot.Key);
        DropLease(slot);
        if (slot.RealizeCount > 0 && slot.HasKey) _removed[slot.Key] = slot;
    }

    private DeltaSlot? TakeRemoved(object key)
    {
        if (!_removed.Remove(key, out var slot)) return null;
        slot.InCollection = true;
        return slot;
    }

    /// <summary>The section leaves the collection: every item lease is released; counts are kept.</summary>
    internal void Leave()
    {
        Attached = false;
        foreach (var s in _slots) { s.InCollection = false; DropLease(s); }
        foreach (var s in _realized.ToArray()) DropLease(s);
    }

    /// <summary>Dispose: releases everything and zeroes the counts.</summary>
    internal void ReleaseAll()
    {
        Attached = false;
        foreach (var s in _realized.ToArray()) { s.RealizeCount = 0; DropLease(s); }
        foreach (var s in _slots) DropLease(s);
        _realized.Clear();
        _removed.Clear();
    }

    // ---- Reading rows ---------------------------------------------------------------------------------------

    private DeltaSlot ReadSlot(int si, int index)
    {
        var view = Collection.View;
        var kind = view.ItemKind(si, index);
        var key = kind >= 0 ? view.ItemKey(si, index) : null;
        if (kind < 0 || key == null) return new DeltaSlot(new object(), -1, false, false, this);
        var slot = TakeRemoved(key);
        if (slot != null) { slot.SetKind(kind); slot.SetLoaded(true); }
        else slot = new DeltaSlot(key, kind, true, true, this);
        _byKey[key] = slot;
        return slot;
    }

    /// <summary>Initial load of a new section (no events).</summary>
    internal void LoadInitial(int si)
    {
        var count = (int)Collection.View.ItemCount(si);
        for (var i = 0; i < count; i++)
        {
            var slot = ReadSlot(si, i);
            slot.IndexHint = i;
            _slots.Add(slot);
        }
    }

    /// <summary>Re-reads every row, reusing slots by key, and settles leases successor-first. Raises Reset when asked.</summary>
    internal void Reread(int si, bool raiseReset)
    {
        var view = Collection.View;
        var count = (int)view.ItemCount(si);
        var old = _slots.ToArray();
        var oldByKey = new Dictionary<object, DeltaSlot>(_byKey);
        _slots.Clear();
        _byKey.Clear();
        for (var i = 0; i < count; i++)
        {
            var kind = view.ItemKind(si, i);
            var key = kind >= 0 ? view.ItemKey(si, i) : null;
            DeltaSlot slot;
            if (kind < 0 || key == null) slot = new DeltaSlot(new object(), -1, false, false, this);
            else if (_byKey.ContainsKey(key)) slot = new DeltaSlot(key, kind, true, true, this);
            else
            {
                if (!oldByKey.TryGetValue(key, out var reused)) reused = TakeRemoved(key);
                if (reused != null) { slot = reused; slot.SetKind(kind); slot.SetLoaded(true); }
                else slot = new DeltaSlot(key, kind, true, true, this);
                _byKey[key] = slot;
            }
            slot.InCollection = true;
            slot.IndexHint = i;
            _slots.Add(slot);
        }
        var kept = new HashSet<DeltaSlot>(_slots);
        foreach (var s in old) if (!kept.Contains(s)) Detach(s);
        foreach (var slot in _realized.ToArray())
        {
            if (!slot.InCollection) continue;
            var index = IndexOf(slot);
            if (index < 0) continue;
            if (slot.IsLoaded) Reacquire(slot, index); else DropLease(slot);
        }
        if (raiseReset)
        {
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            PropertyChanged?.Invoke(this, CountArgs);
            PropertyChanged?.Invoke(this, IndexerArgs);
        }
    }

    // ---- Item deltas (running coordinates within this section) ---------------------------------------------

    internal void OnItems(int si, DlItemsOp op, long a, long b)
    {
        switch (op)
        {
            case DlItemsOp.Insert: Insert(si, (int)a, (int)b); break;
            case DlItemsOp.Remove: Remove((int)a, (int)b); break;
            case DlItemsOp.Move: Move((int)a, (int)b); break;
            case DlItemsOp.Update: Update(si, (int)a, (int)b); break;
        }
    }

    private void Insert(int si, int index, int count)
    {
        var slots = new DeltaSlot[count];
        for (var k = 0; k < count; k++) slots[k] = ReadSlot(si, index + k);
        for (var k = 0; k < count; k++)
        {
            var at = index + k;
            slots[k].IndexHint = at;
            slots[k].InCollection = true;
            _slots.Insert(at, slots[k]);
            if (slots[k].RealizeCount > 0 && slots[k].IsLoaded) Reacquire(slots[k], at);
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, slots[k], at));
        }
    }

    private void Remove(int index, int count)
    {
        for (var k = 0; k < count; k++)
        {
            var slot = _slots[index];
            _slots.RemoveAt(index);
            Detach(slot);
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, slot, index));
        }
    }

    private void Move(int from, int to)
    {
        if (from == to) return;
        var slot = _slots[from];
        _slots.RemoveAt(from);
        _slots.Insert(to, slot);
        slot.IndexHint = to;
        if (Collection.MoveMode == MoveMode.Move)
        {
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, slot, to, from), false);
        }
        else
        {
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, slot, from));
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, slot, to));
        }
    }

    private void Update(int si, int index, int count)
    {
        var view = Collection.View;
        for (var k = 0; k < count; k++)
        {
            var at = index + k;
            if (at >= _slots.Count) break;
            var slot = _slots[at];
            var kind = view.ItemKind(si, at);
            var key = kind >= 0 ? view.ItemKey(si, at) : null;
            if (kind >= 0 && key != null)
            {
                if (!slot.HasKey || !Equals(slot.Key, key))
                {
                    if (slot.HasKey && _byKey.TryGetValue(slot.Key, out var c) && ReferenceEquals(c, slot)) _byKey.Remove(slot.Key);
                    slot.SetKey(key);
                    _byKey[key] = slot;
                }
                slot.SetKind(kind);
                slot.SetLoaded(true);
                if (slot.RealizeCount > 0) Reacquire(slot, at);
            }
            else
            {
                slot.SetLoaded(false);
                slot.SetKind(-1);
                if (slot.RealizeCount > 0) DropLease(slot);
            }
        }
    }

    private void Raise(NotifyCollectionChangedEventArgs args, bool changesCount = true)
    {
        CollectionChanged?.Invoke(this, args);
        if (changesCount) PropertyChanged?.Invoke(this, CountArgs);
        PropertyChanged?.Invoke(this, IndexerArgs);
    }

    public override string ToString() => $"DeltaSection({Key}, {Count} rows)";

    // ---- IList (read only) ----------------------------------------------------------------------------------

    public IEnumerator<DeltaSlot> GetEnumerator() => _slots.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _slots.GetEnumerator();
    object? IList.this[int index]
    {
        get => _slots[index];
        set => throw new NotSupportedException();
    }
    bool IList.IsReadOnly => true;
    bool IList.IsFixedSize => true;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    int IList.Add(object? value) => throw new NotSupportedException();
    void IList.Clear() => throw new NotSupportedException();
    void IList.Insert(int index, object? value) => throw new NotSupportedException();
    void IList.Remove(object? value) => throw new NotSupportedException();
    void IList.RemoveAt(int index) => throw new NotSupportedException();
    bool IList.Contains(object? value) => value is DeltaSlot s && IndexOf(s) >= 0;
    int IList.IndexOf(object? value) => value is DeltaSlot s ? IndexOf(s) : -1;
    void ICollection.CopyTo(Array array, int index) => ((ICollection)_slots).CopyTo(array, index);
}
