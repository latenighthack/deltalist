using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DeltaList.Demo.Pages;

public sealed partial class PaginatedPage : Page
{
    public PaginatedModel Model { get; } = new();

    public PaginatedPage()
    {
        InitializeComponent();
    }

    private void OnToggle2(object sender, RoutedEventArgs e) => Model.ToggleDivisor(2);
    private void OnToggle3(object sender, RoutedEventArgs e) => Model.ToggleDivisor(3);
    private void OnToggle5(object sender, RoutedEventArgs e) => Model.ToggleDivisor(5);

    private void OnUnloaded(object sender, RoutedEventArgs e) => Model.Dispose();
}
