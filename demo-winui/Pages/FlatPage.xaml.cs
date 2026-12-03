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

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Model.Items.Count > 0) Model.Remove(0);
    }

    private void OnMove(object sender, RoutedEventArgs e)
    {
        if (Model.Items.Count > 1) Model.Move(0, Model.Items.Count - 1);
    }

    private void OnShuffle(object sender, RoutedEventArgs e) => Model.Shuffle();

    private void OnViewToggled(object sender, RoutedEventArgs e)
    {
        var repeater = RepeaterToggle.IsOn;
        List.Visibility = repeater ? Visibility.Collapsed : Visibility.Visible;
        RepeaterScroll.Visibility = repeater ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Model.Dispose();
}
