using Latenighthack.DeltaList;

namespace DeltaList.Demo;

// Row objects, built from a leased item as basekit's generated code would. deltalist_demo.h has no item readback yet,
// so the visible text of a row is its DeltaSlot.Key and kind; Title is filled once TODO(demo_item_title) is resolved.

/// <summary>An item row (kind 0). <see cref="Title"/> is null until DemoNative.TitleOf can read it.</summary>
public sealed record ItemRow(string? Title);

/// <summary>The empty-state row (kind 1); it has no fields.</summary>
public sealed record EmptyRow
{
    public string Message => "Nothing here yet. Add an item.";
}

/// <summary>A section header (kind 0). <see cref="Title"/> is null until DemoNative.TitleOf can read it.</summary>
public sealed record HeaderRow(string? Title);

/// <summary>Flat list: rows are ItemRow (kind 0), or EmptyRow (kind 1) in the empty-row list.</summary>
public sealed class ItemsCollection : ViewModelCollection<object>
{
    public ItemsCollection(NativeList source) : base(source, CreateRow) { }

    private static object CreateRow(int kind, NativeItem item) =>
        kind == DemoNative.KindEmpty ? new EmptyRow() : new ItemRow(DemoNative.TitleOf(item));
}

public sealed class NumbersCollection : ViewModelCollection<ItemRow>
{
    public NumbersCollection(NativeList source) : base(source, (_, item) => new ItemRow(DemoNative.TitleOf(item))) { }
}

public sealed class DemoSections : SectionedDeltaCollection
{
    public DemoSections(NativeSectionedList source) : base(source) { }

    protected override object? CreateValue(int kind, NativeItem item) => new ItemRow(DemoNative.TitleOf(item));

    protected override object? CreateHeaderValue(int kind, NativeItem item) => new HeaderRow(DemoNative.TitleOf(item));
}

/// <summary>
/// The flat list of the shared demo session (<c>emptyState</c> picks the empty-row variant of the same items).
/// The actions act on the session, so a flat and an empty-row page show the same items.
/// </summary>
public sealed class FlatModel : IDisposable
{
    private bool _disposed;

    public FlatModel(bool emptyState)
    {
        var list = emptyState ? DemoNative.EmptyRowList() : DemoNative.FlatList();
        Items = new ItemsCollection(NativeList.FromOwnedHandle(list));
    }

    public ItemsCollection Items { get; }

    public void Add() => DemoNative.FlatAdd();
    public void BatchAdd() => DemoNative.FlatBatchAdd();
    public void Remove(int index) => DemoNative.FlatRemove(index);
    public void InsertBefore(int index) => DemoNative.FlatInsertBefore(index);
    public void InsertAfter(int index) => DemoNative.FlatInsertAfter(index);
    public void Clear() => DemoNative.FlatClear();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Items.Dispose(); // stops callbacks and releases the leases
    }
}

public sealed class PaginatedModel : IDisposable
{
    private bool _disposed;

    public PaginatedModel()
    {
        Numbers = new NumbersCollection(NativeList.FromOwnedHandle(DemoNative.PaginatedList()));
    }

    public NumbersCollection Numbers { get; }

    /// <summary>Adds or removes "hide multiples of divisor"; the list reloads.</summary>
    public void ToggleDivisor(int divisor) => DemoNative.PaginatedToggleDivisor(divisor);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Numbers.Dispose();
    }
}

public sealed class SectionedModel : IDisposable
{
    private bool _disposed;

    public SectionedModel()
    {
        Sections = new DemoSections(NativeSectionedList.FromOwnedHandle(DemoNative.SectionedList()));
    }

    public DemoSections Sections { get; }

    public void AddSection() => DemoNative.SectionedAddSection();
    public void RemoveSection(int index) => DemoNative.SectionedRemoveSection(index);
    public void AddItem(int section) => DemoNative.SectionedAddItem(section);
    public void RemoveItem(int section, int index) => DemoNative.SectionedRemoveItem(section, index);
    public void MoveSection(int from, int to) => DemoNative.SectionedMoveSection(from, to);
    public void Clear() => DemoNative.SectionedClear();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Sections.Dispose();
    }
}
