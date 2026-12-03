using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Latenighthack.DeltaList.WinUI.Tests;

public sealed partial class UnitTestAppWindow : Window
{
    public UnitTestAppWindow() => InitializeComponent();

    /// <summary>The panel test controls are placed in (set Child, then UpdateLayout).</summary>
    public Grid HostGrid => Host;
}
