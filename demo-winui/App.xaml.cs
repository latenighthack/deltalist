using Latenighthack.DeltaList.WinUI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DeltaList.Demo;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Once, on the UI thread, before any list is collected. The native library comes from the
        // DeltaListNativeLibrary MSBuild property (see DemoWinUI.csproj).
        DeltaListWinUI.Initialize(DispatcherQueue.GetForCurrentThread());

        _window = new MainWindow();
        _window.Activate();
    }
}
