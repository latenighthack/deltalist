using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList;

/// <summary>
/// A sectioned list collected from a dl_slist, exposed as an IList of <see cref="DeltaSection"/> (each itself an
/// IList of <see cref="DeltaSlot"/>), the shape WinUI's CollectionViewSource wants with IsSourceGrouped.
/// <para>
/// Every section's header lease is held by this collection for as long as the section exists (acquired when the
/// section appears, re-acquired successor-first on section_updated and on reload, released when the section leaves or
/// on Dispose). Item leases belong to the binding's Realize/Unrealize calls on the <see cref="DeltaSection"/>.
/// Each section shows its contiguous loaded prefix, so item slots are always loaded.
/// </para>
/// </summary>
public class SectionedDeltaCollection : IList, IEnumerable<DeltaSection>, INotifyCollectionChanged, INotifyPropertyChanged, IDisposable
{
    private static readonly PropertyChangedEventArgs CountArgs = new(nameof(Count));
    private static readonly PropertyChangedEventArgs IndexerArgs = new("Item[]");
    private static readonly PropertyChangedEventArgs ErrorArgs = new(nameof(Error));

    private readonly List<DeltaSection> _sections = new();
    private readonly ISectionedView _view;
    private bool _disposed;
    private DeltaListException? _error;

    public SectionedDeltaCollection(NativeSectionedList source) : this(sink => new NativeSectionedView(source, sink)) { }

