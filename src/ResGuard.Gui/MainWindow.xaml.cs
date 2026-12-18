using System.IO;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ResGuard.Core.Graphics;
using ResGuard.Core.Host;
using ResGuard.Core.Launch;
using ResGuard.Core.Validation;
using ResGuard.Core.Watchdog;

namespace ResGuard.Gui;

public partial class MainWindow : Window
{
    private LaunchSession? _session;
    private HookChannel? _hookChannel;
    private OverlayWindow? _overlay;
    private RegistryValueSnapshot? _gpuSnapshot;
    private bool _gpuApplied;

    public MainWindow()
    {
        InitializeComponent();

        int defaultCores = Math.Max(1, Math.Min(2, Environment.ProcessorCount - 1));
        CoreCountBox.Text = defaultCores.ToString(CultureInfo.InvariantCulture);
        CpuPercentBox.Text = "60";
        RamBox.Text = "1024";

        Log($"Машина: {Environment.ProcessorCount} логических CPU, {SystemInfo.GetTotalRamMegabytes()} МБ RAM.");
        Log("Перетащите .exe в окно или укажите путь вручную.");
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите целевой .exe",
            Filter = "Исполняемые файлы (*.exe)|*.exe|Все файлы (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            TargetBox.Text = dialog.FileName;
            Log($"Выбрано: {dialog.FileName}");
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        string? executable = files.FirstOrDefault(
            file => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (executable is null)
        {
            Log("Нужен файл .exe.");
            return;
        }

        TargetBox.Text = executable;
        Log($"Перетащено: {executable}");
    }

    private void OnCoreCountChanged(object sender, TextChangedEventArgs e)
    {
        if (MinCpuHint is null || CoreCountBox is null)
        {
            return;
        }

        if (int.TryParse(CoreCountBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cores) && cores > 0)
        {
            double minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(cores);
            MinCpuHint.Text = $"Минимум CPU: {minimum.ToString("0.###", CultureInfo.InvariantCulture)}% (5% одного ядра)";
        }
        else
        {
            MinCpuHint.Text = "Минимум CPU: 5% одного ядра";
        }
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (_session is not null)
        {
            return;
        }

        try
        {
            LaunchPlan plan = LaunchPlan.Create(BuildOptions());
            Log(
                $"План: {plan.SelectedCoreCount} ядр(а), " +
                $"CPU {(plan.Options.CpuPercent is double cpu ? cpu.ToString(CultureInfo.InvariantCulture) + "%" : "без лимита")}, " +
                $"RAM {(plan.JobMemoryLimitBytes > 0 ? plan.JobMemoryLimitBytes / (1024 * 1024) + " МБ" : "без лимита")}.");

            LaunchSession session = LaunchSession.Start(plan);
            _session = session;
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            StatusText.Text = $"Работает: PID {session.ProcessId}";
            Log($"Запущено: PID {session.ProcessId}, Job '{session.JobName}'.");
            Log("Watchdog активен: при зависании или падении ResGuard цель будет завершена, лимиты освобождены.");

            try
            {
                StartGraphics(session, plan.Options.ExecutablePath);
            }
            catch (Exception ex) when (ex is
                ArgumentException or
                IOException or
                Win32Exception or
                NotSupportedException or
                InvalidOperationException or
                UnauthorizedAccessException or
                TimeoutException)
            {
                Log($"Графика: {ex.Message}");
                MessageBox.Show(this, ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _ = WaitForExitAsync(session);
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            IOException or
            Win32Exception or
            NotSupportedException or
            InvalidOperationException or
            UnauthorizedAccessException)
        {
            Log($"Ошибка: {ex.Message}");
            MessageBox.Show(this, ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        CleanupSession(terminateTarget: KillOnCloseCheck.IsChecked == true);
    }

    private void OnCreateShortcut(object sender, RoutedEventArgs e)
    {
        try
        {
            LaunchPlan plan = LaunchPlan.Create(BuildOptions());
            var dialog = new SaveFileDialog
            {
                Title = "Сохранить ярлык",
                Filter = "Ярлык (*.lnk)|*.lnk",
                FileName = Path.GetFileNameWithoutExtension(plan.Options.ExecutablePath) + " (ResGuard).lnk",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                AddExtension = true,
                DefaultExt = ".lnk",
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            string arguments = BuildShortcutArguments(plan);
            ShortcutFactory.Create(
                dialog.FileName,
                SelfPath.Resolve(),
                arguments,
                workingDirectory: Path.GetDirectoryName(plan.Options.ExecutablePath),
                description: "Запуск приложения с лимитами ResGuard",
                iconPath: plan.Options.ExecutablePath);

            Log($"Ярлык создан: {dialog.FileName}");
            Log($"Аргументы: {arguments}");
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            IOException or
            Win32Exception or
            NotSupportedException or
            InvalidOperationException or
            UnauthorizedAccessException)
        {
            Log($"Ошибка: {ex.Message}");
            MessageBox.Show(this, ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_session is null)
        {
            return;
        }

        bool kill = KillOnCloseCheck.IsChecked == true;
        if (!kill)
        {
            MessageBoxResult answer = MessageBox.Show(
                this,
                "Цель продолжит работу без лимитов. Закрыть ResGuard?",
                "ResGuard",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        CleanupSession(terminateTarget: kill);
    }

    private LaunchOptions BuildOptions()
    {
        string target = TargetBox.Text.Trim().Trim('"');
        if (target.Length == 0)
        {
            throw new ArgumentException("Укажите путь к .exe.");
        }

        int cores = ParseInt(CoreCountBox.Text, "ядер");
        if (cores < 1)
        {
            throw new ArgumentException("Число ядер должно быть не меньше 1.");
        }

        return new LaunchOptions
        {
            ExecutablePath = target,
            CoreIndices = Enumerable.Range(0, cores).ToList(),
            CpuPercent = ParseDouble(CpuPercentBox.Text, "CPU %"),
            RamMegabytes = ParseULong(RamBox.Text, "RAM МБ"),
            KillOnJobClose = KillOnCloseCheck.IsChecked == true,
        };
    }

    private async Task WaitForExitAsync(LaunchSession session)
    {
        while (!session.IsStopped)
        {
            try
            {
                if (session.HasExited)
                {
                    break;
                }
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            await Task.Delay(250);
        }

        if (session.IsStopped)
        {
            return;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            Log($"Цель завершилась с кодом {session.ExitCode}.");
            CleanupSession(terminateTarget: false);
        });
    }

    private void CleanupSession(bool terminateTarget)
    {
        LaunchSession? session = _session;
        _session = null;
        if (session is null)
        {
            return;
        }

        StopGraphics();

        try
        {
            session.Stop(terminateTarget);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log($"Очистка: {ex.Message}");
        }
        finally
        {
            session.Dispose();
        }

        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
        StatusText.Text = "Готово";
        Log(terminateTarget
            ? "Цель завершена."
            : "Лимиты сняты; цель (если ещё жива) продолжает работу.");
    }

    private void StartGraphics(LaunchSession session, string targetPath)
    {
        GpuPreference preference = (GpuPreference)GpuPreferenceBox.SelectedIndex;
        if (preference != GpuPreference.SystemDefault)
        {
            RegistryValueSnapshot snapshot = UserGpuPreferences.Capture(targetPath);
            session.AppendJournal(snapshot);
            UserGpuPreferences.Apply(targetPath, preference);
            _gpuSnapshot = snapshot;
            _gpuApplied = true;
            Log($"GPU preference -> {preference} (watchdog восстановит при сбое).");
        }

        bool antiCheatBlocked = false;
        if (HookCheck.IsChecked == true)
        {
            AntiCheatReport live = AntiCheatDetector.Inspect(session.ProcessId);
            AntiCheatReport disk = AntiCheatDetector.InspectDirectory(targetPath);
            if (live.IsProtected || live.InspectionFailed || disk.IsProtected || disk.InspectionFailed)
            {
                string reason = live.IsProtected || live.InspectionFailed ? live.Reason : disk.Reason;
                Log($"DLL-инъекция отключена: {reason}. Режим «Только CPU/RAM».");
                HookCheck.IsChecked = false;
                antiCheatBlocked = true;
            }
            else
            {
                string hookDll = HookLocator.Find()
                    ?? throw new FileNotFoundException(
                        "ResGuard.Hook.dll не найден. Соберите native-часть: scripts\\build-native.ps1.");
                IntPtr module = DllInjector.Inject(session.ProcessId, hookDll);
                _hookChannel = HookChannel.Open(session.ProcessId, TimeSpan.FromSeconds(10));
                HookStats stats = _hookChannel.Read();
                if (stats.Status != HookStatus.Ready)
                {
                    throw new InvalidOperationException($"Hook status: {stats.Status}.");
                }

                uint fps = (uint)Math.Min(ParseULong(FpsLimitBox.Text, "FPS"), 1000);
                _hookChannel.TargetFps = fps;
                _hookChannel.LimiterEnabled = true;
                Log($"Hook DLL загружена (base 0x{module.ToInt64():X}); FPS cap = {fps}.");
            }
        }

        if (OverlayCheck.IsChecked == true && !antiCheatBlocked)
        {
            _overlay = new OverlayWindow(session.ProcessId, _hookChannel);
            _overlay.Show();
            Log("Оверлей включён.");
        }
        else if (antiCheatBlocked)
        {
            OverlayCheck.IsChecked = false;
            Log("Оверлей не запущен из-за античита.");
        }
    }

    private void StopGraphics()
    {
        if (_overlay is not null)
        {
            _overlay.Close();
            _overlay = null;
        }

        if (_hookChannel is not null)
        {
            try
            {
                _hookChannel.LimiterEnabled = false;
            }
            catch (ObjectDisposedException)
            {
            }

            _hookChannel.Dispose();
            _hookChannel = null;
        }

        if (_gpuApplied && _gpuSnapshot is not null)
        {
            try
            {
                _gpuSnapshot.Restore();
                Log("GPU preference восстановлен.");
            }
            catch (Exception ex) when (ex is
                IOException or
                UnauthorizedAccessException or
                System.Security.SecurityException or
                InvalidOperationException)
            {
                Log($"GPU restore: {ex.Message}");
            }

            _gpuApplied = false;
            _gpuSnapshot = null;
        }
    }

    private static string BuildShortcutArguments(LaunchPlan plan)
    {
        var builder = new StringBuilder();
        builder.Append("--launch ").Append(ProcessLauncher.QuoteArgument(plan.Options.ExecutablePath));

        if (plan.AffinityRestricted)
        {
            builder.Append(" --cores ").Append(string.Join(',', plan.Options.CoreIndices));
        }

        if (plan.Options.CpuPercent is double cpu)
        {
            builder.Append(" --cpu-percent ").Append(cpu.ToString(CultureInfo.InvariantCulture));
        }

        if (plan.JobMemoryLimitBytes > 0)
        {
            builder.Append(" --ram-mb ")
                .Append((plan.JobMemoryLimitBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture));
        }

        if (plan.Limits.KillOnJobClose)
        {
            builder.Append(" --kill-on-close");
        }

        return builder.ToString();
    }

    private static int ParseInt(string text, string field)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new ArgumentException($"Поле «{field}»: ожидается целое число.");
    }

    private static ulong ParseULong(string text, string field)
    {
        return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value)
            ? value
            : throw new ArgumentException($"Поле «{field}»: ожидается неотрицательное целое число.");
    }

    private static double ParseDouble(string text, string field)
    {
        string normalized = text.Contains('.') ? text : text.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : throw new ArgumentException($"Поле «{field}»: ожидается число.");
    }

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }
}
