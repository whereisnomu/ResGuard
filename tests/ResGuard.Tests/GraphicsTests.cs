using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using ResGuard.Core.Graphics;
using ResGuard.Core.Host;
using ResGuard.Core.Watchdog;

namespace ResGuard.Tests;

internal static class GraphicsTests
{
    public static void Run(TestRunner runner, bool integration)
    {
        runner.Run("graphics: hook stats convert VRAM bytes to megabytes", () =>
        {
            var stats = new HookStats(
                Status: HookStatus.Ready,
                LimiterEnabled: true,
                OverlayEnabled: false,
                TargetFps: 60,
                MeasuredFps: 30,
                FrameCount: 10,
                VramUsedBytes: 2UL * 1024 * 1024,
                VramBudgetBytes: 4UL * 1024 * 1024,
                AdapterLuidLow: 0,
                AdapterLuidHigh: 0,
                Diagnostics: 0);

            Assert.Equal(2.0, stats.VramUsedMegabytes);
            Assert.Equal(4.0, stats.VramBudgetMegabytes);
        });

        runner.Run("graphics: shared memory name includes the pid", () =>
        {
            Assert.Equal(@"Local\ResGuard.Hook.42", HookProtocol.SharedMemoryName(42));
        });

        runner.Run("graphics: shared state layout matches the native ABI", () =>
        {
            Assert.Equal(72, Marshal.SizeOf<HookSharedStateNative>());
            Assert.Equal(0, Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.Magic)).ToInt32());
            Assert.Equal(12, Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.Flags)).ToInt32());
            Assert.Equal(16, Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.TargetFps)).ToInt32());
            Assert.Equal(24, Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.FrameCount)).ToInt32());
            Assert.Equal(40, Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.VramUsedBytes)).ToInt32());
            Assert.Equal(64, Marshal.OffsetOf<HookSharedStateNative>(nameof(HookSharedStateNative.Status)).ToInt32());
        });

        runner.Run("graphics: hook channel reads and writes the shared state", () =>
        {
            int fakePid = int.MaxValue - Random.Shared.Next(1, 100_000);
            string name = HookProtocol.SharedMemoryName(fakePid);
            using MemoryMappedFile mapping = MemoryMappedFile.CreateNew(name, 4096, MemoryMappedFileAccess.ReadWrite);
            using MemoryMappedViewAccessor view = mapping.CreateViewAccessor(
                0, HookProtocol.SharedStateSize, MemoryMappedFileAccess.ReadWrite);
            var state = new HookSharedStateNative
            {
                Magic = HookProtocol.Magic,
                Version = HookProtocol.Version,
                Size = HookProtocol.SharedStateSize,
                Status = (uint)HookStatus.Ready,
            };
            view.Write(0, ref state);

            using HookChannel channel = HookChannel.Open(fakePid, TimeSpan.FromSeconds(2));
            Assert.Equal(0u, channel.TargetFps);
            Assert.True(!channel.LimiterEnabled && !channel.OverlayEnabled, "Flags default to off.");

            channel.TargetFps = 60;
            channel.LimiterEnabled = true;
            channel.OverlayEnabled = true;

            HookStats stats = channel.Read();
            Assert.Equal(60u, stats.TargetFps);
            Assert.True(stats.LimiterEnabled, "The limiter flag should be set.");
            Assert.True(stats.OverlayEnabled, "The overlay flag should be set.");
            Assert.Equal(HookStatus.Ready, stats.Status);

            channel.LimiterEnabled = false;
            Assert.True(!channel.Read().LimiterEnabled, "The limiter flag should be cleared.");

            channel.OverlayOpacity = 200;
            channel.OverlayCorner = 2;
            Assert.Equal(200u, channel.OverlayOpacity);
            Assert.Equal(2u, channel.OverlayCorner);
            Assert.Equal(200u, (channel.Read().Diagnostics >> 8) & 0xFF);

            uint packed = OverlayStyle.Pack(0x7u, 180, 3);
            Assert.Equal(0x7u, packed & OverlayStyle.DiagnosticsMask, "Diagnostics must survive packing.");
            Assert.Equal(180u, OverlayStyle.Opacity(packed));
            Assert.Equal(3u, OverlayStyle.Corner(packed));

            channel.TargetFps = uint.MaxValue;
            Assert.Equal(uint.MaxValue, channel.TargetFps);
            channel.OverlayOpacity = 300;
            Assert.Equal(44u, channel.OverlayOpacity);
            channel.OverlayCorner = 7;
            Assert.Equal(3u, channel.OverlayCorner);
        });

        runner.Run("graphics: GPU preference is written, read and restored", () =>
        {
            string fakeExe = Path.Combine(Path.GetTempPath(), $"resguard-gpu-{Guid.NewGuid():N}.exe");
            RegistryValueSnapshot snapshot = UserGpuPreferences.Capture(fakeExe);
            try
            {
                UserGpuPreferences.Apply(fakeExe, GpuPreference.Integrated);
                Assert.Equal(GpuPreference.Integrated, UserGpuPreferences.Read(fakeExe));

                UserGpuPreferences.Apply(fakeExe, GpuPreference.Discrete);
                Assert.Equal(GpuPreference.Discrete, UserGpuPreferences.Read(fakeExe));
            }
            finally
            {
                snapshot.Restore();
            }
        });

        runner.Run("graphics: GPU preference preserves unrelated tokens", () =>
        {
            Assert.Equal(
                "SwapEffectUpgradeEnable=1;GpuPreference=2;",
                UserGpuPreferences.BuildValue("SwapEffectUpgradeEnable=1;GpuPreference=1;", GpuPreference.Discrete));
            Assert.Equal(
                "SwapEffectUpgradeEnable=1;",
                UserGpuPreferences.BuildValue("SwapEffectUpgradeEnable=1;GpuPreference=1;", GpuPreference.SystemDefault));
            Assert.Equal(
                GpuPreference.Integrated,
                UserGpuPreferences.Parse("SwapEffectUpgradeEnable=1;GpuPreference=1;"));
            Assert.Equal(GpuPreference.SystemDefault, UserGpuPreferences.Parse(null));
        });

        runner.Run("graphics: anti-cheat module names are classified", () =>
        {
            Assert.True(AntiCheatDetector.IsProtectedModuleName("EasyAntiCheat.exe"), "EAC should be protected.");
            Assert.True(AntiCheatDetector.IsProtectedModuleName("vgk.dll"), "Vanguard kernel module should be protected.");
            Assert.True(AntiCheatDetector.IsProtectedModuleName("BEService.exe"), "BattlEye should be protected.");
            Assert.True(!AntiCheatDetector.IsProtectedModuleName("kernel32.dll"), "kernel32 is not anti-cheat.");
            Assert.True(!AntiCheatDetector.IsProtectedModuleName("notepad.exe"), "notepad is not anti-cheat.");
        });

        RunAntiCheatDirectory(runner);

        runner.Run("graphics: display adapters are enumerated and classified", () =>
        {
            Assert.Equal(GpuAdapterClass.Discrete, GpuAdapters.Classify("NVIDIA GeForce RTX 5070 Laptop GPU"));
            Assert.Equal(GpuAdapterClass.Integrated, GpuAdapters.Classify("Intel UHD Graphics 620"));
            Assert.Equal(GpuAdapterClass.Unknown, GpuAdapters.Classify("Some Virtual Display"));
            foreach (GpuAdapter adapter in GpuAdapters.Enumerate())
            {
                Assert.True(!string.IsNullOrWhiteSpace(adapter.Name), "Adapter name must not be empty.");
            }
        });

        runner.Run("graphics: injector refuses the current process", () =>
        {
            Assert.Throws<InvalidOperationException>(() =>
                DllInjector.Inject(Environment.ProcessId, Path.Combine(Path.GetTempPath(), "whatever.dll")));
        });

        if (!integration)
        {
            return;
        }

        runner.Run("graphics: injects the hook into an owned process", () =>
        {
            string hookDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
            if (!File.Exists(hookDll))
            {
                Console.WriteLine("      (skipped: ResGuard.Hook.dll is not present in the test output)");
                return;
            }

            using Process target = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = "/d /c ping -n 60 127.0.0.1",
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;

            try
            {
                Thread.Sleep(500);
                IntPtr module = DllInjector.Inject(target.Id, hookDll);
                Assert.True(module != IntPtr.Zero, "Injection should return the module base.");

                using HookChannel channel = HookChannel.Open(target.Id, TimeSpan.FromSeconds(10));
                HookStats stats = channel.Read();
                Assert.Equal(HookStatus.Ready, stats.Status);
            }
            finally
            {
                if (!target.HasExited)
                {
                    target.Kill();
                }
            }
        });

        runner.Run("graphics: FPS limiter caps a real D3D11 swapchain", () =>
        {
            string hookDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
            string renderer = Path.Combine(AppContext.BaseDirectory, "ResGuard.HookTest.exe");
            if (!File.Exists(hookDll) || !File.Exists(renderer))
            {
                Console.WriteLine("      (skipped: native hook artifacts are not present)");
                return;
            }

            using Process target = Process.Start(new ProcessStartInfo
            {
                FileName = renderer,
                Arguments = "--seconds 5",
                UseShellExecute = false,
            })!;

            try
            {
                Thread.Sleep(300);
                DllInjector.Inject(target.Id, hookDll);
                using HookChannel channel = HookChannel.Open(target.Id, TimeSpan.FromSeconds(10));
                channel.TargetFps = 30;
                channel.LimiterEnabled = true;
                channel.OverlayEnabled = true;

                Thread.Sleep(1500);
                (IntPtr Handle, string Title)? overlay = FindWindow(target.Id, "ResGuardOverlayWindow");
                Assert.True(overlay is not null, "The in-process overlay window should exist.");
                Assert.True(
                    overlay!.Value.Title.Contains("FPS", StringComparison.OrdinalIgnoreCase),
                    $"Unexpected overlay title: {overlay.Value.Title}");
                Console.WriteLine($"      overlay title: {overlay.Value.Title.Replace(Environment.NewLine, " | ")}");

                Assert.True(target.WaitForExit(20_000), "The D3D11 renderer did not exit in time.");
                HookStats stats = channel.Read();
                Assert.True(stats.FrameCount > 20, $"Expected presents, got {stats.FrameCount}.");
                Assert.True(
                    stats.MeasuredFps is > 15 and < 45,
                    $"Expected about 30 FPS through Present/Present1, got {stats.MeasuredFps:0.0}.");
            }
            finally
            {
                if (!target.HasExited)
                {
                    target.Kill();
                }
            }
        });

        runner.Run("graphics: D3D9 Present hook caps FPS", () =>
        {
            string hookDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
            string renderer = Path.Combine(AppContext.BaseDirectory, "ResGuard.HookTest.exe");
            if (!File.Exists(hookDll) || !File.Exists(renderer))
            {
                Console.WriteLine("      (skipped: native hook artifacts are not present)");
                return;
            }

            string report = Path.Combine(Path.GetTempPath(), $"resguard-d3d9-{Guid.NewGuid():N}.txt");
            using Process target = Process.Start(new ProcessStartInfo
            {
                FileName = renderer,
                Arguments = $"--api d3d9 --seconds 5 --delay 2 --report {report}",
                UseShellExecute = false,
            })!;

            try
            {
                Thread.Sleep(300);
                DllInjector.Inject(target.Id, hookDll);
                using HookChannel channel = HookChannel.Open(target.Id, TimeSpan.FromSeconds(10));
                channel.TargetFps = 30;
                channel.LimiterEnabled = true;

                Assert.True(target.WaitForExit(25_000), "The D3D9 renderer did not exit in time.");
                HookStats stats = channel.Read();
                Console.WriteLine($"      d3d9 hook stats: frames={stats.FrameCount} fps={stats.MeasuredFps:0.0} target={stats.TargetFps}");
                Assert.True(stats.FrameCount > 20, $"Expected presents, got {stats.FrameCount}.");

                Assert.True(File.Exists(report), "The renderer should write its report.");
                string reportText = File.ReadAllText(report).Trim();
                Console.WriteLine($"      {reportText}");
                Match match = Regex.Match(reportText, @"fps=([\d.]+)");
                Assert.True(match.Success, $"Unexpected report: {reportText}");
                double rendererFps = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(
                    rendererFps is > 15 and < 45,
                    $"The renderer itself should be capped to about 30 FPS, got {rendererFps:0.0}.");
            }
            finally
            {
                File.Delete(report);
                if (!target.HasExited)
                {
                    target.Kill();
                }
            }
        });

        runner.Run("graphics: Vulkan hook installs on the loader (interception needs a layer)", () =>
        {
            string hookDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
            string renderer = Path.Combine(AppContext.BaseDirectory, "ResGuard.HookTest.exe");
            if (!File.Exists(hookDll) || !File.Exists(renderer))
            {
                Console.WriteLine("      (skipped: native hook artifacts are not present)");
                return;
            }

            using Process target = Process.Start(new ProcessStartInfo
            {
                FileName = renderer,
                Arguments = "--api vulkan-probe --seconds 6",
                UseShellExecute = false,
            })!;

            try
            {
                Thread.Sleep(500);
                DllInjector.Inject(target.Id, hookDll);
                using HookChannel channel = HookChannel.Open(target.Id, TimeSpan.FromSeconds(10));
                uint diagnostics = channel.Read().Diagnostics;
                Console.WriteLine($"      hook diagnostics: 0x{diagnostics:X} (D3D9=1, OpenGL=2, Vulkan=4)");
                Assert.True((diagnostics & 4) != 0, "The Vulkan hook should report installation.");
            }
            finally
            {
                if (!target.HasExited)
                {
                    target.Kill();
                }
            }
        });

        runner.Run("graphics: Vulkan layer caps FPS", () =>
        {
            string hookDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
            string renderer = Path.Combine(AppContext.BaseDirectory, "ResGuard.HookTest.exe");
            string layerDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.VulkanLayer.dll");
            string manifest = Path.Combine(AppContext.BaseDirectory, "ResGuardLayer.json");
            if (!File.Exists(hookDll) || !File.Exists(renderer) || !File.Exists(layerDll) || !File.Exists(manifest))
            {
                Console.WriteLine("      (skipped: native layer artifacts are not present)");
                return;
            }

            string report = Path.Combine(Path.GetTempPath(), $"resguard-vk-layer-{Guid.NewGuid():N}.txt");
            Environment.SetEnvironmentVariable("VK_LAYER_PATH", AppContext.BaseDirectory);
            Environment.SetEnvironmentVariable("VK_INSTANCE_LAYERS", "ResGuard_present_layer");
            try
            {
                using Process target = Process.Start(new ProcessStartInfo
                {
                    FileName = renderer,
                    Arguments = $"--api vulkan --seconds 5 --delay 2 --report {report}",
                    UseShellExecute = false,
                })!;

                try
                {
                    Thread.Sleep(300);
                    DllInjector.Inject(target.Id, hookDll);
                    using HookChannel channel = HookChannel.Open(target.Id, TimeSpan.FromSeconds(10));
                    channel.TargetFps = 30;
                    channel.LimiterEnabled = true;

                    Assert.True(target.WaitForExit(25_000), "The Vulkan layer fixture did not exit in time.");
                    Assert.True(File.Exists(report), "The renderer should write its report.");
                    string reportText = File.ReadAllText(report).Trim();
                    Console.WriteLine($"      {reportText}");
                    Match match = Regex.Match(reportText, @"fps=([\d.]+)");
                    Assert.True(match.Success, $"Unexpected report: {reportText}");
                    double rendererFps = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    Assert.True(
                        rendererFps is > 15 and < 45,
                        $"The Vulkan layer should cap to about 30 FPS, got {rendererFps:0.0}.");
                }
                finally
                {
                    if (!target.HasExited)
                    {
                        target.Kill();
                    }
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable("VK_LAYER_PATH", null);
                Environment.SetEnvironmentVariable("VK_INSTANCE_LAYERS", null);
                File.Delete(report);
            }
        });

        runner.Run("graphics: OpenGL wglSwapBuffers hook caps FPS", () =>
        {
            string hookDll = Path.Combine(AppContext.BaseDirectory, "ResGuard.Hook.dll");
            string renderer = Path.Combine(AppContext.BaseDirectory, "ResGuard.HookTest.exe");
            if (!File.Exists(hookDll) || !File.Exists(renderer))
            {
                Console.WriteLine("      (skipped: native hook artifacts are not present)");
                return;
            }

            string report = Path.Combine(Path.GetTempPath(), $"resguard-opengl-{Guid.NewGuid():N}.txt");
            using Process target = Process.Start(new ProcessStartInfo
            {
                FileName = renderer,
                Arguments = $"--api opengl --seconds 5 --delay 2 --report {report}",
                UseShellExecute = false,
            })!;

            try
            {
                Thread.Sleep(300);
                DllInjector.Inject(target.Id, hookDll);
                using HookChannel channel = HookChannel.Open(target.Id, TimeSpan.FromSeconds(10));
                channel.TargetFps = 30;
                channel.LimiterEnabled = true;

                Assert.True(target.WaitForExit(25_000), "The OpenGL renderer did not exit in time.");
                HookStats stats = channel.Read();
                Console.WriteLine($"      opengl hook stats: frames={stats.FrameCount} fps={stats.MeasuredFps:0.0} target={stats.TargetFps}");
                Assert.True(stats.FrameCount > 20, $"Expected presents, got {stats.FrameCount}.");

                Assert.True(File.Exists(report), "The renderer should write its report.");
                string reportText = File.ReadAllText(report).Trim();
                Console.WriteLine($"      {reportText}");
                Match match = Regex.Match(reportText, @"fps=([\d.]+)");
                Assert.True(match.Success, $"Unexpected report: {reportText}");
                double rendererFps = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(
                    rendererFps is > 15 and < 45,
                    $"The renderer itself should be capped to about 30 FPS, got {rendererFps:0.0}.");
            }
            finally
            {
                File.Delete(report);
                if (!target.HasExited)
                {
                    target.Kill();
                }
            }
        });
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

#pragma warning disable CA1838 // Test-only window enumeration.
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hwnd, StringBuilder name, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int maxCount);
#pragma warning restore CA1838

    private static (IntPtr Handle, string Title)? FindWindow(int processId, string className)
    {
        (IntPtr Handle, string Title)? found = null;
        EnumWindows((hwnd, lParam) =>
        {
            _ = GetWindowThreadProcessId(hwnd, out uint owner);
            if (owner != (uint)processId)
            {
                return true;
            }

            var name = new StringBuilder(256);
            _ = GetClassNameW(hwnd, name, name.Capacity);
            if (!string.Equals(name.ToString(), className, StringComparison.Ordinal))
            {
                return true;
            }

            var title = new StringBuilder(512);
            _ = GetWindowTextW(hwnd, title, title.Capacity);
            found = (hwnd, title.ToString());
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static void RunAntiCheatDirectory(TestRunner runner)
    {
        runner.Run("graphics: anti-cheat directories are detected", () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), $"resguard-ac-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                string executable = Path.Combine(directory, "game.exe");
                File.WriteAllText(executable, string.Empty);

                AntiCheatReport clean = AntiCheatDetector.InspectDirectory(executable);
                Assert.True(!clean.IsProtected, $"A clean directory should not be protected: {clean.Reason}");

                Directory.CreateDirectory(Path.Combine(directory, "EasyAntiCheat"));
                AntiCheatReport protectedReport = AntiCheatDetector.InspectDirectory(executable);
                Assert.True(protectedReport.IsProtected, "EasyAntiCheat should be detected.");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        });
    }
}
