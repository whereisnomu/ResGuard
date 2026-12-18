using System.Windows;

namespace ResGuard.Gui;

public sealed class App : Application
{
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

        var app = new App();
        return app.Run(new MainWindow());
    }
}
