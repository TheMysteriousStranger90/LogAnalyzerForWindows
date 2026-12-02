using System.Runtime.Versioning;
using Avalonia;
using Avalonia.ReactiveUI;
using LogAnalyzerForWindows.Services;

[assembly: SupportedOSPlatform("windows")]

namespace LogAnalyzerForWindows;

internal sealed class Program
{
    /// <summary>
    /// How long an elevated instance waits for the instance that started it to exit.
    /// </summary>
    private static readonly TimeSpan ElevatedRestartWait = TimeSpan.FromSeconds(15);

    public static SingleInstanceService? SingleInstance { get; private set; }

    /// <remarks>
    /// The application starts with the user's rights (app.manifest: asInvoker). Administrator rights are requested
    /// on demand from the UI. The old "--no-elevate" argument is accepted and ignored for compatibility.
    /// </remarks>
    [STAThread]
    public static void Main(string[] args)
    {
        var isElevatedRestart = args.Contains(ElevationService.AfterElevationArgument, StringComparer.OrdinalIgnoreCase);

        SingleInstance = new SingleInstanceService();

        try
        {
            if (!SingleInstance.TryStart(isElevatedRestart ? ElevatedRestartWait : TimeSpan.Zero))
            {
                return;
            }

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            SingleInstance.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .UseReactiveUI();
}
