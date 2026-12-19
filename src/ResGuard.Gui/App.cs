using System.Windows;

namespace ResGuard.Gui;

public sealed class App : Application
{
    public static bool StartupDarkTheme { get; private set; }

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
            StartupDarkTheme = string.Equals(args[themeIndex + 1], "dark", StringComparison.OrdinalIgnoreCase);
        }

        var app = new App();
        return app.Run(new MainWindow());
    }
}
