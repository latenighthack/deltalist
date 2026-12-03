using Microsoft.UI.Xaml;

namespace Latenighthack.DeltaList.WinUI.Tests;

public partial class UnitTestApp : Application
{
    public UnitTestApp() => InitializeComponent();

    /// <summary>The window tests place controls in.</summary>
    public static Window? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Microsoft.VisualStudio.TestPlatform.TestExecutor.UnitTestClient.CreateDefaultUI();

        MainWindow = new UnitTestAppWindow();
        MainWindow.Activate();

        Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer.UITestMethodAttribute.DispatcherQueue = MainWindow.DispatcherQueue;

        // The runtime posts native callbacks to the UI thread; the tests' source factory may need it initialized.
        TestSources.OnAppLaunched(MainWindow.DispatcherQueue);

        Microsoft.VisualStudio.TestPlatform.TestExecutor.UnitTestClient.Run(Environment.CommandLine);
    }
}
