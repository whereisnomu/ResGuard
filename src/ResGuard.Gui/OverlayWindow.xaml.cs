using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ResGuard.Core.Graphics;

namespace ResGuard.Gui;

/// <summary>
/// External, click-through overlay. It reads the hook's shared memory instead of
/// rendering inside the target process, which keeps the injected DLL minimal.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly int _processId;
    private readonly HookChannel? _channel;
    private readonly DispatcherTimer _timer;
    private TimeSpan _lastCpu;
    private DateTime _lastSample;

    public OverlayWindow(int processId, HookChannel? channel)
    {
        InitializeComponent();
        _processId = processId;
        _channel = channel;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => UpdateStats();
        _timer.Start();

        SourceInitialized += (_, _) => WindowInterop.MakeClickThrough(new WindowInteropHelper(this).Handle);
        Rect work = SystemParameters.WorkArea;
        Left = work.Right - Width - 16;
        Top = work.Top + 16;
        UpdateStats();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }

    private void UpdateStats()
    {
        try
        {
            using Process process = Process.GetProcessById(_processId);
            if (process.HasExited)
            {
                StatsText.Text = "Процесс завершён";
                return;
            }

            DateTime now = DateTime.UtcNow;
            TimeSpan cpu = process.TotalProcessorTime;
            double cpuPercent = 0;
            if (_lastSample != default)
            {
                double elapsedMs = (now - _lastSample).TotalMilliseconds;
                double cpuMs = (cpu - _lastCpu).TotalMilliseconds;
                if (elapsedMs > 0)
                {
                    cpuPercent = cpuMs / elapsedMs / Environment.ProcessorCount * 100.0;
                }
            }

            _lastCpu = cpu;
            _lastSample = now;

            var lines = new List<string>
            {
                $"PID {_processId}   CPU {cpuPercent:0.0}%   RAM {process.WorkingSet64 / (1024.0 * 1024.0):0} MB",
            };

            if (_channel is not null)
            {
                HookStats stats = _channel.Read();
                lines.Add($"FPS {stats.MeasuredFps:0.0} / cap {stats.TargetFps}   frames {stats.FrameCount}");
                lines.Add($"VRAM {stats.VramUsedMegabytes:0} / {stats.VramBudgetMegabytes:0} MB");
            }
            else
            {
                lines.Add("GPU hook: off (CPU/RAM only)");
            }

            StatsText.Text = string.Join(Environment.NewLine, lines);
        }
        catch (ArgumentException)
        {
            StatsText.Text = "Процесс завершён";
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
