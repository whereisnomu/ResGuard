using System.IO;
using System.ComponentModel;
using System.Globalization;
using ResGuard.Core.Watchdog;

namespace ResGuard.Gui;

/// <summary>
/// Headless watchdog entry point. It is the same executable as the GUI, started as a
/// separate process so it survives a GUI crash.
/// </summary>
internal static class WatchdogMode
{
    public static int Run(string[] args)
    {
        string logPath = Path.Combine(Path.GetTempPath(), "ResGuard", "watchdog-bootstrap.log");
        try
        {
            WatchdogOptions options = Parse(args);
            string? directory = Path.GetDirectoryName(Path.GetFullPath(options.JournalPath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
                logPath = Path.Combine(directory, "watchdog.log");
            }

            using var writer = new StreamWriter(logPath, append: true) { AutoFlush = true };
            void Log(string message)
            {
                string line = $"{DateTimeOffset.Now:O} [pid {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}] {message}";
                writer.WriteLine(line);
                Console.WriteLine(line);
            }

            Log("watchdog process started");
            WatchdogOutcome outcome = WatchdogRunner.Run(options, Log);
            Log(
                $"watchdog finished: reason={outcome.Reason}, rolledBack={outcome.RolledBack}, " +
                $"exit={outcome.ExitCode}, actions=[{string.Join("; ", outcome.Actions)}]");
            return outcome.ExitCode;
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            Win32Exception or
            InvalidOperationException or
            IOException or
            UnauthorizedAccessException or
            TimeoutException or
            System.Text.Json.JsonException)
        {
            TryWrite(logPath, $"{DateTimeOffset.Now:O} watchdog failed: {ex}{Environment.NewLine}");
            return 4;
        }
    }

    private static WatchdogOptions Parse(string[] args)
    {
        int? parentPid = null;
        int? targetPid = null;
        string? jobName = null;
        string? journal = null;
        string? heartbeat = null;
        string? shutdown = null;
        int heartbeatTimeout = 1000;
        int deadline = 1000;
        bool terminate = true;

        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--parent-pid":
                    parentPid = ParseInt(Next(args, ref index));
                    break;
                case "--target-pid":
                    targetPid = ParseInt(Next(args, ref index));
                    break;
                case "--job-name":
                    jobName = Next(args, ref index);
                    break;
                case "--journal":
                    journal = Next(args, ref index);
                    break;
                case "--heartbeat":
                    heartbeat = Next(args, ref index);
                    break;
                case "--shutdown":
                    shutdown = Next(args, ref index);
                    break;
                case "--heartbeat-timeout":
                    heartbeatTimeout = ParseInt(Next(args, ref index));
                    break;
                case "--deadline":
                    deadline = ParseInt(Next(args, ref index));
                    break;
                case "--keep-target":
                    terminate = false;
                    break;
                default:
                    throw new ArgumentException($"Unknown watchdog option '{args[index]}'.");
            }
        }

        if (parentPid is null || journal is null)
        {
            throw new ArgumentException("Watchdog requires --parent-pid and --journal.");
        }

        return new WatchdogOptions
        {
            ParentProcessId = parentPid.Value,
            TargetProcessId = targetPid,
            JobName = jobName,
            JournalPath = journal,
            HeartbeatEventName = heartbeat,
            ShutdownEventName = shutdown,
            HeartbeatTimeoutMilliseconds = heartbeatTimeout,
            RollbackDeadlineMilliseconds = deadline,
            TerminateTargetOnRollback = terminate,
        };
    }

    private static string Next(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Option '{args[index]}' requires a value.");
        }

        return args[++index];
    }

    private static int ParseInt(string text)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new ArgumentException($"Expected an integer, got '{text}'.");
    }

    private static void TryWrite(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, text);
        }
        catch (IOException)
        {
            // Diagnostics must never mask the original failure.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
