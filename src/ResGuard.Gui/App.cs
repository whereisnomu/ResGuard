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

        var app = new App();
        return app.Run(new MainWindow());
    }
}
