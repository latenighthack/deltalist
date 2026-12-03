using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>How a native move is raised as a collection change.</summary>
public enum MoveMode
{
    /// <summary>One NotifyCollectionChangedAction.Move.</summary>
    Move,
    /// <summary>NotifyCollectionChangedAction.Remove then Add of the same slot (for controls that reject Move).</summary>
    RemoveAdd,
}

/// <summary>
/// A list collected from a dl_list, exposed to a UI framework as an IList of <see cref="DeltaSlot"/>.
/// <para>
/// Everything runs on the UI thread. The indexer never pins: it returns the slot cached by key. A realized container
/// calls <see cref="Realize"/> / <see cref="Unrealize"/> (or <see cref="Rebind"/>), which hold the lease and set
/// <see cref="DeltaSlot.Value"/>. Apps and view models do not call them.
/// </para>
/// <para>
/// Realization is a pure refcount owned by the binding (the collection never resets it): Realize twice needs
/// Unrealize twice, extra Unrealize calls clamp at 0. A slot holds a lease iff its count is above 0, it is in the
/// current list and it is loaded. A slot keeps its lease through moves. Removal releases the lease and clears Value
/// but keeps the count (a late Unrealize is harmless; a re-insert of the same key re-acquires). A reload acquires
/// the successor lease of every surviving slot before releasing the old one, then raises Reset.
/// </para>
/// <para>
/// Placeholder identity: every unloaded position holds its own placeholder <see cref="DeltaSlot"/> in the mirror
/// list, with a unique sentinel Key. Edits move that object with its position; when an update loads the position the
/// same object gains its real Key, Kind and IsLoaded and is registered in the key cache. On reload a placeholder at
/// the same index is reused. A slot that becomes unloaded keeps its Key.
/// </para>
/// </summary>
public class DeltaCollection : IDeltaRealizer, IList, IEnumerable<DeltaSlot>, INotifyCollectionChanged, INotifyPropertyChanged, IDisposable
{
    private static readonly PropertyChangedEventArgs CountArgs = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerArgs = new("Item[]");
    private static readonly PropertyChangedEventArgs ErrorArgs = new(nameof(Error));

    /// <summary>The MoveMode new collections start with. WinUI's acceptance of Move is unconfirmed; switch here.</summary>
    public static MoveMode DefaultMoveMode { get; set; } = MoveMode.Move;

    /// <summary>Raised for exceptions that would otherwise cross into native code (callbacks never throw).</summary>
    public static event Action<Exception>? UnhandledException;

    internal static void ReportUnhandled(Exception e)
    {
        try { UnhandledException?.Invoke(e); }
        catch { /* nothing may escape */ }
    }

    private readonly List<DeltaSlot> _mirror = new();
    private readonly Dictionary<object, DeltaSlot> _byKey = new();
    private readonly HashSet<DeltaSlot> _realized = new(); // every slot with RealizeCount > 0, present or not
    private readonly Dictionary<object, DeltaSlot> _removed = new(); // removed keyed slots that still have a count; re-attached on re-insert
    private readonly IListView _view;
    private bool _disposed;
    private DeltaListException? _error;

    public DeltaCollection(NativeList source) : this(sink => new NativeListView(source, sink)) { }

