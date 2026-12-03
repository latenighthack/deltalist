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

    private void OnUnloaded(object sender, RoutedEventArgs e) => Model.Dispose();
}
