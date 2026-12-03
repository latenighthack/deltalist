using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using DeltaList.Demo.Pages;

namespace DeltaList.Demo;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        var page = item.Tag switch
        {
            "flat" => typeof(FlatPage),
            "paginated" => typeof(PaginatedPage),
            "sectioned" => typeof(SectionedPage),
            "empty" => typeof(EmptyRowPage),
            _ => null,
        };
        if (page != null) ContentFrame.Navigate(page);
    }
}
