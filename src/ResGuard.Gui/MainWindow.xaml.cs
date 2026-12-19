using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using Microsoft.Win32;
using ResGuard.Core.Graphics;
using ResGuard.Core.Host;
using ResGuard.Core.Jobs;
using ResGuard.Core.Launch;
using ResGuard.Core.Presets;
using ResGuard.Core.Profiles;
using ResGuard.Core.Software;
using ResGuard.Core.Validation;
using ResGuard.Core.Watchdog;

namespace ResGuard.Gui;

public partial class MainWindow : Window
{
    private static readonly JobPriority[] PriorityValues =
    [
        JobPriority.Idle,
        JobPriority.BelowNormal,
        JobPriority.Normal,
        JobPriority.AboveNormal,
        JobPriority.High,
    ];

    private readonly string _profilePath = ProfileStore.DefaultPath;
    private readonly List<CheckBox> _coreCheckBoxes = [];
    private readonly DispatcherTimer _statsTimer;
    private string _presetPath = string.Empty;
    private PresetCatalog? _presetCatalog;
    private List<ProcessChoice> _allProcessChoices = [];
    private List<GpuAdapter> _gpuAdapters = [];
    private MemoryStatus? _memoryStatus;
    private PeArchitecture _targetArchitecture = PeArchitecture.Unknown;
    private SoftwareInfo? _detected;
    private readonly ObservableCollection<RunningSession> _sessions = [];
    private bool _suppressCategoryChange;
    private bool _suppressProfileSelection;
    private bool _suppressPresetChange;
    private ThemeKind _theme = ThemeKind.Light;

    public MainWindow()
    {
        InitializeComponent();

        _theme = App.StartupTheme;
        ApplyTheme(_theme);

        SessionsList.ItemsSource = _sessions;
        _presetPath = ResolvePresetPath();

        BuildCoreCheckBoxes();
        ConfigureSliders();
        ConfigureGpuChoices();
        ConfigureCategoryBox();
        ConfigurePerformancePresets();
        TargetBox.LostFocus += OnTargetLostFocus;
        RefreshProcesses();
        RefreshProfiles();

        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statsTimer.Tick += (_, _) => UpdateLiveStats();
        _statsTimer.Start();

        LogHardwareProfile();
        Log("Режим: одно приложение (его дерево процессов), не вся система.");
        Log("Перетащите .exe в окно или укажите путь вручную.");
    }

    // ---------------------------------------------------------------- limits

    private List<int> SelectedCores => _coreCheckBoxes
        .Where(checkBox => checkBox.IsChecked == true)
        .Select(checkBox => (int)checkBox.Tag)
        .ToList();

    private JobPriority SelectedPriority =>
        PriorityBox.SelectedIndex >= 0 && PriorityBox.SelectedIndex < PriorityValues.Length
            ? PriorityValues[PriorityBox.SelectedIndex]
            : JobPriority.Normal;

    private void BuildCoreCheckBoxes()
    {
        CoresPanel.Children.Clear();
        _coreCheckBoxes.Clear();

        int defaultCount = Math.Max(1, Math.Min(2, Environment.ProcessorCount - 1));
        HashSet<int> defaultCores = CpuTopology.DefaultCoreIndices(defaultCount).ToHashSet();
        IReadOnlyList<LogicalCpu> cpus = CpuTopology.EnumerateLogicalCpus();
        bool hybrid = cpus.Select(cpu => cpu.EfficiencyClass).Distinct().Count() > 1;
        byte highestClass = cpus.Count > 0 ? cpus.Max(cpu => cpu.EfficiencyClass) : (byte)0;
        Dictionary<int, LogicalCpu> byLogical = cpus.ToDictionary(cpu => cpu.LogicalIndex);

        for (int core = 0; core < Math.Min(Environment.ProcessorCount, 64); core++)
        {
            string label = core.ToString(CultureInfo.InvariantCulture);
            string toolTip = $"Логический CPU {core}";
            if (byLogical.TryGetValue(core, out LogicalCpu? info) && info is not null)
            {
                label = hybrid
                    ? $"{core.ToString(CultureInfo.InvariantCulture)} {(info.EfficiencyClass == highestClass ? "P" : "E")}"
                    : core.ToString(CultureInfo.InvariantCulture);
                toolTip =
                    $"Логический CPU {core}, физическое ядро {info.PhysicalCore}, " +
                    $"класс эффективности {info.EfficiencyClass}";
            }

            var checkBox = new CheckBox
            {
                Content = label,
                Tag = core,
                IsChecked = defaultCores.Contains(core),
                Margin = new Thickness(0, 0, 14, 4),
                MinWidth = 46,
                ToolTip = toolTip,
            };
            checkBox.Checked += OnCoreSelectionChanged;
            checkBox.Unchecked += OnCoreSelectionChanged;
            _coreCheckBoxes.Add(checkBox);
            CoresPanel.Children.Add(checkBox);
        }

        UpdateCoreSummary();
    }

    private void ConfigureSliders()
    {
        MemoryStatus memory = MemoryStatus.Query();
        _memoryStatus = memory;
        ulong sliderMax = Math.Max(512, Math.Min(32768, memory.TotalMegabytes / 512 * 512));
        RamSlider.Maximum = sliderMax;
        RamSlider.Value = Math.Min(1024, sliderMax);
        UpdateRamSummary();
        UpdateFpsSummary();
    }

    private void LogHardwareProfile()
    {
        try
        {
            CpuTopology topology = CpuTopology.Detect();
            CpuIdentity identity = CpuIdentity.Detect();
            MemoryStatus memory = MemoryStatus.Query();
            PowerProfile power = PowerProfile.Detect();
            _memoryStatus = memory;

            Log($"CPU: {SystemInfo.GetProcessorName() ?? "?"}");
            Log(
                $"  {topology.PhysicalCores} ядер / {topology.LogicalProcessors} потоков · " +
                $"SMT {(topology.SmtEnabled ? "да" : "нет")} · L2 {FormatMegabytes(topology.L2CacheBytes)} · " +
                $"L3 {FormatMegabytes(topology.L3CacheBytes)} · {identity.Vendor} family {identity.Family} " +
                $"model {identity.Model} step {identity.Stepping}");
            Log(
                $"  Топология: {topology.Packages} пакет(ов), {topology.ProcessorGroups} processor group(s), " +
                $"{topology.NumaNodes} NUMA узл(ов).");
            Log($"Память: {memory.TotalMegabytes} МБ всего, {memory.AvailableMegabytes} МБ доступно, загрузка {memory.LoadPercent}%.");
            Log($"Питание: {power.SchemeName} · {(power.HasBattery ? "ноутбук" : "без батареи")} · {(power.OnAcPower ? "сеть" : "батарея")}.");

            if (topology.ProcessorGroups > 1)
            {
                Log("Внимание: больше одной processor group; выбор ядер ограничен первой группой.");
            }

            if (power.IsPowerSaver)
            {
                Log("Внимание: схема питания «Power saver» может снижать FPS и точность калибровки.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            Log($"Аппаратный профиль недоступен: {ex.Message}");
        }
    }

    private static string FormatMegabytes(ulong bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";

    private void OnCoreSelectionChanged(object sender, RoutedEventArgs e) => UpdateCoreSummary();

    private void OnPreviewChanged(object sender, RoutedEventArgs e) => UpdatePreview();

    private void OnPreviewSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    /// <summary>Live summary of the effective limits under the current controls.</summary>
    private void UpdatePreview()
    {
        if (PreviewText is null || CpuSlider is null || RamSlider is null || MonitorOnlyCheck is null)
        {
            return;
        }

        if (MonitorOnlyCheck.IsChecked == true)
        {
            PreviewText.Text =
                "Только мониторинг: CPU/RAM/affinity не ограничиваются, доступны статистика и графический хук.";
            return;
        }

        int selected = SelectedCores.Count;
        int effectiveCores = selected == 0 ? Environment.ProcessorCount : selected;
        double cpuPercent = CpuSlider.Value;
        double equivalentCores = cpuPercent / 100.0 * effectiveCores;
        double systemPercent = equivalentCores / Environment.ProcessorCount * 100.0;
        ulong ram = (ulong)Math.Round(RamSlider.Value);
        double ramShare = _memoryStatus is { TotalMegabytes: > 0 } memory
            ? ram * 100.0 / memory.TotalMegabytes
            : 0;
        string hook = HookCheck?.IsChecked == true
            ? $" · хук: FPS {Math.Round(FpsSlider?.Value ?? 0).ToString(CultureInfo.InvariantCulture)}"
            : " · хук: выкл";

        PreviewText.Text =
            $"Будет ограничено: CPU {cpuPercent.ToString("0.##", CultureInfo.InvariantCulture)}% от {effectiveCores} ядер " +
            $"= {systemPercent.ToString("0.##", CultureInfo.InvariantCulture)}% системы " +
            $"(~{equivalentCores.ToString("0.##", CultureInfo.InvariantCulture)} ядра) · " +
            $"RAM {ram.ToString(CultureInfo.InvariantCulture)} МБ" +
            (ramShare > 0 ? $" ({ramShare.ToString("0.#", CultureInfo.InvariantCulture)}% памяти)" : string.Empty) +
            $" · приоритет {JobPriorityMap.ToCliValue(SelectedPriority)}{hook}";
    }

    private void OnAllCores(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = true;
        }
    }

    private void OnNoCores(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = false;
        }
    }

    private void OnOneThreadPerCore(object sender, RoutedEventArgs e)
    {
        HashSet<int> selected = CpuTopology.OneThreadPerCore().ToHashSet();
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = selected.Contains((int)checkBox.Tag);
        }
    }

    private void OnPerformanceCores(object sender, RoutedEventArgs e)
    {
        HashSet<int> selected = CpuTopology.PerformanceCoreIndices().ToHashSet();
        if (selected.Count == 0)
        {
            return;
        }

        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = selected.Contains((int)checkBox.Tag);
        }
    }

