using Latenighthack.DeltaList.Interop;

namespace Latenighthack.DeltaList.Tests;

/// <summary>A scripted <see cref="ISectionedView"/>: sections that emit deltas in running coordinates and count leases.</summary>
internal sealed class FakeSectionedView : ISectionedView
{
    public sealed class FItem
    {
        public object Key = "";
        public int Kind;
        public int Version;
    }

    public sealed class FSection
    {
        public long Key;
        public int HeaderKind;
        public int HeaderVersion;
        public List<FItem> Items = new();
        public override string ToString() => $"S{Key}";
    }

    private sealed class Lease : ILease
    {
        private readonly FakeSectionedView _owner;
        private readonly string _name;
        private readonly bool _header;
        private bool _released;
        public Lease(FakeSectionedView owner, string name, bool header, int version)
        {
            _owner = owner; _name = name; _header = header; Version = version;
            if (header) owner.LiveHeaderLeases++; else owner.LiveItemLeases++;
            owner.Log.Add("acquire " + name);
        }
        public int Version { get; }
        public NativeItem Item => new(1000 + Version);
        public void Dispose()
        {
            if (_released) return;
            _released = true;
            if (_header) _owner.LiveHeaderLeases--; else _owner.LiveItemLeases--;
            _owner.Log.Add("release " + _name);
        }
    }

    public readonly List<FSection> Model = new();
    public readonly List<string> Log = new();
    public ISectionedViewSink Sink = null!;
    public int LiveHeaderLeases;
    public int LiveItemLeases;
    public int AcquireItemCalls;
    public bool Disposed;

    public static FItem I(object key, int kind = 0) => new() { Key = key, Kind = kind };
    public static FSection S(long key, params FItem[] items) => new() { Key = key, HeaderKind = 7, Items = items.ToList() };

    public long SectionCount => Model.Count;
    public object? SectionKey(long s) => s >= 0 && s < Model.Count ? Model[(int)s].Key : null;
    public int HeaderKind(long s) => s >= 0 && s < Model.Count ? Model[(int)s].HeaderKind : -1;
    public long ItemCount(long s) => s >= 0 && s < Model.Count ? Model[(int)s].Items.Count : 0;
    public int ItemKind(long s, long i) => Model[(int)s].Items[(int)i].Kind;
    public object? ItemKey(long s, long i) => Model[(int)s].Items[(int)i].Key;

    public ILease? AcquireHeader(long s)
    {
        if (s < 0 || s >= Model.Count) return null;
        var sec = Model[(int)s];
        return new Lease(this, $"H{sec.Key}", true, sec.HeaderVersion);
    }

    public ILease? AcquireItem(long s, long i)
    {
        AcquireItemCalls++;
        var sec = Model[(int)s];
        if (i < 0 || i >= sec.Items.Count) return null;
        var it = sec.Items[(int)i];
        return new Lease(this, $"{sec.Key}/{it.Key}", false, it.Version);
    }

    public void RequestItem(long s, long i) => Log.Add($"request {s},{i}");
    public void Dispose() { Disposed = true; Log.Add("dispose"); }

    public IEnumerable<string> Requests => Log.Where(l => l.StartsWith("request"));

    // ---- scripted deltas ----

    public void Reload(IEnumerable<FSection> sections)
    {
        Sink.Begin();
        Model.Clear();
        Model.AddRange(sections);
        Sink.Reload();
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
        private readonly FakeSectionedView _f;
        public Ops(FakeSectionedView f) { _f = f; }

        public void InsertSections(int index, params FSection[] sections)
        {
            _f.Model.InsertRange(index, sections);
            _f.Sink.SectionsInserted(index, sections.Length);
        }
        public void RemoveSections(int index, int count)
        {
            _f.Model.RemoveRange(index, count);
            _f.Sink.SectionsRemoved(index, count);
        }
        public void MoveSection(int from, int to)
        {
            var s = _f.Model[from];
            _f.Model.RemoveAt(from);
            _f.Model.Insert(to, s);
            _f.Sink.SectionMoved(from, to);
        }
        /// <summary>Bumps the header and replaces the rows (null keeps them), then signals section_updated.</summary>
        public void UpdateSection(int index, List<FItem>? newItems = null, int? headerKind = null)
        {
            var s = _f.Model[index];
            s.HeaderVersion++;
            if (headerKind != null) s.HeaderKind = headerKind.Value;
            if (newItems != null) s.Items = newItems;
            _f.Sink.SectionUpdated(index);
        }
        public void InsertItems(int section, int index, params FItem[] items)
        {
            _f.Model[section].Items.InsertRange(index, items);
            _f.Sink.Items(section, DlItemsOp.Insert, index, items.Length);
        }
        public void RemoveItems(int section, int index, int count)
        {
            _f.Model[section].Items.RemoveRange(index, count);
            _f.Sink.Items(section, DlItemsOp.Remove, index, count);
        }
        public void MoveItem(int section, int from, int to)
        {
            var l = _f.Model[section].Items;
            var it = l[from];
            l.RemoveAt(from);
            l.Insert(to, it);
            _f.Sink.Items(section, DlItemsOp.Move, from, to);
        }
        public void UpdateItem(int section, int index, int kind = -2)
        {
            var it = _f.Model[section].Items[index];
            it.Version++;
            if (kind != -2) it.Kind = kind;
            _f.Sink.Items(section, DlItemsOp.Update, index, 1);
        }
    }
}
