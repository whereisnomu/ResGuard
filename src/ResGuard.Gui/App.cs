using System.IO;
using System.Windows;

namespace ResGuard.Gui;

public sealed class App : Application
{
    internal static ThemeKind StartupTheme { get; private set; } = ThemeKind.Light;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--watchdog")
        {
            return WatchdogMode.Run(args[1..]);
        }

        if (args.Length > 0 && args[0] == "--launch")
        {
            return HeadlessLaunch.Run(args[1..]);
        }

        int themeIndex = Array.IndexOf(args, "--theme");
        if (themeIndex >= 0 && themeIndex + 1 < args.Length)
        {
            StartupTheme = args[themeIndex + 1].ToUpperInvariant() switch
            {
                "DARK" => ThemeKind.Dark,
                "RETRO" => ThemeKind.Retro,
                _ => ThemeKind.Light,
            };
        }

        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            WriteCrashLog(eventArgs.ExceptionObject as Exception);

        var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, eventArgs) =>
        {
            WriteCrashLog(eventArgs.Exception);
            MessageBox.Show(
                "Произошла ошибка: " + eventArgs.Exception.Message,
                "ResGuard",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            eventArgs.Handled = true;
        };

        return app.Run(new MainWindow());
    }

    private static void WriteCrashLog(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            string directory = Path.Combine(Path.GetTempPath(), "ResGuard");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "crash.log"),
                $"{DateTimeOffset.Now:O} {exception}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
