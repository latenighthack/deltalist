using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace Latenighthack.DeltaList.WinUI;

/// <summary>Maps one row kind to a template, for <see cref="DeltaSlotTemplateSelector.Templates"/>.</summary>
public sealed class KindTemplate
{
    public int Kind { get; set; }
    public DataTemplate? Template { get; set; }
}

/// <summary>
/// Chooses a template from <see cref="DeltaSlot.Kind"/>; -1 (not loaded) gets <see cref="PlaceholderTemplate"/>.
/// Kind is read without a lease, so selecting never pins a row. Subclass and override
/// <see cref="SelectTemplateForKind"/> (generated selectors do), or fill <see cref="Templates"/> in XAML:
/// <code>
/// &lt;dl:DeltaSlotTemplateSelector x:Key="Rows" PlaceholderTemplate="{StaticResource Placeholder}"&gt;
///   &lt;dl:KindTemplate Kind="0" Template="{StaticResource Message}" /&gt;
/// &lt;/dl:DeltaSlotTemplateSelector&gt;
/// </code>
/// </summary>
[ContentProperty(Name = nameof(Templates))]
public class DeltaSlotTemplateSelector : DataTemplateSelector
{
    private Dictionary<int, DataTemplate?>? _byKind;
    private int _builtFor = -1;

    public DataTemplate? PlaceholderTemplate { get; set; }

    /// <summary>Used when no template matches a kind, and for items that are not <see cref="DeltaSlot"/>.</summary>
    public DataTemplate? DefaultTemplate { get; set; }

    public IList<KindTemplate> Templates { get; } = new List<KindTemplate>();

    protected virtual DataTemplate? SelectTemplateForKind(int kind)
    {
        if (kind < 0) return PlaceholderTemplate;
        if (_byKind == null || _builtFor != Templates.Count)
        {
            var map = new Dictionary<int, DataTemplate?>();
            foreach (var t in Templates) map[t.Kind] = t.Template;
            _byKind = map;
            _builtFor = Templates.Count;
        }
        return _byKind.TryGetValue(kind, out var template) ? template : DefaultTemplate;
    }

    private DataTemplate? Select(object? item)
    {
        if (item is not DeltaSlot slot) return DefaultTemplate ?? PlaceholderTemplate;
        return SelectTemplateForKind(slot.IsLoaded ? slot.Kind : -1) ?? DefaultTemplate;
    }

    // WinUI treats a null result as "no template"; the base signatures are not annotated nullable.
    protected override DataTemplate SelectTemplateCore(object item) => Select(item)!;

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) => Select(item)!;

    /// <summary>Re-selects the template of <paramref name="container"/> after its slot's kind changed (used by the binding).</summary>
    internal void Reselect(ContentControl container, DeltaSlot slot)
    {
        var template = Select(slot);
        if (!ReferenceEquals(container.ContentTemplate, template)) container.ContentTemplate = template;
    }
}