    internal SectionedDeltaCollection(Func<ISectionedViewSink, ISectionedView> createView)
    {
        MoveMode = DeltaCollection.DefaultMoveMode;
        _view = createView(new Sink(this));
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The source failed; the error was already released natively.</summary>
    public event Action<DeltaListException>? Failed;

    public MoveMode MoveMode { get; set; }
    public DeltaListException? Error => _error;

    public int Count => _sections.Count;
    public DeltaSection this[int index] => _sections[index];

    internal ISectionedView View => _view;
    internal bool IsDisposed => _disposed;

    /// <summary>The section's current index, or -1.</summary>
    public int IndexOf(DeltaSection section)
    {
        if (section == null) return -1;
        return IndexOfSection(section);
    }

    internal int IndexOfSection(DeltaSection section)
    {
        var hint = section.IndexHint;
        if (hint >= 0 && hint < _sections.Count && ReferenceEquals(_sections[hint], section)) return hint;
        var index = _sections.IndexOf(section);
        if (index >= 0) section.IndexHint = index;
        return index;
    }

    // ---- Values ---------------------------------------------------------------------------------------------

    /// <summary>The row object for an item lease. The default is the borrowed <see cref="NativeItem"/>.</summary>
    protected virtual object? CreateValue(int kind, NativeItem item) => item;

    /// <summary>The header object for a header lease. The default is the borrowed <see cref="NativeItem"/>.</summary>
    protected virtual object? CreateHeaderValue(int kind, NativeItem item) => item;

    /// <summary>Called once for each value CreateValue or CreateHeaderValue made, after its lease was replaced or released.</summary>
    protected virtual void ReleaseValue(object? value) { }

    internal object? MakeValue(int kind, NativeItem item) => CreateValue(kind, item);

    internal void FreeValue(object? value)
    {
        if (value == null) return;
        try { ReleaseValue(value); }
        catch (Exception e) { DeltaCollection.ReportUnhandled(e); }
    }

    // ---- Header leases --------------------------------------------------------------------------------------

    private void AcquireHeader(DeltaSection section, int index)
    {
        var kind = _view.HeaderKind(index);
        if (kind >= 0) section.Header.SetKind(kind);
        var lease = _view.AcquireHeader(index);
        if (lease == null) return;
        object? value;
        try { value = CreateHeaderValue(section.Header.Kind, lease.Item); }
        catch (Exception e)
        {
            lease.Dispose();
            DeltaCollection.ReportUnhandled(e);
            return;
        }
        var oldLease = section.Header.Lease;
        var oldValue = section.Header.RawValue;
        section.Header.Lease = lease;
        section.Header.SetValue(value);
        oldLease?.Dispose(); // the successor is held first
        if (!ReferenceEquals(oldValue, value)) FreeValue(oldValue);
    }

    private void DropHeader(DeltaSection section)
    {
        var lease = section.Header.Lease;
        var value = section.Header.RawValue;
        section.Header.Lease = null;
        if (value != null) section.Header.SetValue(null);
        lease?.Dispose();
        FreeValue(value);
    }

    private void Leave(DeltaSection section)
    {
        DropHeader(section);
        section.Leave();
    }

    private DeltaSection CreateSection(int index)
    {
        var key = _view.SectionKey(index) ?? new object();
        var section = new DeltaSection(this, key, _view.HeaderKind(index)) { IndexHint = index };
        AcquireHeader(section, index);
        section.LoadInitial(index);
        return section;
    }

    // ---- Native callbacks -----------------------------------------------------------------------------------

    private sealed class Sink(SectionedDeltaCollection owner) : ISectionedViewSink
    {
        public void Begin() { }
        public void Reload() => owner.OnReload();
        public void SectionsInserted(long index, long count) => owner.OnSectionsInserted((int)index, (int)count);
        public void SectionsRemoved(long index, long count) => owner.OnSectionsRemoved((int)index, (int)count);
        public void SectionMoved(long from, long to) => owner.OnSectionMoved((int)from, (int)to);
        public void SectionUpdated(long index) => owner.OnSectionUpdated((int)index);
        public void Items(long section, DlItemsOp op, long a, long b) => owner.OnItems((int)section, op, a, b);
        public void End() { }
        public void Failed(DeltaListException error) => owner.OnFailed(error);
    }

    private void OnReload()
    {
        if (_disposed) return;
        var count = (int)_view.SectionCount;
        var old = _sections.ToArray();
        var oldByKey = new Dictionary<object, DeltaSection>();
        foreach (var s in old) oldByKey.TryAdd(s.Key, s);
        _sections.Clear();
        var seen = new HashSet<object>();
        var reused = new List<DeltaSection>();
        for (var i = 0; i < count; i++)
        {
            var key = _view.SectionKey(i);
            DeltaSection section;
            if (key != null && seen.Add(key) && oldByKey.TryGetValue(key, out var existing))
            {
                section = existing;
                section.IndexHint = i;
                _sections.Add(section);
                reused.Add(section);
            }
            else
            {
                section = new DeltaSection(this, key ?? new object(), _view.HeaderKind(i)) { IndexHint = i };
                _sections.Add(section);
                AcquireHeader(section, i);
                section.LoadInitial(i);
            }
        }
        var kept = new HashSet<DeltaSection>(_sections);
        foreach (var s in old) if (!kept.Contains(s)) Leave(s);
        foreach (var s in reused)
        {
            var i = s.IndexHint;
            AcquireHeader(s, i); // successor first
            s.Reread(i, raiseReset: true);
        }
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        PropertyChanged?.Invoke(this, CountArgs);
        PropertyChanged?.Invoke(this, IndexerArgs);
    }

    private void OnSectionsInserted(int index, int count)
    {
        if (_disposed) return;
        var created = new DeltaSection[count];
        for (var k = 0; k < count; k++) created[k] = CreateSection(index + k);
        for (var k = 0; k < count; k++)
        {
            created[k].IndexHint = index + k;
            _sections.Insert(index + k, created[k]);
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (object)created[k], index + k));
        }
    }

    private void OnSectionsRemoved(int index, int count)
    {
        if (_disposed) return;
        for (var k = 0; k < count; k++)
        {
            var section = _sections[index];
            _sections.RemoveAt(index);
            Leave(section);
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, (object)section, index));
        }
    }

    private void OnSectionMoved(int from, int to)
    {
        if (_disposed || from == to) return;
        var section = _sections[from];
        _sections.RemoveAt(from);
        _sections.Insert(to, section);
        section.IndexHint = to;
        if (MoveMode == MoveMode.Move)
        {
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, (object)section, to, from), changesCount: false);
        }
        else
        {
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, (object)section, from));
            Raise(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, (object)section, to));
        }
    }

    private void OnSectionUpdated(int index)
    {
        if (_disposed || index < 0 || index >= _sections.Count) return;
        var section = _sections[index];
        section.IndexHint = index;
        AcquireHeader(section, index); // successor first
        section.Reread(index, raiseReset: true);
    }

    private void OnItems(int section, DlItemsOp op, long a, long b)
    {
        if (_disposed || section < 0 || section >= _sections.Count) return;
        var s = _sections[section];
        s.IndexHint = section;
        s.OnItems(section, op, a, b);
    }

    private void OnFailed(DeltaListException error)
    {
        if (_disposed) return;
        _error = error;
        PropertyChanged?.Invoke(this, ErrorArgs);
        Failed?.Invoke(error);
    }

    private void Raise(NotifyCollectionChangedEventArgs args, bool changesCount = true)
    {
        CollectionChanged?.Invoke(this, args);
        if (changesCount) PropertyChanged?.Invoke(this, CountArgs);
        PropertyChanged?.Invoke(this, IndexerArgs);
    }

    // ---- Disposal -------------------------------------------------------------------------------------------

    /// <summary>Releases every header and item lease this collection holds, then the view.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var s in _sections) { DropHeader(s); s.ReleaseAll(); }
        _view.Dispose();
    }

    // ---- IList (read only) ----------------------------------------------------------------------------------

    public IEnumerator<DeltaSection> GetEnumerator() => _sections.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _sections.GetEnumerator();
    object? IList.this[int index]
    {
        get => _sections[index];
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
    bool IList.Contains(object? value) => value is DeltaSection s && IndexOfSection(s) >= 0;
    int IList.IndexOf(object? value) => value is DeltaSection s ? IndexOfSection(s) : -1;
    void ICollection.CopyTo(Array array, int index) => ((ICollection)_sections).CopyTo(array, index);
}
