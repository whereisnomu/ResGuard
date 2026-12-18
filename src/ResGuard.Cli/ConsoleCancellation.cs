using System.ComponentModel;
using ResGuard.Core.Launch;

namespace ResGuard.Cli;

/// <summary>
/// Ctrl+C handling: with kill-on-close the governed tree is terminated;
/// otherwise the launcher exits and the job handle closes, releasing the limits.
/// </summary>
internal sealed class ConsoleCancellation : IDisposable
{
    private readonly LaunchResult _result;
    private readonly bool _killOnClose;
    private readonly ConsoleCancelEventHandler _handler;
    private bool _requested;

    public ConsoleCancellation(LaunchResult result, bool killOnClose)
    {
        _result = result;
        _killOnClose = killOnClose;
        _handler = OnCancel;
        Console.CancelKeyPress += _handler;
    }

    public void Dispose() => Console.CancelKeyPress -= _handler;

    private void OnCancel(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        if (_requested)
        {
            return;
        }

        _requested = true;

        if (_killOnClose)
        {
            Console.Error.WriteLine("[resguard] Ctrl+C: terminating the governed process tree.");
            try
            {
                _result.Terminate(130);
            }
            catch (Win32Exception ex)
            {
                Console.Error.WriteLine($"[resguard] {ex.Message}");
            }
        }
        else
        {
            Console.Error.WriteLine("[resguard] Ctrl+C: releasing limits; the target keeps running.");
            try
            {
                _result.ReleaseLimits();
            }
            catch (Win32Exception ex)
            {
                Console.Error.WriteLine($"[resguard] {ex.Message}");
            }

            Environment.Exit(130);
        }
    }
}
