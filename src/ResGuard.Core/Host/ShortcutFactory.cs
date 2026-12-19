using System.Runtime.InteropServices;
using System.Text;

namespace ResGuard.Core.Host;

/// <summary>Creates Windows .lnk shortcuts through the shell's IShellLinkW COM interface.</summary>
public static class ShortcutFactory
{
    public static void Create(
        string shortcutPath,
        string targetPath,
        string arguments = "",
        string? workingDirectory = null,
        string? description = null,
        string? iconPath = null,
        int iconIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        string fullShortcutPath = Path.GetFullPath(shortcutPath);
        string? directory = Path.GetDirectoryName(fullShortcutPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        object? linkObject = null;
        try
        {
            linkObject = new ShellLink();
            var link = (IShellLinkW)linkObject;
            link.SetPath(Path.GetFullPath(targetPath));
            link.SetArguments(arguments);
            if (workingDirectory is not null)
            {
                link.SetWorkingDirectory(workingDirectory);
            }

            if (description is not null)
            {
                link.SetDescription(description);
            }

            if (iconPath is not null)
            {
                link.SetIconLocation(iconPath, iconIndex);
            }

            ((IPersistFile)link).Save(fullShortcutPath, fRemember: true);
        }
        finally
        {
            if (linkObject is not null && Marshal.IsComObject(linkObject))
            {
                Marshal.FinalReleaseComObject(linkObject);
            }
        }
    }

    /// <summary>Reads the target path and arguments from an existing .lnk file.</summary>
    public static (string TargetPath, string Arguments) Resolve(string shortcutPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutPath);
        string fullPath = Path.GetFullPath(shortcutPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"Shortcut was not found: {fullPath}", fullPath);
        }

        object? linkObject = null;
        try
        {
            linkObject = new ShellLink();
            ((IPersistFile)linkObject).Load(fullPath, 0);
            var link = (IShellLinkW)linkObject;

            var target = new StringBuilder(1024);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            var arguments = new StringBuilder(1024);
            link.GetArguments(arguments, arguments.Capacity);

            return (target.ToString(), arguments.ToString());
        }
        finally
        {
            if (linkObject is not null && Marshal.IsComObject(linkObject))
            {
                Marshal.FinalReleaseComObject(linkObject);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink
    {
    }

    // Vtable order must match shobjidl_core.h exactly: unused slots are still declared.
    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);

        void GetIDList(out IntPtr ppidl);

        void SetIDList(IntPtr pidl);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

        void GetHotkey(out ushort pwHotkey);

        void SetHotkey(ushort wHotkey);

        void GetShowCmd(out int piShowCmd);

        void SetShowCmd(int iShowCmd);

        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

        void Resolve(IntPtr hwnd, uint fFlags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);

        [PreserveSig]
        int IsDirty();

        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);

        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);

        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);

        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
}
