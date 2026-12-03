using Latenighthack.DeltaList;
using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DeltaList.Demo;

// Row objects, built from a leased item as basekit's generated code would.

public sealed record ItemRow(string Title);

public sealed record NumberRow(long Number)
{
    public string Title => $"Number {Number}";
}

/// <summary>The EmptyStateRow row; it has no fields.</summary>
public sealed record EmptyRow
{
    public string Message => "Nothing here yet. Add an item.";
}

public sealed record HeaderRow(string Title, Brush Brush);

/// <summary>Flat list: rows are ItemRow (kind 0), or EmptyRow (kind 1) in the empty-row list.</summary>
public sealed class ItemsCollection : ViewModelCollection<object>
{
    public ItemsCollection(NativeList source) : base(source, CreateRow) { }

    private static object CreateRow(int kind, NativeItem item) =>
        kind == DemoNative.KindEmpty ? new EmptyRow() : new ItemRow(DemoNative.ItemTitle(item.Handle));
}

public sealed class NumbersCollection : ViewModelCollection<NumberRow>
{
    public NumbersCollection(NativeList source) : base(source, (_, item) => new NumberRow(DemoNative.NumberValue(item.Handle))) { }
}

public sealed class DemoSections : SectionedDeltaCollection
{
    public DemoSections(NativeSectionedList source) : base(source) { }

    protected override object? CreateValue(int kind, NativeItem item) => new ItemRow(DemoNative.ItemTitle(item.Handle));

    protected override object? CreateHeaderValue(int kind, NativeItem item)
    {
        var argb = (uint)DemoNative.HeaderColor(item.Handle);
        var color = Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        return new HeaderRow(DemoNative.HeaderTitle(item.Handle), new SolidColorBrush(color));
    }
}

/// <summary>Owns a ListViewModel (flat items and empty-state items) and its lists.</summary>
public sealed class FlatModel : IDisposable
{
    private nint _model = DemoNative.FlatModelCreate();

    public FlatModel(bool emptyState)
    {
        var list = emptyState ? DemoNative.FlatModelItemsWithEmptyState(_model) : DemoNative.FlatModelItems(_model);
        Items = new ItemsCollection(NativeList.FromOwnedHandle(list));
    }

    public ItemsCollection Items { get; }

    public void Add() => DemoNative.FlatModelAdd(_model);
    public void BatchAdd() => DemoNative.FlatModelBatchAdd(_model);
    public void Remove(int index) => DemoNative.FlatModelRemove(_model, index);
    public void Move(int from, int to) => DemoNative.FlatModelMove(_model, from, to);
    public void Shuffle() => DemoNative.FlatModelShuffle(_model);
    public void Clear() => DemoNative.FlatModelClear(_model);

    public void Dispose()
    {
        if (_model == 0) return;
        Items.Dispose(); // stops callbacks and releases the leases before the model goes away
        DemoNative.FlatModelRelease(_model);
        _model = 0;
    }
}

public sealed class PaginatedModel : IDisposable
{
    private nint _model = DemoNative.PaginatedModelCreate();

    public PaginatedModel()
    {
        Numbers = new NumbersCollection(NativeList.FromOwnedHandle(DemoNative.PaginatedModelNumbers(_model)));
    }

    public NumbersCollection Numbers { get; }

    public void Dispose()
    {
        if (_model == 0) return;
        Numbers.Dispose();
        DemoNative.PaginatedModelRelease(_model);
        _model = 0;
    }
}

public sealed class SectionedModel : IDisposable
{
    private nint _model = DemoNative.SectionedModelCreate();

    public SectionedModel()
    {
        Sections = new DemoSections(NativeSectionedList.FromOwnedHandle(DemoNative.SectionedModelSections(_model)));
    }

    public DemoSections Sections { get; }

    public void AddSection() => DemoNative.SectionedModelAddSection(_model);
    public void RemoveSection(int index) => DemoNative.SectionedModelRemoveSection(_model, index);
    public void AddItem(int section) => DemoNative.SectionedModelAddItem(_model, section);
    public void MoveSection(int from, int to) => DemoNative.SectionedModelMoveSection(_model, from, to);

    public void Dispose()
    {
        if (_model == 0) return;
        Sections.Dispose();
        DemoNative.SectionedModelRelease(_model);
        _model = 0;
    }
}
