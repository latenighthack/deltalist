using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Latenighthack.DeltaList.WinUI.Tests;

/// <summary>
/// Entry point of the test executable. The tests run on Microsoft.Testing.Platform (MSTest's own runner) inside this
/// process, so the WinUI app (and its registration-free Windows App SDK activation from app.manifest) is alive and
/// owns the UI thread. The platform itself runs off the UI thread; test bodies marshal onto it with <see cref="Ui.RunAsync"/>.
/// The process exit code is the testing platform's (0 = all passed).
/// </summary>
public static class Program
{
    internal static int ExitCode { get; set; } = 1;

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.Error.WriteLine("AppDomain unhandled: " + e.ExceptionObject);
        try
        {
            Console.WriteLine("Starting the WinUI test app");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                Console.WriteLine("Application.Start callback");
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new UnitTestApp(args);
            });
            Console.WriteLine("Application.Start returned");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Startup failed: " + e);
        }
        return ExitCode;
    }
}
