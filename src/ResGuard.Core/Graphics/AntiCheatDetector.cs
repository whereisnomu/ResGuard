using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ResGuard.Core.Graphics;

public sealed record AntiCheatReport(
    bool IsProtected,
    bool InspectionFailed,
    IReadOnlyList<string> Modules,
    string Reason)
{
    public bool CanInject => !IsProtected && !InspectionFailed;
}

/// <summary>
/// Fails closed: if the target cannot be inspected, injection is refused.
/// Directory checks catch anti-cheat installs before the game is launched.
/// </summary>
public static class AntiCheatDetector
{
    private static readonly string[] KnownModules =
    [
        "easyanticheat",
        "easyanticheat_eos",
        "beservice",
        "battleye",
        "belauncher",
        "vgc",
        "vgk",
        "vgtray",
        "anticheatexpert",
        "faceit",
        "eseadriver",
        "mhyprot",
        "gameguard",
        "nprotect",
        "xigncode",
        "punkbuster",
        "equ8",
    ];

    private static readonly string[] CriticalProcesses =
    [
        "system",
        "idle",
        "smss",
        "csrss",
        "wininit",
        "services",
        "lsass",
        "winlogon",
    ];

    private static readonly string[] DirectoryTokens =
    [
        "easyanticheat",
        "battleye",
        "anticheatexpert",
        "gameguard",
        "xigncode",
        "mhyprot",
        "eseadriver",
        "vgk",
        "vgc",
        "vanguard",
    ];

    public static AntiCheatReport Inspect(int processId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);

        string processName;
        try
        {
            using Process process = Process.GetProcessById(processId);
            processName = process.ProcessName;
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"Process {processId} does not exist.", ex);
        }

        if (CriticalProcesses.Contains(processName, StringComparer.OrdinalIgnoreCase))
        {
            return new AntiCheatReport(
                true,
                false,
                [processName],
                $"'{processName}' is a critical system process");
        }

        var modules = new List<string>();
        IntPtr snapshot = GraphicsNativeMethods.CreateToolhelp32Snapshot(
            GraphicsNativeMethods.Th32csSnapModule | GraphicsNativeMethods.Th32csSnapModule32,
            (uint)processId);

        if (snapshot == GraphicsNativeMethods.InvalidHandleValue)
        {
            int error = Marshal.GetLastWin32Error();
            return new AntiCheatReport(
                true,
                true,
                [],
                $"module snapshot failed: {new Win32Exception(error).Message}");
        }

        try
        {
            var entry = new MODULEENTRY32W { dwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>() };
            if (!GraphicsNativeMethods.Module32FirstW(snapshot, ref entry))
            {
                int error = Marshal.GetLastWin32Error();
                return new AntiCheatReport(
                    true,
                    true,
                    [],
                    $"module enumeration failed: {new Win32Exception(error).Message}");
            }

            do
            {
                string moduleName = Path.GetFileNameWithoutExtension(entry.szModule);
                if (IsProtectedModuleName(moduleName))
                {
                    modules.Add(entry.szModule);
                }
            }
            while (GraphicsNativeMethods.Module32NextW(snapshot, ref entry));
        }
        finally
        {
            GraphicsNativeMethods.CloseHandle(snapshot);
        }

        return modules.Count > 0
            ? new AntiCheatReport(true, false, modules, $"anti-cheat module(s) loaded: {string.Join(", ", modules)}")
            : new AntiCheatReport(false, false, [], "no anti-cheat modules detected");
    }

    /// <summary>Checks the executable directory for known anti-cheat folders or binaries.</summary>
    public static AntiCheatReport InspectDirectory(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        string directory = Path.GetDirectoryName(Path.GetFullPath(executablePath)) ?? string.Empty;
        if (directory.Length == 0 || !Directory.Exists(directory))
        {
            return new AntiCheatReport(false, false, [], "target directory does not exist");
        }

        try
        {
            var matches = Directory
                .EnumerateFileSystemEntries(directory)
                .Select(Path.GetFileName)
                .Where(entry => entry is not null &&
                    DirectoryTokens.Any(token => entry.Contains(token, StringComparison.OrdinalIgnoreCase)))
                .Select(entry => entry!)
                .ToList();

            return matches.Count > 0
                ? new AntiCheatReport(
                    true,
                    false,
                    matches,
                    $"anti-cheat files next to the target: {string.Join(", ", matches)}")
                : new AntiCheatReport(false, false, [], "no anti-cheat files in the target directory");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return new AntiCheatReport(true, true, [], $"directory inspection failed: {ex.Message}");
        }
    }

    public static bool IsProtectedModuleName(string moduleName)
    {
        ArgumentNullException.ThrowIfNull(moduleName);
        string normalized = Path.GetFileNameWithoutExtension(moduleName);
        return KnownModules.Contains(normalized, StringComparer.OrdinalIgnoreCase);
    }
}