    internal DeltaCollection(Func<IListViewSink, IListView> createView)
    {
        MoveMode = DefaultMoveMode;
        _view = createView(new Sink(this));
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The source failed; the error was already released natively.</summary>
    public event Action<DeltaListException>? Failed;

    public MoveMode MoveMode { get; set; }
    public DeltaListException? Error => _error;

    public int Count => _mirror.Count;
    public DeltaSlot this[int index] => _mirror[index];

    /// <summary>The slot's current index, or -1.</summary>
    public int IndexOf(DeltaSlot slot) => slot == null ? -1 : IndexOfSlot(slot);

    /// <summary>Asks the source to load the unloaded positions in [first, last]. Never acquires.</summary>
    public void RequestVisible(int first, int last)
    {
        if (_disposed) return;
        _view.VisibleRange(first, last);
    }

    // ---- Leases ---------------------------------------------------------------------------------------------

    /// <summary>The row object for a lease. The default is the borrowed <see cref="NativeItem"/>.</summary>
    protected virtual object? CreateValue(int kind, NativeItem item) => item;

    /// <summary>Called once for each value CreateValue made, after its lease was replaced or released.</summary>
    protected virtual void ReleaseValue(object? value) { }

    /// <summary>
    /// A container now shows <paramref name="slot"/>: acquires its lease and sets Value. An unloaded slot requests its
    /// position instead and is leased when an update loads it. Ignored for slots no longer in the collection.
    /// </summary>
    public void Realize(DeltaSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (_disposed) return;
        if (slot.RealizeCount++ > 0) return;
        _realized.Add(slot);
        if (!slot.InCollection)
        {
            if (slot.HasKey) _removed[slot.Key] = slot;
            return;
        }
        var index = IndexOfSlot(slot);
        if (index < 0) return;
        if (!slot.IsLoaded) { _view.Request(index); return; }
        Reacquire(slot, index);
    }

    /// <summary>The container let go of <paramref name="slot"/>: the last Unrealize releases the lease and clears Value.</summary>
    public void Unrealize(DeltaSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (slot.RealizeCount == 0) return;
        if (--slot.RealizeCount > 0) return;
        _realized.Remove(slot);
        if (!slot.InCollection && slot.HasKey && _removed.TryGetValue(slot.Key, out var r) && ReferenceEquals(r, slot)) _removed.Remove(slot.Key);
        DropLease(slot);
    }

    /// <summary>A container moves from <paramref name="old"/> to <paramref name="new"/>: the new lease is acquired before the old one is released.</summary>
    public void Rebind(DeltaSlot? old, DeltaSlot? @new)
    {
        if (ReferenceEquals(old, @new)) return;
        if (@new != null) Realize(@new);
        if (old != null) Unrealize(old);
    }

    private void Reacquire(DeltaSlot slot, int index)
    {
        var lease = _view.Acquire(index);
        if (lease == null)
        {
            DropLease(slot);
            _view.Request(index);
            return;
        }
        object? value;
        try { value = CreateValue(slot.Kind, lease.Item); }
        catch (Exception e)
        {
            lease.Dispose();
            ReportUnhandled(e);
            return;
        }
        var oldLease = slot.Lease;
        var oldValue = slot.RawValue;
        slot.Lease = lease;
        slot.SetValue(value); // raises only when the value changed
        oldLease?.Dispose(); // the successor is held first
        if (!ReferenceEquals(oldValue, value)) SafeRelease(oldValue);
    }

    private void DropLease(DeltaSlot slot)
    {
        var lease = slot.Lease;
        var value = slot.RawValue;
        slot.Lease = null;
        if (lease == null && value == null) return;
        if (value != null) slot.SetValue(null);
        lease?.Dispose();
        SafeRelease(value);
    }

    private void SafeRelease(object? value)
    {
        if (value == null) return;
        try { ReleaseValue(value); }
        catch (Exception e) { ReportUnhandled(e); }
    }

    /// <summary>The slot leaves the collection: lease released, Value cleared. The count is kept (the binding owns it).</summary>
    private void Detach(DeltaSlot slot)
    {
        slot.InCollection = false;
        if (slot.HasKey && _byKey.TryGetValue(slot.Key, out var cached) && ReferenceEquals(cached, slot)) _byKey.Remove(slot.Key);
        DropLease(slot);
        if (slot.RealizeCount > 0 && slot.HasKey) _removed[slot.Key] = slot;
    }

    /// <summary>A removed slot with a live count whose key came back: it becomes present again.</summary>
    private DeltaSlot? TakeRemoved(object key)
    {
        if (!_removed.Remove(key, out var slot)) return null;
        slot.InCollection = true;
        return slot;
    }

    private int IndexOfSlot(DeltaSlot slot)
    {
        var hint = slot.IndexHint;
        if (hint >= 0 && hint < _mirror.Count && ReferenceEquals(_mirror[hint], slot)) return hint;
        var index = _mirror.IndexOf(slot);
        if (index >= 0) slot.IndexHint = index;
        return index;
    }

    // ---- Native callbacks -----------------------------------------------------------------------------------

    private sealed class Sink(DeltaCollection owner) : IListViewSink
    {
        public void Begin() => owner.OnBegin();
        public void Reload(long count) => owner.OnReload(count);
        public void Insert(long index, long count) => owner.OnInsert(index, count);
        public void Remove(long index, long count) => owner.OnRemove(index, count);
        public void Move(long from, long to) => owner.OnMove(from, to);
        public void Update(long index, long count) => owner.OnUpdate(index, count);
        public void End() => owner.OnEnd();
        public void Failed(DeltaListException error) => owner.OnFailed(error);
    }

    private void OnBegin() { }

    private void OnReload(long count)
    {
        if (_disposed) return;
        var old = _mirror.ToArray();
        _mirror.Clear();
        var oldByKey = new Dictionary<object, DeltaSlot>(_byKey);
        _byKey.Clear();

        for (long i = 0; i < count; i++)
        {
            ReadPosition(i, out var loaded, out var kind, out var key);
            DeltaSlot slot;
            if (loaded && key != null)
            {
                if (_byKey.ContainsKey(key)) slot = new DeltaSlot(key, kind, true, true, this); // duplicate key: not cached
                else
                {
                    if (!oldByKey.TryGetValue(key, out var reused)) reused = TakeRemoved(key);
                    if (reused != null)
                    {
                        slot = reused;
                        slot.SetKind(kind);
                        slot.SetLoaded(true);
                    }
                    else slot = new DeltaSlot(key, kind, true, true, this);
                    _byKey[key] = slot;
                }
            }
            else if (i < old.Length && !old[i].HasKey && !old[i].IsLoaded)
            {
                slot = old[i];
            }
            else slot = NewPlaceholder();
            slot.InCollection = true;
            slot.IndexHint = (int)i;
            _mirror.Add(slot);
        }
        var kept = new HashSet<DeltaSlot>(_mirror);
        foreach (var s in old) if (!kept.Contains(s)) Detach(s);

        // Settle leases before the Reset: successor first for survivors, release for the rest (done above).
        foreach (var slot in _realized.ToArray())
        {
            if (!slot.InCollection) continue;
            var index = IndexOfSlot(slot);
            if (index < 0) continue;
            if (slot.IsLoaded) Reacquire(slot, index);
            else DropLease(slot);
        }

        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        PropertyChanged?.Invoke(this, CountArgs);
        PropertyChanged?.Invoke(this, IndexerArgs);
    }

    private void OnInsert(long index, long count)
    {
        if (_disposed) return;
        var slots = new DeltaSlot[count];
        for (long k = 0; k < count; k++)
        {
            ReadPosition(index + k, out var loaded, out var kind, out var key);
            if (loaded && key != null)
            {
                var slot = TakeRemoved(key);
                if (slot != null) { slot.SetKind(kind); slot.SetLoaded(true); }
                else slot = new DeltaSlot(key, kind, true, true, this);
                _byKey[key] = slot;
                slots[k] = slot;
            }
            else slots[k] = NewPlaceholder();
        }
        for (var k = 0; k < slots.Length; k++)
        {
            var at = (int)index + k;
            slots[k].IndexHint = at;
            _mirror.Insert(at, slots[k]);
            if (slots[k].RealizeCount > 0 && slots[k].IsLoaded) Reacquire(slots[k], at);
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, slots[k], at));
        }
    }

    private void OnRemove(long index, long count)
    {
        if (_disposed) return;
        for (long k = 0; k < count; k++)
        {
            var at = (int)index;
            var slot = _mirror[at];
            _mirror.RemoveAt(at);
            Detach(slot);
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, slot, at));
        }
    }

    private void OnMove(long from, long to)
    {
        if (_disposed || from == to) return;
        var slot = _mirror[(int)from];
        _mirror.RemoveAt((int)from);
        _mirror.Insert((int)to, slot);
        slot.IndexHint = (int)to;
        if (MoveMode == MoveMode.Move)
        {
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, slot, (int)to, (int)from), changesCount: false);
        }
        else
        {
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, slot, (int)from));
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, slot, (int)to));
        }
    }

    private void OnUpdate(long index, long count)
    {
        if (_disposed) return;
        for (long k = 0; k < count; k++)
        {
            var at = (int)(index + k);
            if (at >= _mirror.Count) break;
            var slot = _mirror[at];
            ReadPosition(at, out var loaded, out var kind, out var key);
            if (loaded && key != null)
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

    private void OnEnd()
    {
        if (_disposed || _realized.Count == 0) return;
        foreach (var slot in _realized.ToArray())
        {
            if (slot.IsLoaded || !slot.InCollection) continue;
            var index = IndexOfSlot(slot);
            if (index >= 0) _view.Request(index);
        }
    }

    private void OnFailed(DeltaListException error)
    {
        if (_disposed) return;
        _error = error;
        PropertyChanged?.Invoke(this, ErrorArgs);
        Failed?.Invoke(error);
    }

    private void ReadPosition(long index, out bool loaded, out int kind, out object? key)
    {
        loaded = _view.Slot(index) == DlSlot.Loaded;
        kind = loaded ? _view.Kind(index) : -1;
        key = loaded ? _view.Key(index) : null;
        if (loaded && (kind < 0 || key == null)) { loaded = false; kind = -1; key = null; }
    }

    private DeltaSlot NewPlaceholder() => new(new UnloadedKey(), -1, false, false, this);

    private void Raise(NotifyCollectionChangedEventArgs args, bool changesCount = true)
    {
        CollectionChanged?.Invoke(this, args);
        if (changesCount) PropertyChanged?.Invoke(this, CountArgs);
        PropertyChanged?.Invoke(this, IndexerArgs);
    }

    private sealed class UnloadedKey
    {
        private static int s_next;
        private readonly int _id = Interlocked.Increment(ref s_next);
        public override string ToString() => $"unloaded#{_id}";
    }

    // ---- Disposal -------------------------------------------------------------------------------------------

    /// <summary>Releases every lease this collection holds, then the view.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var slot in _realized.ToArray()) { slot.RealizeCount = 0; DropLease(slot); }
        _realized.Clear();
        _removed.Clear();
        _view.Dispose();
    }

    // ---- IList (read only) ----------------------------------------------------------------------------------

    public IEnumerator<DeltaSlot> GetEnumerator() => _mirror.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _mirror.GetEnumerator();
    object? IList.this[int index]
    {
        get => _mirror[index];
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
    bool IList.Contains(object? value) => value is DeltaSlot s && IndexOfSlot(s) >= 0;
    int IList.IndexOf(object? value) => value is DeltaSlot s ? IndexOfSlot(s) : -1;
    void ICollection.CopyTo(Array array, int index) => ((ICollection)_mirror).CopyTo(array, index);
}
