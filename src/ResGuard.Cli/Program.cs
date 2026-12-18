using System.ComponentModel;
using System.Text.Json;

namespace ResGuard.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return CliApplication.Run(args);
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            InvalidOperationException or
            IOException or
            Win32Exception or
            NotSupportedException or
            UnauthorizedAccessException or
            JsonException)
        {
            Console.Error.WriteLine($"resguard: {ex.Message}");
            return 2;
        }
    }
}
