using Microsoft.UI.Xaml.Data;

namespace Latenighthack.DeltaList.WinUI;

/// <summary>
/// Grouped (sectioned) lists. A <see cref="DeltaSection"/> is itself the list of its slots, so no ItemsPath is needed:
/// <code>
/// &lt;Page.Resources&gt;
///   &lt;CollectionViewSource x:Key="Grouped" Source="{x:Bind ViewModel.Sections}" IsSourceGrouped="True" /&gt;
/// &lt;/Page.Resources&gt;
/// &lt;ListView ItemsSource="{Binding Source={StaticResource Grouped}}" dl:DeltaList.Enabled="True"
///           ItemTemplateSelector="{StaticResource RowSelector}"&gt;
///   &lt;ListView.GroupStyle&gt;
///     &lt;GroupStyle HidesIfEmpty="False"&gt;
///       &lt;GroupStyle.HeaderTemplate&gt;
///         &lt;DataTemplate&gt;&lt;TextBlock Text="{Binding Header.Value.Title}" /&gt;&lt;/DataTemplate&gt;
///       &lt;/GroupStyle.HeaderTemplate&gt;
///     &lt;/GroupStyle&gt;
///   &lt;/ListView.GroupStyle&gt;
/// &lt;/ListView&gt;
/// </code>
/// The header template's DataContext is the <see cref="DeltaSection"/>; bind to <c>Header.Value</c>. Headers stay
/// pinned by the collection, so the binding never leases them. Sticky headers are the ItemsStackPanel default.
/// An empty section keeps its header, as on the other platforms: leave <c>HidesIfEmpty</c> at <c>False</c>.
/// </summary>
public static class DeltaGrouping
{
    /// <summary>A grouped <see cref="CollectionViewSource"/> over <paramref name="sections"/>, for code-built UI.</summary>
    public static CollectionViewSource CreateViewSource(SectionedDeltaCollection sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return new CollectionViewSource { Source = sections, IsSourceGrouped = true };
    }
}
