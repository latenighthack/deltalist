using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.UI.Xaml;

namespace Latenighthack.DeltaList.WinUI.Tests;

public partial class UnitTestApp : Application
{
    private readonly string[] _args;

    public UnitTestApp(string[] args)
    {
        _args = args;
        UnhandledException += (_, e) => Console.Error.WriteLine("XAML unhandled: " + e.Message + " hr=0x" + e.Exception.HResult.ToString("X8") + "\n" + e.Exception);
        DebugSettings.XamlResourceReferenceFailed += (_, e) => Console.Error.WriteLine("XAML resource reference failed: " + e.Message);
        DebugSettings.BindingFailed += (_, e) => Console.Error.WriteLine("XAML binding failed: " + e.Message);
        InitializeComponent();
    }

    /// <summary>The window tests place controls in.</summary>
    public static Window? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Console.WriteLine("OnLaunched");
        // No XamlControlsResources: merging them (from App.xaml or in code) fails here with "Cannot find a resource with
        // the given key: AcrylicBackgroundFillColorDefaultBrush" in this unpackaged, self-contained app. The controls'
        // built-in default styles (generic.xaml) are enough for these tests.
        try { MainWindow = new UnitTestAppWindow(); }
        catch (Exception e) { Console.Error.WriteLine("Window creation failed hr=0x" + e.HResult.ToString("X8") + ": " + e); throw; }
        MainWindow.Activate();

        // The runtime posts native callbacks to the UI thread; the tests' source factory may need it initialized.
        TestSources.OnAppLaunched(MainWindow.DispatcherQueue);

        var queue = MainWindow.DispatcherQueue;

        // Run the testing platform off the UI thread so async test bodies can await UI turns without deadlocking.
        _ = Task.Run(async () =>
        {
            var code = 1;
            try
            {
                var builder = await TestApplication.CreateBuilderAsync(_args);
                builder.AddMSTest(() => new[] { typeof(UnitTestApp).Assembly });
                builder.AddTrxReportProvider();
                using var app = await builder.BuildAsync();
                code = await app.RunAsync();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Test run crashed: " + e);
            }
            Program.ExitCode = code;
            queue.TryEnqueue(() => Exit());
        });
    }
}
