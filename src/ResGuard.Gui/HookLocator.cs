using System.IO;

namespace ResGuard.Gui;

internal static class HookLocator
{
    public static string? Find()
    {
        string? configured = Environment.GetEnvironmentVariable("RESGUARD_HOOK_DLL");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        string local = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
        return File.Exists(local) ? local : null;
    }
}
