namespace Latenighthack.DeltaList;

/// <summary>
/// Base for generated lists: realizing a slot creates a row object from the lease's item, unrealizing it (or the
/// slot leaving the list, or Dispose) disposes the row when it implements <see cref="IDisposable"/>.
/// There is deliberately no map, filter or sort API.
/// </summary>
public abstract class ViewModelCollection<TRow> : DeltaCollection
{
    private readonly Func<int, NativeItem, TRow> _createRow;

    protected ViewModelCollection(NativeList source, Func<int, NativeItem, TRow> createRow) : base(source)
    {
        _createRow = createRow ?? throw new ArgumentNullException(nameof(createRow));
    }

    internal ViewModelCollection(Func<IListViewSink, IListView> factory, Func<int, NativeItem, TRow> createRow) : base(factory)
    {
        _createRow = createRow ?? throw new ArgumentNullException(nameof(createRow));
    }

    protected override object? CreateValue(int kind, NativeItem item) => _createRow(kind, item);

    protected override void ReleaseValue(object? value)
    {
        if (value is IDisposable d) d.Dispose();
    }
}