    private void UpdateCoreSummary()
    {
        int selected = SelectedCores.Count;
        if (selected == 0)
        {
            CoreSummaryText.Text = "все ядра (без affinity)";
            CpuSlider.Minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(Environment.ProcessorCount);
        }
        else
        {
            CoreSummaryText.Text = $"выбрано: {selected}";
            CpuSlider.Minimum = LimitPolicy.MinimumCpuPercentOfSelectedCores(selected);
        }

        UpdateCpuSummary();
    }

    private void OnCpuSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateCpuSummary();

    private void UpdateCpuSummary()
    {
        if (CpuSlider is null || CpuValueText is null)
        {
            return;
        }

        CpuValueText.Text =
            $"{CpuSlider.Value.ToString("0.##", CultureInfo.InvariantCulture)}% " +
            $"(минимум {CpuSlider.Minimum.ToString("0.##", CultureInfo.InvariantCulture)}%)";
        UpdatePreview();
    }

    private void OnRamSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RamSlider is null || RamValueText is null)
        {
            return;
        }

        string available = _memoryStatus is { } memory
            ? $" (доступно {memory.AvailableMegabytes.ToString(CultureInfo.InvariantCulture)})"
            : string.Empty;
        RamValueText.Text =
            $"{Math.Round(RamSlider.Value).ToString(CultureInfo.InvariantCulture)} МБ{available}";
        UpdatePreview();
    }

    private void UpdateRamSummary() => OnRamSliderChanged(RamSlider, null!);

    private void OnFpsSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (FpsSlider is null || FpsValueText is null)
        {
            return;
        }

        FpsValueText.Text = Math.Round(FpsSlider.Value).ToString(CultureInfo.InvariantCulture);
        UpdatePreview();
    }

    private void UpdateFpsSummary() => OnFpsSliderChanged(FpsSlider, null!);

    private void ConfigureGpuChoices()
    {
        GpuPreferenceBox.Items.Clear();
        GpuPreferenceBox.Items.Add("Не менять");

        IReadOnlyList<GpuAdapter> adapters = GpuAdapters.Enumerate();
        GpuPreferenceBox.Items.Add("iGPU / энергосбережение" + DescribeAdapters(adapters, GpuAdapterClass.Integrated));
        GpuPreferenceBox.Items.Add("dGPU / максимальная производительность" + DescribeAdapters(adapters, GpuAdapterClass.Discrete));
        GpuPreferenceBox.SelectedIndex = 0;

        if (adapters.Count > 0)
        {
            Log("Обнаружены GPU: " + string.Join(
                "; ",
                adapters.Select(adapter =>
                    $"{adapter.Name} [{adapter.Class}, {adapter.MemoryLabel}, {adapter.HardwareLabel}]")) + ".");
        }

        _gpuAdapters = adapters.ToList();
        RefreshGpuFilter();
    }

    private void OnGpuClassChanged(object sender, SelectionChangedEventArgs e) => RefreshGpuFilter();

    private void OnGpuFilterTextChanged(object sender, TextChangedEventArgs e) => RefreshGpuFilter();

    private void RefreshGpuFilter()
    {
        if (GpuAdapterList is null || GpuClassBox is null || GpuFilterBox is null)
        {
            return;
        }

        IEnumerable<GpuAdapter> query = _gpuAdapters;
        query = GpuClassBox.SelectedIndex switch
        {
            1 => query.Where(adapter => adapter.Class == GpuAdapterClass.Integrated),
            2 => query.Where(adapter => adapter.Class == GpuAdapterClass.Discrete),
            _ => query,
        };

        string filter = GpuFilterBox.Text.Trim();
        if (filter.Length > 0)
        {
            query = query.Where(adapter =>
                adapter.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                adapter.HardwareLabel.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        GpuAdapterList.ItemsSource = query.Select(adapter => new GpuAdapterChoice(adapter)).ToList();
    }

    private void OnGpuAdapterSelected(object sender, SelectionChangedEventArgs e)
    {
        if (GpuAdapterList.SelectedItem is not GpuAdapterChoice choice)
        {
            return;
        }

        GpuAdapter adapter = choice.Adapter;
        GpuPreferenceBox.SelectedIndex = adapter.Class switch
        {
            GpuAdapterClass.Integrated => (int)GpuPreference.Integrated,
            GpuAdapterClass.Discrete => (int)GpuPreference.Discrete,
            _ => (int)GpuPreference.SystemDefault,
        };
        Log($"Выбран GPU: {adapter.Name} -> предпочтение {GpuPreferenceBox.SelectedIndex switch { 1 => "iGPU", 2 => "dGPU", _ => "не менять" }}.");
    }

    private sealed record GpuAdapterChoice(GpuAdapter Adapter)
    {
        public override string ToString() =>
            $"{Adapter.Name} [{Adapter.Class}, {Adapter.MemoryLabel}, {Adapter.HardwareLabel}]";
    }

    private void OnApplyCoreFilter(object sender, RoutedEventArgs e)
    {
        try
        {
            HashSet<int> selected = ParseCoreList(CoreFilterBox.Text, Environment.ProcessorCount);
            foreach (CheckBox checkBox in _coreCheckBoxes)
            {
                checkBox.IsChecked = selected.Contains((int)checkBox.Tag);
            }
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnInvertCores(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = checkBox.IsChecked != true;
        }
    }

    private static HashSet<int> ParseCoreList(string text, int total)
    {
        var selected = new HashSet<int>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (dash > 0)
            {
                int start = ParseCoreIndex(part[..dash]);
                int end = ParseCoreIndex(part[(dash + 1)..]);
                if (start > end)
                {
                    throw new ArgumentException($"Неверный диапазон '{part}'.");
                }

                for (int core = start; core <= end; core++)
                {
                    selected.Add(core);
                }
            }
            else
            {
                selected.Add(ParseCoreIndex(part));
            }
        }

        if (selected.Count == 0)
        {
            throw new ArgumentException("Фильтр ядер пуст.");
        }

        int invalid = selected.FirstOrDefault(core => core < 0 || core >= total, int.MinValue);
        if (invalid != int.MinValue)
        {
            throw new ArgumentException($"Ядро {invalid} вне диапазона 0..{total - 1}.");
        }

        return selected;
    }

    private static int ParseCoreIndex(string text)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new ArgumentException($"'{text}' не является числом.");
    }

    private static string DescribeAdapters(IReadOnlyList<GpuAdapter> adapters, GpuAdapterClass adapterClass)
    {
        string[] names = adapters
            .Where(adapter => adapter.Class == adapterClass)
            .Select(adapter => adapter.Name)
            .ToArray();

        return names.Length == 0 ? string.Empty : $" — {string.Join(", ", names)}";
    }

    private void ConfigureCategoryBox()
    {
        _suppressCategoryChange = true;
        CategoryBox.Items.Clear();
        foreach (SoftwareCategory category in Enum.GetValues<SoftwareCategory>())
        {
            CategoryBox.Items.Add(CategoryLabel(category));
        }

        CategoryBox.SelectedIndex = (int)SoftwareCategory.Unknown;
        _suppressCategoryChange = false;
    }

    private void ConfigurePerformancePresets()
    {
        try
        {
            if (!File.Exists(_presetPath))
            {
                Log("Пресеты производительности: presets.json не найден.");
                return;
            }

            PresetCatalog catalog = PresetStore.Load(_presetPath);
            _presetCatalog = catalog;
            _suppressPresetChange = true;
            PerformancePresetBox.ItemsSource = catalog.PerformancePresets;
            PerformancePresetBox.SelectedIndex = -1;
            _suppressPresetChange = false;
            RefreshHardwarePresets();
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException)
        {
            Log($"Пресеты производительности не загружены: {ex.Message}");
        }
    }

    private static string ResolvePresetPath()
    {
        string user = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ResGuard",
            "presets.json");
        if (File.Exists(user))
        {
            return user;
        }

        string shipped = Path.Combine(AppContext.BaseDirectory, "presets.json");
        return File.Exists(shipped) ? shipped : user;
    }

    private void OnExportPresets(object sender, RoutedEventArgs e)
    {
        try
        {
            PresetCatalog catalog = PresetStore.Load(_presetPath);
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт пресетов",
                Filter = "JSON (*.json)|*.json",
                FileName = "resguard-presets.json",
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            PresetStore.Save(dialog.FileName, catalog);
            Log($"Пресеты экспортированы: {dialog.FileName}");
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException)
        {
            Log($"Экспорт пресетов не удался: {ex.Message}");
        }
    }

    private void OnImportPresets(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Импорт пресетов",
            Filter = "JSON (*.json)|*.json",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            PresetCatalog imported = PresetStore.Load(dialog.FileName);
            PresetCatalog existing = File.Exists(_presetPath)
                ? PresetStore.Load(_presetPath)
                : new PresetCatalog();
            PresetCatalog merged = PresetStore.Merge(existing, imported);

            string userPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ResGuard",
                "presets.json");
            PresetStore.Save(userPath, merged);
            _presetPath = userPath;
            ConfigurePerformancePresets();
            Log(
                $"Импортировано: {imported.Presets.Count} аппаратных пресетов, " +
                $"{imported.PerformancePresets.Count} performance-тиров.");
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException or
            ArgumentException)
        {
            Log($"Импорт пресетов не удался: {ex.Message}");
        }
    }

    private void RefreshHardwarePresets()
    {
        if (_presetCatalog is null || HardwarePresetBox is null || EraFilterBox is null || PresetSearchBox is null)
        {
            return;
        }

        (int? Min, int? Max) range = EraFilterBox.SelectedIndex switch
        {
            1 => (null, 2009),
            2 => (2010, 2014),
            3 => (2015, 2019),
            4 => (2020, null),
            _ => (null, null),
        };

        string search = $"{PresetSearchBox.Text} {SelectedGpuEraToken}".Trim();
        IReadOnlyList<ResourcePreset> filtered =
            _presetCatalog.FilterPresets(search, range.Min, range.Max);

        _suppressPresetChange = true;
        HardwarePresetBox.ItemsSource = filtered.Select(preset => new HardwarePresetChoice(preset)).ToList();
        HardwarePresetBox.SelectedIndex = -1;
        _suppressPresetChange = false;
    }

    private void OnEraFilterChanged(object sender, SelectionChangedEventArgs e) => RefreshHardwarePresets();

    private void OnPresetSearchChanged(object sender, TextChangedEventArgs e) => RefreshHardwarePresets();

    private void OnGpuEraChanged(object sender, SelectionChangedEventArgs e) => RefreshHardwarePresets();

    private string SelectedGpuEraToken => GpuEraBox?.SelectedIndex switch
    {
        1 => "GeForce",
        2 => "Radeon",
        3 => "Intel",
        4 => "Vega",
        _ => string.Empty,
    };

    private void OnHardwarePresetSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPresetChange || _presetCatalog is null ||
            HardwarePresetBox.SelectedItem is not HardwarePresetChoice choice)
        {
            return;
        }

        ResourcePreset preset = choice.Preset;
        double score = _presetCatalog.EstimatedScore(preset) ?? 100;
        int processors = Environment.ProcessorCount;
        int presetThreads = Math.Max(1, Math.Min(preset.Threads ?? processors, processors));
        ulong machineRam = _memoryStatus?.TotalMegabytes ?? SystemInfo.GetTotalRamMegabytes();
        ulong presetRam = Math.Min(preset.TypicalRamMegabytes ?? machineRam, machineRam);

        PresetRecommendation recommendation = PresetAdvisor.Recommend(score, presetThreads, presetRam, preset.Name);
        int cores = Math.Min(
            Math.Max(1, preset.Threads ?? preset.Cores ?? recommendation.CoreCount),
            processors);
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = (int)checkBox.Tag < cores;
        }

        CpuSlider.Value = Math.Clamp(recommendation.CpuPercent, CpuSlider.Minimum, CpuSlider.Maximum);
        RamSlider.Value = Math.Clamp((double)recommendation.RamMegabytes, RamSlider.Minimum, RamSlider.Maximum);
        Log(
            $"Пресет '{preset.Name}': {preset.Year?.ToString(CultureInfo.InvariantCulture) ?? "?"} · " +
            $"{preset.CpuMatch ?? "?"} + {preset.Gpu ?? "?"} -> {cores} ядер, " +
            $"CPU {recommendation.CpuPercent.ToString("0.##", CultureInfo.InvariantCulture)}%, " +
            $"RAM {recommendation.RamMegabytes.ToString(CultureInfo.InvariantCulture)} МБ.");
        foreach (string reason in recommendation.Rationale)
        {
            Log($"  {reason}");
        }
    }

    private sealed record HardwarePresetChoice(ResourcePreset Preset)
    {
        public string Label =>
            $"{Preset.Year?.ToString(CultureInfo.InvariantCulture) ?? "?"} · " +
            $"{Preset.CpuMatch ?? Preset.Name} · {Preset.Gpu ?? "?"}";
    }

    private void OnPerformancePresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPresetChange || PerformancePresetBox.SelectedItem is not PerformancePreset preset)
        {
            return;
        }

        int cores = Math.Min(preset.CoreCount, Environment.ProcessorCount);
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = (int)checkBox.Tag < cores;
        }

        CpuSlider.Value = Math.Clamp(preset.CpuPercent, CpuSlider.Minimum, CpuSlider.Maximum);
        RamSlider.Value = Math.Clamp((double)preset.RamMegabytes, RamSlider.Minimum, RamSlider.Maximum);
        PriorityBox.SelectedIndex = Math.Max(0, Array.IndexOf(PriorityValues, preset.Priority));
        FpsSlider.Value = Math.Clamp(preset.FpsLimit, 0, FpsSlider.Maximum);
        HookCheck.IsChecked = preset.HookEnabled;
        PerformancePresetHint.Text = preset.Description ?? string.Empty;
        Log(
            $"Пресет '{preset.Label}': {cores} ядр., CPU {preset.CpuPercent.ToString(CultureInfo.InvariantCulture)}%, " +
            $"RAM {preset.RamMegabytes.ToString(CultureInfo.InvariantCulture)} МБ.");
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)    {
        if (_suppressCategoryChange || CategoryBox.SelectedIndex < 0)
        {
            return;
        }

        ApplyCategoryDefaults(
            (SoftwareCategory)CategoryBox.SelectedIndex,
            _detected?.AntiCheatDetected ?? false);
    }

    private LaunchOptions BuildOptions(string executablePath)
    {
        bool monitorOnly = MonitorOnlyCheck.IsChecked == true;
        IReadOnlyList<int> coreIndices = monitorOnly ? Array.Empty<int>() : SelectedCores;

        return new LaunchOptions
        {
            ExecutablePath = executablePath,
            CoreIndices = coreIndices,
            CpuPercent = monitorOnly ? null : CpuSlider.Value,
            RamMegabytes = monitorOnly ? null : (ulong)Math.Round(RamSlider.Value),
            KillOnJobClose = KillOnCloseCheck.IsChecked == true,
            Priority = monitorOnly ? null : SelectedPriority,
            IoRateControl = BuildIoLimits(executablePath),
        };
    }

    private JobIoLimits? BuildIoLimits(string executablePath)
    {
        string mbpsText = DiskMbpsBox.Text.Trim();
        string iopsText = DiskIopsBox.Text.Trim();
        if (mbpsText.Length == 0 && iopsText.Length == 0)
        {
            return null;
        }

        if (executablePath.Length == 0)
        {
            Log("Диск-лимит не применён: для присоединения нужен путь к .exe.");
            return null;
        }

        ulong mbps = mbpsText.Length == 0 ? 0 : ParseULong(mbpsText, "МБ/с");
        ulong iops = iopsText.Length == 0 ? 0 : ParseULong(iopsText, "IOPS");
        if (mbps == 0 && iops == 0)
        {
            return null;
        }

        string volume = Path.GetPathRoot(Path.GetFullPath(executablePath))
            ?? throw new ArgumentException("Не удалось определить том цели.");

        return new JobIoLimits
        {
            MaxBandwidthBytesPerSecond = mbps > 0 ? checked((long)(mbps * 1024 * 1024)) : 0,
            MaxIops = iops > 0 ? checked((long)iops) : 0,
            VolumeName = volume,
        };
    }

    private string GetTargetPath()
    {
        string target = TargetBox.Text.Trim().Trim('"');
        return target.Length > 0 ? target : throw new ArgumentException("Укажите путь к .exe.");
    }

    // ---------------------------------------------------------------- launch

    private void OnToggleTheme(object sender, RoutedEventArgs e)
    {
        _theme = Theme.Next(_theme);
        ApplyTheme(_theme);
    }

    private void ApplyTheme(ThemeKind theme)
    {
        Theme.Apply(Resources, theme);
        FontFamily = theme == ThemeKind.Retro
            ? new FontFamily("Consolas")
            : SystemFonts.MessageFontFamily;
        ThemeButton.Content = Theme.Label(theme);
    }

    private void OnOpenAuthor(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)    {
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
            DetectTarget(dialog.FileName);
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
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        string? executable = files
            .Select(TryResolveExecutable)
            .FirstOrDefault(path => path is not null);
        if (executable is null)
        {
            Log("Нужен .exe (или ярлык .lnk на него).");
            return;
        }

        TargetBox.Text = executable;
        Log($"Перетащено: {executable}");
        DetectTarget(executable);
    }

    private string? TryResolveExecutable(string path)
    {
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            (string target, _) = ShortcutFactory.Resolve(path);
            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return target;
            }

            Log($"Ярлык ведёт не на .exe: {target}");
        }
        catch (Exception ex) when (ex is
            IOException or
            ArgumentException or
            System.Runtime.InteropServices.COMException or
            InvalidOperationException)
        {
            Log($"Не удалось прочитать ярлык {Path.GetFileName(path)}: {ex.Message}");
        }

        return null;
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        try
        {
            if (HookCheck.IsChecked == true && _targetArchitecture != PeArchitecture.X64)
            {
                throw new InvalidOperationException("GPU/FPS хук доступен только для x64-целей.");
            }

            LaunchPlan plan = LaunchPlan.Create(BuildOptions(GetTargetPath()));
            Log(
                $"План: {plan.SelectedCoreCount} ядр(а), " +
                $"CPU {(plan.Options.CpuPercent is double cpu ? cpu.ToString("0.##", CultureInfo.InvariantCulture) + "%" : "без лимита")}, " +
                $"RAM {(plan.JobMemoryLimitBytes > 0 ? plan.JobMemoryLimitBytes / (1024 * 1024) + " МБ" : "без лимита")}, " +
                $"приоритет {(plan.Priority is JobPriority priority ? JobPriorityMap.ToCliValue(priority) : "не менять")}.");

            LaunchSession session = LaunchSession.Start(plan);
            var running = new RunningSession
            {
                Session = session,
                ExecutablePath = plan.Options.ExecutablePath,
            };
            _sessions.Add(running);
            UpdateSessionsUi();
            SaveProfile(plan);
            StatusText.Text = $"Работает: {_sessions.Count} прил.";
            Log($"Запущено: '{running.DisplayName}' PID {session.ProcessId}, Job '{session.JobName}', watchdog PID {session.WatchdogProcessId?.ToString(CultureInfo.InvariantCulture) ?? "?"}.");
            Log("Watchdog активен: при зависании или падении ResGuard цель будет завершена, лимиты освобождены.");

            try
            {
                StartGraphics(running, plan.Options.ExecutablePath);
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

            _ = WaitForExitAsync(running);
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

    private void OnOverlayOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyOverlayStyle();

    private void OnOverlayCornerChanged(object sender, SelectionChangedEventArgs e) => ApplyOverlayStyle();

    private void ApplyOverlayStyle()
    {
        if (OverlayOpacitySlider is null || OverlayCornerBox is null)
        {
            return;
        }

        uint opacity = (uint)Math.Round(Math.Clamp(OverlayOpacitySlider.Value, 0.3, 1.0) * 255);
        uint corner = (uint)Math.Max(0, OverlayCornerBox.SelectedIndex);
        foreach (RunningSession running in _sessions)
        {
            if (running.HookChannel is not null)
            {
                try
                {
                    running.HookChannel.OverlayOpacity = opacity;
                    running.HookChannel.OverlayCorner = corner;
                }
                catch (ObjectDisposedException)
                {
                }
            }

            running.Overlay?.SetStyle(OverlayOpacitySlider.Value, (int)corner);
        }
    }

    private void OnStopAll(object sender, RoutedEventArgs e) => StopAll();

    private void OnResetSettings(object sender, RoutedEventArgs e)
    {
        int defaults = Math.Max(1, Math.Min(2, Environment.ProcessorCount - 1));
        HashSet<int> defaultCores = CpuTopology.DefaultCoreIndices(defaults).ToHashSet();
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = defaultCores.Contains((int)checkBox.Tag);
        }

        CpuSlider.Value = Math.Clamp(60, CpuSlider.Minimum, CpuSlider.Maximum);
        RamSlider.Value = Math.Min(1024, RamSlider.Maximum);
        PriorityBox.SelectedIndex = 2;
        KillOnCloseCheck.IsChecked = false;
        MonitorOnlyCheck.IsChecked = false;
        HookCheck.IsChecked = false;
        FpsSlider.Value = 60;
        GpuPreferenceBox.SelectedIndex = 0;
        OverlayCheck.IsChecked = false;
        DiskMbpsBox.Text = string.Empty;
        DiskIopsBox.Text = string.Empty;
        _suppressPresetChange = true;
        PerformancePresetBox.SelectedIndex = -1;
        HardwarePresetBox.SelectedIndex = -1;
        _suppressPresetChange = false;
        Log("Настройки сброшены к значениям по умолчанию.");
    }

    private void OnStopEntry(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RunningSession running)
        {
            StopSession(running, terminate: KillOnCloseCheck.IsChecked == true);
        }
    }

    private void StopAll(bool? terminateOverride = null)
    {
        bool terminate = terminateOverride ?? KillOnCloseCheck.IsChecked == true;
        foreach (RunningSession running in _sessions.ToList())
        {
            StopSession(running, terminate);
        }
    }

    private void StopSession(RunningSession running, bool terminate)
    {
        if (!_sessions.Remove(running))
        {
            return;
        }

        StopGraphics(running);
        try
        {
            running.Session.Stop(terminate);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log($"Очистка: {ex.Message}");
        }
        finally
        {
            running.Session.Dispose();
        }

        UpdateSessionsUi();
        Log(terminate
            ? $"'{running.DisplayName}' остановлено."
            : $"'{running.DisplayName}': лимиты сняты, приложение продолжает работу.");
    }

    private void UpdateSessionsUi()
    {
        StopAllButton.IsEnabled = _sessions.Count > 0;
        if (_sessions.Count == 0)
        {
            StatusText.Text = "Готово";
        }
    }

    // ---------------------------------------------------------------- attach

    private void OnRefreshProcesses(object sender, RoutedEventArgs e) => RefreshProcesses();

    private void OnProcessSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProcessBox.SelectedItem is ProcessChoice choice)
        {
            LoadProfileForProcess(choice.ProcessId);
        }
    }

    private void OnAttach(object sender, RoutedEventArgs e)
    {
        if (ProcessBox.SelectedItem is not ProcessChoice choice)
        {
            MessageBox.Show(this, "Выберите процесс.", "ResGuard", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            LaunchOptions options = BuildOptions(string.Empty);
            LaunchSession session = LaunchSession.Attach(choice.ProcessId, options);
            var running = new RunningSession
            {
                Session = session,
                ExecutablePath = session.ExecutablePath,
            };
            _sessions.Add(running);
            UpdateSessionsUi();
            StatusText.Text = $"Присоединено: {_sessions.Count} прил.";
            Log($"Присоединено к PID {session.ProcessId}: {session.ExecutablePath}. Watchdog PID {session.WatchdogProcessId?.ToString(CultureInfo.InvariantCulture) ?? "?"}.");
            Log("Существующие дочерние процессы не входят в Job; новые наследуют лимиты.");
            if (HookCheck.IsChecked == true || OverlayCheck.IsChecked == true || GpuPreferenceBox.SelectedIndex != 0)
            {
                Log("Графические опции применяются только при запуске через ResGuard, не при присоединении.");
            }

            LaunchPlan displayPlan = LaunchPlan.Create(options with { ExecutablePath = session.ExecutablePath });
            SaveProfile(displayPlan);
            _ = WaitForExitAsync(running);
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            IOException or
            Win32Exception or
            NotSupportedException or
            InvalidOperationException or
            UnauthorizedAccessException)
        {
            Log($"Ошибка присоединения: {ex.Message}");
            MessageBox.Show(this, ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string? SafeWindowTitle(Process process)
    {
        try
        {
            return process.MainWindowTitle;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private void RefreshProcesses()
    {
        int? selected = (ProcessBox.SelectedItem as ProcessChoice)?.ProcessId;
        var choices = new List<ProcessChoice>();
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.Id is 0 or 4)
                    {
                        continue;
                    }

                    choices.Add(new ProcessChoice(process.Id, process.ProcessName, SafeWindowTitle(process)));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // The process exited or is not inspectable; skip it.
                }
            }
        }

        _allProcessChoices = choices
            .OrderBy(choice => choice.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(choice => choice.ProcessId)
            .ToList();

        ApplyProcessFilter();
        if (selected is int pid)
        {
            ProcessBox.SelectedItem = _allProcessChoices.FirstOrDefault(choice => choice.ProcessId == pid);
        }
    }

    private void OnProcessFilterChanged(object sender, TextChangedEventArgs e) => ApplyProcessFilter();

    private void ApplyProcessFilter()
    {
        if (ProcessBox is null || ProcessFilterBox is null)
        {
            return;
        }

        string filter = ProcessFilterBox.Text.Trim();
        int? selected = (ProcessBox.SelectedItem as ProcessChoice)?.ProcessId;
        string[] tokens = filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<ProcessChoice> filtered = tokens.Length == 0
            ? _allProcessChoices
            : _allProcessChoices
                .Where(choice => tokens.All(token =>
                    choice.Name.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                    (choice.Title?.Contains(token, StringComparison.OrdinalIgnoreCase) ?? false)))
                .ToList();

        ProcessBox.ItemsSource = filtered;
        if (selected is int pid)
        {
            ProcessBox.SelectedItem = filtered.FirstOrDefault(choice => choice.ProcessId == pid);
        }
    }

    private sealed record ProcessChoice(int ProcessId, string Name, string? Title)
    {
        public override string ToString() => $"{Name} ({ProcessId})";
    }

    // ---------------------------------------------------------------- session

    private void RefreshProfiles()
    {
        if (ProfileBox is null)
        {
            return;
        }

        try
        {
            ProfileCatalog catalog = ProfileStore.Load(_profilePath);
            List<ProfileChoice> items = catalog.Profiles
                .OrderByDescending(profile => profile.UpdatedAt)
                .Select(profile => new ProfileChoice(profile))
                .ToList();

            _suppressProfileSelection = true;
            ProfileBox.ItemsSource = items;
            _suppressProfileSelection = false;
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException)
        {
            Log($"Профили не загружены: {ex.Message}");
        }
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileSelection || ProfileBox.SelectedItem is not ProfileChoice choice)
        {
            return;
        }

        TargetBox.Text = choice.Profile.ExecutablePath;
        DetectTarget(choice.Profile.ExecutablePath);
    }

    private void OnExportProfiles(object sender, RoutedEventArgs e)
    {
        try
        {
            ProfileCatalog catalog = ProfileStore.Load(_profilePath);
            var dialog = new SaveFileDialog
            {
                Title = "Экспорт профилей",
                Filter = "JSON (*.json)|*.json",
                FileName = "resguard-profiles.json",
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            ProfileStore.Save(dialog.FileName, catalog);
            Log($"Профили экспортированы: {dialog.FileName}");
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException)
        {
            Log($"Экспорт профилей не удался: {ex.Message}");
        }
    }

    private void OnImportProfiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Импорт профилей",
            Filter = "JSON (*.json)|*.json",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            ProfileCatalog imported = ProfileStore.Load(dialog.FileName);
            ProfileCatalog existing = ProfileStore.Load(_profilePath);
            ProfileCatalog merged = ProfileStore.Merge(existing, imported);
            ProfileStore.Save(_profilePath, merged);
            RefreshProfiles();
            Log($"Импортировано профилей: {imported.Profiles.Count}.");
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException or
            ArgumentException)
        {
            Log($"Импорт профилей не удался: {ex.Message}");
        }
    }

    private void OnDeleteProfile(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedItem is not ProfileChoice choice)
        {
            MessageBox.Show(this, "Выберите профиль.", "ResGuard", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show(
                this,
                $"Удалить профиль для {Path.GetFileName(choice.Profile.ExecutablePath)}?",
                "ResGuard",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            ProfileCatalog catalog = ProfileStore.Load(_profilePath);
            catalog = catalog with
            {
                Profiles = catalog.Profiles
                    .Where(profile => !ProfileStore.PathEquals(profile.ExecutablePath, choice.Profile.ExecutablePath))
                    .ToList(),
            };
            ProfileStore.Save(_profilePath, catalog);
            RefreshProfiles();
            Log($"Профиль удалён: {Path.GetFileName(choice.Profile.ExecutablePath)}.");
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            UnauthorizedAccessException or
            System.Text.Json.JsonException)
        {
            Log($"Профиль не удалён: {ex.Message}");
        }
    }

    private sealed record ProfileChoice(AppProfile Profile)
    {
        public override string ToString()
        {
            string name = Path.GetFileName(Profile.ExecutablePath);
            string cpu = Profile.CpuPercent is double value
                ? value.ToString("0.##", CultureInfo.InvariantCulture) + "%"
                : "-";
            string ram = Profile.RamMegabytes is ulong megabytes
                ? megabytes.ToString(CultureInfo.InvariantCulture) + " MB"
                : "-";
            return $"{name} · {Profile.Category} · CPU {cpu} · RAM {ram}" +
                (Profile.MonitorOnly ? " · monitor" : string.Empty);
        }
    }

    private void UpdateLiveStats()
    {
        foreach (RunningSession running in _sessions.ToList())
        {
            try
            {
                using Process process = Process.GetProcessById(running.ProcessId);
                DateTime now = DateTime.UtcNow;
                TimeSpan cpu = process.TotalProcessorTime;
                double cpuPercent = 0;
                if (running.LastSample != default)
                {
                    double elapsedMs = (now - running.LastSample).TotalMilliseconds;
                    if (elapsedMs > 0)
                    {
                        cpuPercent = (cpu - running.LastCpu).TotalMilliseconds / elapsedMs / Environment.ProcessorCount * 100.0;
                    }
                }

                running.LastCpu = cpu;
                running.LastSample = now;

                running.CpuHistory.Add(Math.Clamp(cpuPercent, 0, 100) * 0.4);
                while (running.CpuHistory.Count > 40)
                {
                    running.CpuHistory.RemoveAt(0);
                }

                JobSnapshot snapshot = running.Session.Snapshot();

                ulong jobMemory = 0;
                foreach (int processId in running.Session.ProcessIds())
                {
                    try
                    {
                        using Process member = Process.GetProcessById(processId);
                        long privateBytes = member.PrivateMemorySize64;
                        if (privateBytes > 0)
                        {
                            jobMemory += (ulong)privateBytes;
                        }
                    }
                    catch (ArgumentException)
                    {
                        // The member exited between enumeration and open.
                    }
                }

                long memoryLimit = running.Session.JobMemoryLimitBytes;
                string memory = memoryLimit > 0
                    ? $"RAM {jobMemory / (1024.0 * 1024.0):0}/{memoryLimit / (1024.0 * 1024.0):0} MB"
                    : $"RAM {jobMemory / (1024.0 * 1024.0):0} MB";

                if (memoryLimit > 0 && !running.RamWarningRaised &&
                    jobMemory >= (ulong)memoryLimit * 85 / 100)
                {
                    running.RamWarningRaised = true;
                    running.Status = "RAM >= 85% лимита";
                    Log($"ВНИМАНИЕ: '{running.DisplayName}' достиг 85% лимита RAM.");
                }

                double ramScale = memoryLimit > 0
                    ? memoryLimit
                    : (double)(_memoryStatus?.TotalMegabytes ?? 1) * 1024 * 1024;
                running.RamHistory.Add(Math.Clamp(jobMemory / ramScale, 0, 1) * 40);
                TruncateHistory(running.RamHistory);

                string fps = string.Empty;
                string vram = string.Empty;
                HookStats? hookStats = null;
                if (running.HookChannel is not null)
                {
                    try
                    {
                        hookStats = running.HookChannel.Read();
                        fps = $" · FPS {hookStats.MeasuredFps:0.0}";
                        if (running.VramLimitMegabytes is ulong vramLimit)
                        {
                            vram = $" · VRAM {hookStats.VramUsedMegabytes:0}/{vramLimit} MB";
                            if (hookStats.VramUsedMegabytes > vramLimit && !running.VramThrottled)
                            {
                                running.SavedTargetFps = running.HookChannel.TargetFps;
                                uint current = running.HookChannel.TargetFps;
                                running.HookChannel.TargetFps = current == 0 ? 0 : Math.Max(10u, current / 2);
                                running.VramThrottled = true;
                                Log($"VRAM {hookStats.VramUsedMegabytes:0} > {vramLimit} МБ: FPS снижен до {running.HookChannel.TargetFps}.");
                            }
                            else if (hookStats.VramUsedMegabytes <= vramLimit && running.VramThrottled)
                            {
                                running.HookChannel.TargetFps = running.SavedTargetFps ?? running.HookChannel.TargetFps;
                                running.VramThrottled = false;
                                Log("VRAM вернулся в бюджет: FPS восстановлен.");
                            }
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }

                if (hookStats is not null)
                {
                    double target = Math.Max(1, hookStats.TargetFps);
                    running.FpsHistory.Add(Math.Clamp(hookStats.MeasuredFps / target, 0, 1) * 40);
                    TruncateHistory(running.FpsHistory);

                    double vramScale = running.VramLimitMegabytes is ulong vramLimit
                        ? vramLimit
                        : Math.Max(1, hookStats.VramBudgetMegabytes);
                    running.VramHistory.Add(Math.Clamp(hookStats.VramUsedMegabytes / vramScale, 0, 1) * 40);
                    TruncateHistory(running.VramHistory);
                }

                running.Stats =
                    $"PID {running.ProcessId} · CPU {cpuPercent:0.0}% · {memory} · " +
                    $"процессов {snapshot.ActiveProcesses}/{snapshot.TotalProcesses}{vram}{fps}";
            }
            catch (ArgumentException)
            {
                running.Stats = "Процесс завершён";
            }
            catch (InvalidOperationException)
            {
                running.Stats = "Процесс завершён";
            }
        }
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && StopAllButton.IsEnabled)
        {
            StopAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && StartButton.IsEnabled)
        {
            OnStart(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void OnCopyCommand(object sender, RoutedEventArgs e)
    {
        try
        {
            LaunchPlan plan = LaunchPlan.Create(BuildOptions(GetTargetPath()));
            var builder = new StringBuilder("resguard launch ");
            builder.Append(ProcessLauncher.QuoteArgument(plan.Options.ExecutablePath));
            if (MonitorOnlyCheck.IsChecked == true)
            {
                builder.Append(" --monitor");
            }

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

            if (plan.ProcessMemoryLimitBytes > 0)
            {
                builder.Append(" --process-memory-mb ")
                    .Append((plan.ProcessMemoryLimitBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture));
            }

            if (plan.Priority is JobPriority priority)
            {
                builder.Append(" --priority ").Append(JobPriorityMap.ToCliValue(priority));
            }

            if (plan.Limits.KillOnJobClose)
            {
                builder.Append(" --kill-on-close");
            }

            Clipboard.SetText(builder.ToString());
            Log($"Скопировано: {builder}");
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            IOException or
            NotSupportedException or
            InvalidOperationException or
            System.Runtime.InteropServices.COMException)
        {
            Log($"Не скопировано: {ex.Message}");
        }
    }

    private void OnExportLog(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Экспорт журнала",
            Filter = "Текст (*.txt)|*.txt|Журнал (*.log)|*.log",
            FileName = $"ResGuard-{DateTime.Now:yyyyMMdd-HHmmss}.log",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, LogBox.Text);
            Log($"Журнал экспортирован: {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "ResGuard", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task WaitForExitAsync(RunningSession running)
    {
        LaunchSession session = running.Session;
        bool watchdogWarned = false;
        while (!session.IsStopped)
        {
            try
            {
                if (session.HasExited)
                {
                    break;
                }

                if (!watchdogWarned && !session.IsWatchdogRunning)
                {
                    watchdogWarned = true;
                    Log($"ВНИМАНИЕ: watchdog для '{running.DisplayName}' завершился, пока цель ещё работает.");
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
            if (!_sessions.Contains(running))
            {
                return;
            }

            Log($"'{running.DisplayName}' завершилось с кодом {session.ExitCode}.");
            StopSession(running, terminate: false);
        });
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_sessions.Count == 0)
        {
            return;
        }

        bool kill = KillOnCloseCheck.IsChecked == true;
        if (!kill)
        {
            MessageBoxResult answer = MessageBox.Show(
                this,
                "Приложения продолжат работу без лимитов. Закрыть ResGuard?",
                "ResGuard",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        StopAll(kill);
    }

    // ---------------------------------------------------------------- graphics

    private void StartGraphics(RunningSession running, string targetPath)
    {
        GpuPreference preference = (GpuPreference)GpuPreferenceBox.SelectedIndex;
        if (preference != GpuPreference.SystemDefault)
        {
            RegistryValueSnapshot snapshot = UserGpuPreferences.Capture(targetPath);
            running.Session.AppendJournal(snapshot);
            UserGpuPreferences.Apply(targetPath, preference);
            running.GpuSnapshot = snapshot;
            running.GpuApplied = true;
            Log($"GPU preference -> {preference} для '{running.DisplayName}' (watchdog восстановит при сбое).");
        }

        bool antiCheatBlocked = false;
        if (HookCheck.IsChecked == true)
        {
            AntiCheatReport live = AntiCheatDetector.Inspect(running.ProcessId);
            AntiCheatReport disk = AntiCheatDetector.InspectDirectory(targetPath);
            if (live.IsProtected || live.InspectionFailed || disk.IsProtected || disk.InspectionFailed)
            {
                string reason = live.IsProtected || live.InspectionFailed ? live.Reason : disk.Reason;
                Log($"DLL-инъекция отключена для '{running.DisplayName}': {reason}. Режим «Только CPU/RAM».");
                HookCheck.IsChecked = false;
                antiCheatBlocked = true;
            }
            else
            {
                string hookDll = HookLocator.Find()
                    ?? throw new FileNotFoundException(
                        "ResGuard.Hook.dll не найден. Соберите native-часть: scripts\\build-native.ps1.");
                IntPtr module = DllInjector.Inject(running.ProcessId, hookDll);
                running.HookChannel = HookChannel.Open(running.ProcessId, TimeSpan.FromSeconds(10));
                HookStats stats = running.HookChannel.Read();
                if (stats.Status != HookStatus.Ready)
                {
                    throw new InvalidOperationException($"Hook status: {stats.Status}.");
                }

                running.HookChannel.TargetFps = (uint)Math.Round(FpsSlider.Value);
                running.HookChannel.LimiterEnabled = true;
                running.HookChannel.OverlayOpacity = (uint)Math.Round(Math.Clamp(OverlayOpacitySlider.Value, 0.3, 1.0) * 255);
                running.HookChannel.OverlayCorner = (uint)Math.Max(0, OverlayCornerBox.SelectedIndex);
                Log($"Hook DLL загружена в '{running.DisplayName}' (base 0x{module.ToInt64():X}); FPS cap = {running.HookChannel.TargetFps}.");

                if (VramLimitBox.Text.Trim().Length > 0)
                {
                    ulong vramLimit = ParseULong(VramLimitBox.Text, "VRAM-бюджет");
                    if (vramLimit < 256)
                    {
                        throw new ArgumentException("VRAM-бюджет должен быть не меньше 256 МБ.");
                    }

                    running.VramLimitMegabytes = vramLimit;
                    running.SavedTargetFps = running.HookChannel.TargetFps;
                    Log($"VRAM-бюджет: {vramLimit} МБ; при превышении FPS будет снижен.");
                }
            }
        }

        if (OverlayCheck.IsChecked == true && !antiCheatBlocked)
        {
            if (running.HookChannel is not null)
            {
                running.HookChannel.OverlayEnabled = true;
                Log($"Оверлей включён внутри процесса '{running.DisplayName}' (hook).");
            }
            else
            {
                running.Overlay = new OverlayWindow(
                    running.ProcessId,
                    running.HookChannel,
                    OverlayOpacitySlider.Value,
                    Math.Max(0, OverlayCornerBox.SelectedIndex));
                running.Overlay.Show();
                Log($"Оверлей включён для '{running.DisplayName}' (внешний).");
            }
        }
        else if (antiCheatBlocked)
        {
            OverlayCheck.IsChecked = false;
            Log("Оверлей не запущен из-за античита.");
        }
    }

    private void StopGraphics(RunningSession running)
    {
        if (running.Overlay is not null)
        {
            running.Overlay.Close();
            running.Overlay = null;
        }

        if (running.HookChannel is not null)
        {
            try
            {
                running.HookChannel.LimiterEnabled = false;
                running.HookChannel.OverlayEnabled = false;
            }
            catch (ObjectDisposedException)
            {
            }

            running.HookChannel.Dispose();
            running.HookChannel = null;
        }

        if (running.GpuApplied && running.GpuSnapshot is not null)
        {
            try
            {
                running.GpuSnapshot.Restore();
                Log($"GPU preference восстановлен для '{running.DisplayName}'.");
            }
            catch (Exception ex) when (ex is
                IOException or
                UnauthorizedAccessException or
                System.Security.SecurityException or
                InvalidOperationException)
            {
                Log($"GPU restore: {ex.Message}");
            }

            running.GpuApplied = false;
            running.GpuSnapshot = null;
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

        if (plan.Priority is JobPriority priority && priority != JobPriority.Normal)
        {
            builder.Append(" --priority ").Append(JobPriorityMap.ToCliValue(priority));
        }

        return builder.ToString();
    }

    private void OnCreateShortcut(object sender, RoutedEventArgs e)
    {
        try
        {
            LaunchPlan plan = LaunchPlan.Create(BuildOptions(GetTargetPath()));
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
            SaveProfile(plan);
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

    // ---------------------------------------------------------------- profiles

    private void OnTargetLostFocus(object sender, RoutedEventArgs e)
    {
        string target = TargetBox.Text.Trim().Trim('"');
        if (target.Length > 0)
        {
            DetectTarget(target);
        }
    }

    private void DetectTarget(string executablePath)
    {
        try
        {
            SoftwareInfo info = SoftwareDetector.Detect(executablePath);
            _detected = info;
            PeArchitecture architecture = PeInspector.Detect(executablePath);
            _targetArchitecture = architecture;
            string architectureLabel = PeInspector.Describe(architecture);
            DetectionText.Text =
                $"ПО: {info.DisplayName} · {info.CompanyName ?? "неизвестный издатель"} {info.FileVersion} · " +
                $"категория: {CategoryLabel(info.Category)} · {architectureLabel}" +
                (info.AntiCheatDetected ? " · обнаружен античит" : string.Empty);
            Log($"Определено ПО: {info.Summary}.");

            bool canHook = architecture == PeArchitecture.X64;
            HookCheck.IsEnabled = canHook;
            if (!canHook && HookCheck.IsChecked == true)
            {
                HookCheck.IsChecked = false;
                Log($"GPU/FPS хук недоступен: архитектура цели {architectureLabel} (нужен x64).");
            }

            _suppressCategoryChange = true;
            CategoryBox.SelectedIndex = (int)info.Category;
            _suppressCategoryChange = false;

            if (!LoadProfile(executablePath))
            {
                ApplyCategoryDefaults(info.Category, info.AntiCheatDetected);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _detected = null;
            DetectionText.Text = "Не удалось определить ПО.";
            Log($"Определение ПО не удалось: {ex.Message}");
        }
    }

    private void ApplyCategoryDefaults(SoftwareCategory category, bool antiCheatDetected)
    {
        CategoryDefaults defaults = CategoryDefaults.For(category);
        if (!defaults.LimitByDefault)
        {
            Log($"Категория {CategoryLabel(category)}: автоматические лимиты не применяются.");
            return;
        }

        int cores = Math.Min(defaults.CoreCount ?? Environment.ProcessorCount, Environment.ProcessorCount);
        foreach (CheckBox checkBox in _coreCheckBoxes)
        {
            checkBox.IsChecked = (int)checkBox.Tag < cores;
        }

        if (defaults.CpuPercent is double cpu)
        {
            CpuSlider.Value = Math.Clamp(cpu, CpuSlider.Minimum, CpuSlider.Maximum);
        }

        if (defaults.RamMegabytes is ulong ram)
        {
            RamSlider.Value = Math.Clamp((double)ram, RamSlider.Minimum, RamSlider.Maximum);
        }

        PriorityBox.SelectedIndex = Math.Max(0, Array.IndexOf(PriorityValues, defaults.Priority));
        KillOnCloseCheck.IsChecked = defaults.KillOnJobClose;
        HookCheck.IsChecked = defaults.HookEnabled && !antiCheatDetected;
        FpsSlider.Value = Math.Clamp(defaults.FpsLimit, 0, FpsSlider.Maximum);
        OverlayCheck.IsChecked = defaults.OverlayEnabled;
        Log(
            $"Применены авто-настройки категории {CategoryLabel(category)}: " +
            $"{cores} ядр., CPU {defaults.CpuPercent?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"}%, " +
            $"RAM {defaults.RamMegabytes?.ToString(CultureInfo.InvariantCulture) ?? "-"} МБ.");
    }

    private static string CategoryLabel(SoftwareCategory category) => category switch
    {
        SoftwareCategory.Office => "офис",
        SoftwareCategory.Browser => "браузер",
        SoftwareCategory.Development => "разработка",
        SoftwareCategory.Game => "игра",
        SoftwareCategory.Media => "медиа",
        SoftwareCategory.Communication => "связь",
        SoftwareCategory.System => "система",
        SoftwareCategory.Utility => "утилита",
        _ => "неизвестно",
    };

    private void LoadProfileForProcess(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            string? path = process.MainModule?.FileName;
            if (path is not null)
            {
                DetectTarget(path);
            }
        }
        catch (Exception ex) when (ex is
            ArgumentException or
            Win32Exception or
            InvalidOperationException or
            NotSupportedException)
        {
            Log($"Профиль: путь процесса {processId} недоступен ({ex.Message}).");
        }
    }

    private bool LoadProfile(string executablePath)
    {
        try
        {
            ProfileCatalog catalog = ProfileStore.Load(_profilePath);
            AppProfile? profile = catalog.Find(executablePath);
            if (profile is null)
            {
                Log($"Профиль: для {Path.GetFileName(executablePath)} ещё не сохранён.");
                return false;
            }

            if (profile.Cores is { Count: > 0 } savedCores)
            {
                var coreSet = savedCores.ToHashSet();
                foreach (CheckBox checkBox in _coreCheckBoxes)
                {
                    checkBox.IsChecked = coreSet.Contains((int)checkBox.Tag);
                }
            }
            else
            {
                int coreCount = profile.CoreCount ?? Environment.ProcessorCount;
                foreach (CheckBox checkBox in _coreCheckBoxes)
                {
                    checkBox.IsChecked = (int)checkBox.Tag < coreCount;
                }
            }

            CpuSlider.Value = Math.Clamp(profile.CpuPercent ?? 60, CpuSlider.Minimum, CpuSlider.Maximum);
            RamSlider.Value = Math.Clamp((double)(profile.RamMegabytes ?? 1024), RamSlider.Minimum, RamSlider.Maximum);
            DiskMbpsBox.Text = profile.DiskMegabytesPerSecond?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            DiskIopsBox.Text = profile.DiskIops?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            FpsSlider.Value = Math.Clamp(profile.FpsLimit, 0, FpsSlider.Maximum);
            KillOnCloseCheck.IsChecked = profile.KillOnJobClose;
            MonitorOnlyCheck.IsChecked = profile.MonitorOnly;
            PriorityBox.SelectedIndex = Math.Max(0, Array.IndexOf(PriorityValues, profile.Priority));
            HookCheck.IsChecked = profile.HookEnabled;
            GpuPreferenceBox.SelectedIndex = Math.Clamp((int)profile.GpuPreference, 0, GpuPreferenceBox.Items.Count - 1);
            OverlayCheck.IsChecked = profile.OverlayEnabled;

            _suppressCategoryChange = true;
            CategoryBox.SelectedIndex = (int)profile.Category;
            _suppressCategoryChange = false;

            Log($"Профиль загружен: {Path.GetFileName(executablePath)}.");
            return true;
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException or
            UnauthorizedAccessException)
        {
            Log($"Профиль не загружен: {ex.Message}");
            return false;
        }
    }

    private void SaveProfile(LaunchPlan plan)
    {
        try
        {
            var profile = new AppProfile
            {
                ExecutablePath = plan.Options.ExecutablePath,
                CoreCount = SelectedCores.Count == 0 ? null : SelectedCores.Count,
                Cores = SelectedCores.Count == 0 ? null : SelectedCores,
                CpuPercent = CpuSlider.Value,
                RamMegabytes = (ulong)Math.Round(RamSlider.Value),
                DiskMegabytesPerSecond = DiskMbpsBox.Text.Trim().Length == 0
                    ? null
                    : ParseULong(DiskMbpsBox.Text, "МБ/с"),
                DiskIops = DiskIopsBox.Text.Trim().Length == 0
                    ? null
                    : ParseULong(DiskIopsBox.Text, "IOPS"),
                KillOnJobClose = plan.Limits.KillOnJobClose,
                MonitorOnly = MonitorOnlyCheck.IsChecked == true,
                Priority = SelectedPriority,
                Category = CategoryBox.SelectedIndex >= 0
                    ? (SoftwareCategory)CategoryBox.SelectedIndex
                    : SoftwareCategory.Unknown,
                HookEnabled = HookCheck.IsChecked == true,
                FpsLimit = (uint)Math.Round(FpsSlider.Value),
                GpuPreference = (GpuPreference)GpuPreferenceBox.SelectedIndex,
                OverlayEnabled = OverlayCheck.IsChecked == true,
            };

            ProfileCatalog catalog = ProfileStore.Load(_profilePath);
            ProfileStore.Save(_profilePath, ProfileStore.Upsert(catalog, profile));
            Log($"Профиль сохранён: {Path.GetFileName(plan.Options.ExecutablePath)}.");
            RefreshProfiles();
        }
        catch (Exception ex) when (ex is
            IOException or
            InvalidDataException or
            ArgumentException or
            UnauthorizedAccessException or
            System.Text.Json.JsonException)
        {
            Log($"Профиль не сохранён: {ex.Message}");
        }
    }

    private static ulong ParseULong(string text, string field)
    {
        return ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value)
            ? value
            : throw new ArgumentException($"Поле «{field}»: ожидается неотрицательное целое число.");
    }

    private static void TruncateHistory(ObservableCollection<double> history)
    {
        while (history.Count > 40)
        {
            history.RemoveAt(0);
        }
    }

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    private sealed class RunningSession : INotifyPropertyChanged
    {
        private string _status = "Работает";
        private string _stats = "Ожидание статистики...";

        public event PropertyChangedEventHandler? PropertyChanged;

        public required LaunchSession Session { get; init; }

        public required string ExecutablePath { get; init; }

        public HookChannel? HookChannel { get; set; }

        public OverlayWindow? Overlay { get; set; }

        public RegistryValueSnapshot? GpuSnapshot { get; set; }

        public bool GpuApplied { get; set; }

        public bool RamWarningRaised { get; set; }

        public ulong? VramLimitMegabytes { get; set; }

        public uint? SavedTargetFps { get; set; }

        public bool VramThrottled { get; set; }

        /// <summary>Recent CPU load samples (bar heights) for the session sparkline.</summary>
        public ObservableCollection<double> CpuHistory { get; } = [];

        public ObservableCollection<double> RamHistory { get; } = [];

        public ObservableCollection<double> FpsHistory { get; } = [];

        public ObservableCollection<double> VramHistory { get; } = [];

        public TimeSpan LastCpu { get; set; }

        public DateTime LastSample { get; set; }

        public int ProcessId => Session.ProcessId;

        public string DisplayName => Path.GetFileName(ExecutablePath);

        public string Status
        {
            get => _status;
            set
            {
                _status = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
            }
        }

        public string Stats
        {
            get => _stats;
            set
            {
                _stats = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Stats)));
            }
        }
    }
}
