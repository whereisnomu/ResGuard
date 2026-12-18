using System.IO;
using System.Reflection;

namespace ResGuard.Gui;

/// <summary>Path of this application's apphost, used for watchdog and shortcut targets.</summary>
internal static class SelfPath
{
    public static string Resolve()
    {
        string entryAssembly = Assembly.GetEntryAssembly()?.Location
            ?? throw new InvalidOperationException("Entry assembly location is unavailable.");
        string apphost = Path.ChangeExtension(entryAssembly, ".exe");
        return File.Exists(apphost) ? apphost : Environment.ProcessPath ?? entryAssembly;
    }
}
