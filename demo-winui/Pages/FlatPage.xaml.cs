using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DeltaList.Demo.Pages;

public sealed partial class FlatPage : Page
{
    public FlatModel Model { get; } = new(emptyState: false);

    public FlatPage()
    {
        InitializeComponent();
    }

    private void OnAdd(object sender, RoutedEventArgs e) => Model.Add();

    private void OnBatchAdd(object sender, RoutedEventArgs e) => Model.BatchAdd();

    private void OnRemoveFirst(object sender, RoutedEventArgs e)
    {
        if (Model.Items.Count > 0) Model.Remove(0);
    }

    private void OnRemoveLast(object sender, RoutedEventArgs e)
    {
        if (Model.Items.Count > 0) Model.Remove(Model.Items.Count - 1);
    }

    private void OnInsertBefore(object sender, RoutedEventArgs e)
    {
        if (Model.Items.Count > 0) Model.InsertBefore(0);
    }

    private void OnInsertAfter(object sender, RoutedEventArgs e)
    {
        if (Model.Items.Count > 0) Model.InsertAfter(Model.Items.Count - 1);
    }

    private void OnClear(object sender, RoutedEventArgs e) => Model.Clear();

    private void OnViewToggled(object sender, RoutedEventArgs e)
    {
        var repeater = RepeaterToggle.IsOn;
        List.Visibility = repeater ? Visibility.Collapsed : Visibility.Visible;
        RepeaterScroll.Visibility = repeater ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Model.Dispose();
}
