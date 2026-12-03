using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList.Tests;

/// <summary>A scripted <see cref="IListView"/>: a model list that emits deltas in running coordinates and logs every call.</summary>
internal sealed class FakeListView : IListView
{
    public sealed class Entry
    {
        public object? Key;
        public int Kind;
        public bool Loaded = true;
        public int Version;
        public override string ToString() => Loaded ? $"{Key}" : "?";
    }

    private sealed class Lease : ILease
    {
        private readonly FakeListView _owner;
        private readonly Entry _entry;
        private bool _released;
        public Lease(FakeListView owner, Entry entry, int version) { _owner = owner; _entry = entry; Version = version; }
        public int Version { get; }
        public NativeItem Item => new(1000 + Version);
        public void Dispose()
        {
            if (_released) return;
            _released = true;
            _owner.LiveLeases--;
            _owner.Log.Add($"release {_entry.Key}");
        }
    }

    public readonly List<Entry> Model = new();
    public readonly List<string> Log = new();
    public IListViewSink Sink = null!;
    public int LiveLeases;
    public bool Disposed;
    public int AcquireCalls;

    public static Entry E(object key, int kind = 0) => new() { Key = key, Kind = kind };
    public static Entry Unloaded() => new() { Loaded = false, Kind = -1 };

    public long Count => Model.Count;
    public DlSlot Slot(long i) => Model[(int)i].Loaded ? DlSlot.Loaded : DlSlot.NotLoaded;
    public int Kind(long i) => Model[(int)i].Loaded ? Model[(int)i].Kind : -1;
    public object? Key(long i) => Model[(int)i].Loaded ? Model[(int)i].Key : null;

    public ILease? Acquire(long i)
    {
        AcquireCalls++;
        var e = Model[(int)i];
        if (!e.Loaded) return null;
        LiveLeases++;
        Log.Add($"acquire {e.Key}");
        return new Lease(this, e, e.Version);
    }

    public void Request(long i) => Log.Add($"request {i}");
    public void VisibleRange(long first, long last) => Log.Add($"visible {first}-{last}");
    public void Dispose() { Disposed = true; Log.Add("dispose"); }

    public IEnumerable<string> RequestsLog => Log.Where(l => l.StartsWith("request"));

    // ---- scripted deltas (the model is mutated first, then the callback fires, as in running coordinates) ----

    public void Reload(IEnumerable<Entry> entries)
    {
        Sink.Begin();
        Model.Clear();
        Model.AddRange(entries);
        Sink.Reload(Model.Count);
        Sink.End();
    }

    public void Delta(Action<Ops> body)
    {
        Sink.Begin();
        body(new Ops(this));
        Sink.End();
    }

    public sealed class Ops
    {
        private readonly FakeListView _f;
        public Ops(FakeListView f) { _f = f; }
        public void Insert(int index, params Entry[] entries)
        {
            _f.Model.InsertRange(index, entries);
            _f.Sink.Insert(index, entries.Length);
        }
        public void Remove(int index, int count)
        {
            _f.Model.RemoveRange(index, count);
            _f.Sink.Remove(index, count);
        }
        public void Move(int from, int to)
        {
            var e = _f.Model[from];
            _f.Model.RemoveAt(from);
            _f.Model.Insert(to, e);
            _f.Sink.Move(from, to);
        }
        /// <summary>Replaces the entry at index (keeping nothing) and signals update.</summary>
        public void Update(int index, Entry replacement)
        {
            replacement.Version = _f.Model[index].Version + 1;
            _f.Model[index] = replacement;
            _f.Sink.Update(index, 1);
        }
    }
}
