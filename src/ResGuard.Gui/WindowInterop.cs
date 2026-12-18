using System.Runtime.InteropServices;

namespace ResGuard.Gui;

internal static class WindowInterop
{
    private const int GwlExstyle = -20;
    private const int WsExTransparent = 0x0000_0020;
    private const int WsExToolWindow = 0x0000_0080;
    private const int WsExLayered = 0x0008_0000;
    private const int WsExNoActivate = 0x0800_0000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    public static void MakeClickThrough(IntPtr hwnd)
    {
        IntPtr style = GetWindowLongPtr(hwnd, GwlExstyle);
        long updated = style.ToInt64() | WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExstyle, new IntPtr(updated));
    }
}
