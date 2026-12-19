using System.IO;

namespace ResGuard.Gui;

/// <summary>Path of this application's executable, used for watchdog and shortcut targets.</summary>
internal static class SelfPath
{
    public static string Resolve()
    {
        // AppContext.BaseDirectory works for both normal and single-file publishes;
        // Assembly.Location is empty in a single-file app.
        string candidate = Path.Combine(AppContext.BaseDirectory, "ResGuard.Gui.exe");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        return Environment.ProcessPath ?? candidate;
    }
}
