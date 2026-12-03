using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DeltaList.Demo.Pages;

public sealed partial class SectionedPage : Page
{
    public SectionedModel Model { get; } = new();

    public SectionedPage()
    {
        InitializeComponent();
    }

    private void OnAddSection(object sender, RoutedEventArgs e) => Model.AddSection();

    private void OnRemoveSection(object sender, RoutedEventArgs e)
    {
        if (Model.Sections.Count > 0) Model.RemoveSection(Model.Sections.Count - 1);
    }

    private void OnAddItem(object sender, RoutedEventArgs e)
    {
        if (Model.Sections.Count > 0) Model.AddItem(0);
    }

    private void OnRemoveItem(object sender, RoutedEventArgs e)
    {
        if (Model.Sections.Count > 0 && Model.Sections[0].Count > 0) Model.RemoveItem(0, 0);
    }

    private void OnClear(object sender, RoutedEventArgs e) => Model.Clear();

    private void OnMoveSection(object sender, RoutedEventArgs e)
    {
        if (Model.Sections.Count > 1) Model.MoveSection(0, Model.Sections.Count - 1);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Model.Dispose();
}
