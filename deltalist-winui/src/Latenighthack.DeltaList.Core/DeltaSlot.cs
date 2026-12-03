using System.ComponentModel;

namespace Latenighthack.DeltaList;

/// <summary>
/// One position of a <see cref="DeltaCollection"/>. The object is stable: it is the same instance across moves,
/// updates and reloads for as long as its key stays in the list. A position that is not loaded has a placeholder
/// slot with a unique sentinel <see cref="Key"/>; when the position loads, that same slot gains its real key and kind.
/// </summary>
public sealed class DeltaSlot : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs KindArgs = new(nameof(Kind));
    private static readonly PropertyChangedEventArgs KeyArgs = new(nameof(Key));
    private static readonly PropertyChangedEventArgs LoadedArgs = new(nameof(IsLoaded));
    private static readonly PropertyChangedEventArgs ValueArgs = new(nameof(Value));

    private int _kind;
    private object _key;
    private bool _isLoaded;
    private object? _value;

    internal DeltaSlot(object key, int kind, bool loaded, bool hasKey, IDeltaRealizer? owner = null)
    {
        Owner = owner;
        _key = key;
        _kind = kind;
        _isLoaded = loaded;
        HasKey = hasKey;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The row kind; -1 when not loaded.</summary>
    public int Kind => _kind;

    /// <summary>The stable key (long or string); a unique sentinel object while no real key has been seen.</summary>
    public object Key => _key;

    public bool IsLoaded => _isLoaded;

    /// <summary>
    /// The realizer that owns this slot's lease: the <see cref="DeltaCollection"/>, or for a sectioned item the
    /// <see cref="DeltaSection"/>. Null for a section header (the sectioned collection holds header leases itself).
    /// </summary>
    public IDeltaRealizer? Owner { get; }

    /// <summary>The row object while a realized container holds this slot's lease; otherwise null.</summary>
    public object? Value => _value;

    internal bool HasKey { get; private set; }
    internal bool InCollection { get; set; } = true;
    internal int RealizeCount { get; set; }
    internal ILease? Lease { get; set; }
    internal int IndexHint { get; set; }

    internal void SetKind(int kind)
    {
        if (_kind == kind) return;
        _kind = kind;
        PropertyChanged?.Invoke(this, KindArgs);
    }

    internal void SetKey(object key)
    {
        if (HasKey && Equals(_key, key)) return;
        _key = key;
        HasKey = true;
        PropertyChanged?.Invoke(this, KeyArgs);
    }

    internal void SetLoaded(bool loaded)
    {
        if (_isLoaded == loaded) return;
        _isLoaded = loaded;
        PropertyChanged?.Invoke(this, LoadedArgs);
    }

    internal void SetValue(object? value)
    {
        if (Equals(_value, value)) { _value = value; return; }
        _value = value;
        PropertyChanged?.Invoke(this, ValueArgs);
    }

    internal object? RawValue => _value;

    public override string ToString() => IsLoaded ? $"DeltaSlot({Key}, kind {Kind})" : $"DeltaSlot(unloaded {Key})";
}
