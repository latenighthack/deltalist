using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DeltaList.Demo.Pages;

public sealed partial class EmptyRowPage : Page
{
    public FlatModel Model { get; } = new(emptyState: true);

    public EmptyRowPage()
    {
        InitializeComponent();
    }

    private void OnAdd(object sender, RoutedEventArgs e) => Model.Add();
    private void OnBatchAdd(object sender, RoutedEventArgs e) => Model.BatchAdd();
    private void OnClear(object sender, RoutedEventArgs e) => Model.Clear();

    private void OnUnloaded(object sender, RoutedEventArgs e) => Model.Dispose();
}
