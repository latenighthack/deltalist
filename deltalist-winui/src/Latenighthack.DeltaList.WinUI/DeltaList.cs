using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Latenighthack.DeltaList.WinUI;

/// <summary>
/// <c>dl:DeltaList.Enabled="True"</c> on a ListView, GridView or ItemsRepeater whose ItemsSource is a
/// <see cref="DeltaCollection"/> (or grouped sections, see <see cref="DeltaGrouping"/>): containers lease the rows they
/// show, release them when recycled or when the control unloads, and the realized range drives paging.
/// <code>
/// &lt;ListView ItemsSource="{x:Bind ViewModel.Results}"
///           dl:DeltaList.Enabled="True"
///           ItemTemplateSelector="{StaticResource SearchResultsTemplateSelector}" /&gt;
/// </code>
/// Templates bind to <see cref="DeltaSlot.Value"/> (and <see cref="DeltaSlot.IsLoaded"/> for placeholders). Items that
/// are not <see cref="DeltaSlot"/> are ignored.
/// </summary>
public static class DeltaList
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(DeltaList), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    private static readonly ConditionalWeakTable<FrameworkElement, ContainerBinding> Bindings = new();

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        var enabled = (bool)e.NewValue;
        if (enabled)
        {
            if (Bindings.TryGetValue(element, out _)) return;
            ContainerBinding binding = element switch
            {
                ListViewBase listView => new ListViewBaseBinding(listView),
                ItemsRepeater repeater => new ItemsRepeaterBinding(repeater),
                _ => throw new NotSupportedException($"DeltaList.Enabled supports ListViewBase and ItemsRepeater, not {element.GetType().Name}."),
            };
            Bindings.Add(element, binding);
            binding.Start();
        }
        else if (Bindings.TryGetValue(element, out var binding))
        {
            Bindings.Remove(element);
            binding.Stop();
        }
    }

    /// <summary>The number of rows <paramref name="element"/>'s containers currently hold leases on (0 when not enabled).</summary>
    public static int GetRealizedCount(FrameworkElement element) =>
        Bindings.TryGetValue(element, out var b) ? b.HeldCount : 0;
}
