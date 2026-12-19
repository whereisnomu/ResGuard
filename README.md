# ResGuard

Windows resource governor for CPU, RAM and (later) GPU limits.

Author: [whereisnomu](https://github.com/whereisnomu)

| Stage | Scope | Status |
| --- | --- | --- |
| 1 | CLI + Windows Job Objects core | implemented |
| 2 | CPU calibrator + JSON preset database | implemented |
| 3 | GUI, shortcuts, watchdog | implemented (GPU rollback pending Stage 4) |
| 4 | Graphics module, FPS/VRAM limiter, overlay | implemented with documented limits |

ResGuard governs exactly **one application process tree** per session. It does not throttle the whole system: the target is chosen explicitly (launched or attached), and only that tree receives the Job Object limits.

The GUI is organized as cards (application, launch/attach tabs, session, log),
with CPU/RAM sliders in front and everything else under "Дополнительно".
For automation, see [docs/CLI.md](docs/CLI.md) and [docs/AGENT_GUIDE.md](docs/AGENT_GUIDE.md).

## Stack choice

The core and CLI are **C# on .NET 8**, not C++20:

- All required Job Object APIs (`CreateJobObjectW`, `SetInformationJobObject`,
  `AssignProcessToJobObject`, `CreateProcessW` + `CREATE_SUSPENDED`, `ResumeThread`)
  are fully reachable through `DllImport`, and the .NET 8 runtime ships
  `SafeProcessHandle`, so handle lifetime and finalization already follow the
  Windows rules. Struct layout is pinned explicitly with `StructLayout` and
  verified by tests against the x64 ABI.
- The GUI is **WPF** on the same .NET 8 Windows target: it ships with the Windows
  Desktop runtime, needs no NuGet packages, and reuses the Core library directly,
  with no interop boundary between UI and limiter. Avalonia would add a package
  dependency without a benefit for a Windows-only utility.
- The graphics hook is the only part that is native: a separate C++20 DLL with a
  narrow C ABI (`ResGuard.Hook.dll`), loaded only by the target process. Keeping
  it separate also makes the "CPU/RAM only, no injection" anti-cheat mode a
  runtime decision instead of a compile-time fork.

C++20 for the whole product would make the Win32 core marginally simpler but make
the UI and preset tooling slower to build and harder to maintain. C# for the
product plus C++ for the injected hook is the split with the lowest total cost.

## Solution tree

```text
resguard/
  ResGuard.sln
  Directory.Build.props
  presets.json
  README.md
  src/
    ResGuard.Core/
      Jobs/
        JobObject.cs            # job lifetime, limits, accounting
        JobLimits.cs
        JobObjectInfo.cs        # Win32 structs, constants, info classes
        NativeMethods.cs        # kernel32 P/Invoke declarations
        SafeJobHandle.cs
        JobSnapshot.cs
        JobPriority.cs          # idle..high priority class mapping
      Launch/
        LaunchOptions.cs        # user intent
        LaunchPlan.cs           # validation, affinity/rate conversion
        ProcessLauncher.cs      # CREATE_SUSPENDED -> assign -> ResumeThread
        LaunchResult.cs         # owned process + job, wait/exit/terminate
      Presets/
        CalibrationAnchor.cs    # PassMark ST -> relative ResGuard score anchor
        ResourcePreset.cs       # hardware profile (no limits stored)
        PresetCatalog.cs        # lookup, score ranges, score matching
        PresetStore.cs          # JSON load/save + schema 2 validation
        PresetAdvisor.cs        # score + machine size -> safe limits
        PresetRecommendation.cs
        PresetDataQuality.cs
      Profiles/
        AppProfile.cs           # per-application saved settings
        ProfileCatalog.cs       # case-insensitive lookup by exe path
        ProfileStore.cs         # atomic JSON store + validation
      Software/
        SoftwareCategory.cs
        SoftwareInfo.cs
        SoftwareDetector.cs     # version metadata + process-name heuristics
        CategoryDefaults.cs     # per-category safe starting limits
      Calibration/
        CpuCalibrator.cs        # single-thread + parallel scaling micro-benchmark
        CpuCalibrationResult.cs
        CpuTier.cs
      Host/
        SystemInfo.cs           # CPU marketing name, available RAM
        ShortcutFactory.cs      # IShellLinkW / IPersistFile .lnk creation
        GpuAdapters.cs          # display adapters + VRAM-based iGPU/dGPU classification
      Watchdog/
        WatchdogOptions.cs      # launcher/watchdog contract
        WatchdogRunner.cs       # heartbeat + process wait + rollback
        WatchdogOutcome.cs
        ResourceJournal.cs      # durable pre-change snapshot
        RegistryValueSnapshot.cs
      Graphics/
        GraphicsNativeMethods.cs
        AntiCheatDetector.cs    # directory + module guard, fails closed
        DllInjector.cs          # LoadLibraryW remote thread, x64 checks
        HookSharedState.cs      # native shared-memory ABI
        HookChannel.cs          # FPS/VRAM control and stats
        HookStats.cs
        UserGpuPreferences.cs   # iGPU/dGPU per-app preference
      Validation/
        LimitPolicy.cs          # 5%-of-one-core and 512-MB floors, units
    ResGuard.Cli/
      Program.cs
      CliApplication.cs
      LaunchArguments.cs
      LaunchCommand.cs
      AttachArguments.cs
      AttachCommand.cs
      CalibrateCommand.cs
      PresetsCommand.cs
      ConsoleCancellation.cs
      OutputFormat.cs
    ResGuard.Gui/               # WPF shell, one exe with three modes
      App.cs                  # GUI, --watchdog and --launch entry points
      MainWindow.xaml
      MainWindow.xaml.cs
      LaunchSession.cs        # target + watchdog + heartbeat lifetime
      WatchdogMode.cs
      HeadlessLaunch.cs
      SelfPath.cs
      HookLocator.cs
      OverlayWindow.xaml
      OverlayWindow.xaml.cs
      WindowInterop.cs
  native/
    ResGuard.Hook/
      CMakeLists.txt
      src/
        dllmain.cpp
        present_hook.cpp      # DXGI Present vtable hook + frame pacing
        present_hook.h
        ipc.cpp
        ipc.h
        shared_state.h        # must match HookSharedStateNative
  scripts/
    build-native.ps1
  tests/
    ResGuard.Tests/             # dependency-free console test runner + fixtures
      Program.cs                # tests; also stress/allocate/report fixtures
      TestRunner.cs
      NativeLayoutTests.cs
      LimitPolicyTests.cs
      LaunchPlanTests.cs
      CommandLineTests.cs
      ProcessLauncherTests.cs
      PresetTests.cs
      PresetAdvisorTests.cs
      ProfileTests.cs
      SoftwareTests.cs
      WatchdogTests.cs
      ShortcutTests.cs
      GraphicsTests.cs
      AttachTests.cs
      CalibrationTests.cs
      JobIntegrationTests.cs
```

## Build

Requires Windows x64, .NET 8 SDK (or a newer SDK with the .NET 8 targeting pack)
and no NuGet packages.

```powershell
dotnet build ResGuard.sln -c Release
```

## Run

Notepad with one core, a 25% cap of that core and 512 MB of RAM:

```powershell
dotnet run --project src/ResGuard.Cli -c Release -- launch C:\Windows\System32\notepad.exe --cores 0 --cpu-percent 25 --ram-mb 512
```

CPU stress with a hard cap, 10 seconds (the fixture is in the test project):

```powershell
dotnet run --project src/ResGuard.Cli -c Release -- launch tests\ResGuard.Tests\bin\Release\net8.0-windows\ResGuard.Tests.exe --cores 0 --cpu-percent 50 --ram-mb 512 -- stress --seconds 10
```

RAM limit demonstration (1 GB requested under a 512 MB job limit):

```powershell
dotnet run --project src/ResGuard.Cli -c Release -- launch tests\ResGuard.Tests\bin\Release\net8.0-windows\ResGuard.Tests.exe --cores 0 --ram-mb 512 -- allocate --mb 1024
```

Terminate the whole tree when the launcher closes:

```powershell
dotnet run --project src/ResGuard.Cli -c Release -- launch notepad.exe --kill-on-close
```

Calibration and preset matching:

```powershell
dotnet run --project src/ResGuard.Cli -c Release -- calibrate --preset-file presets.json
dotnet run --project src/ResGuard.Cli -c Release -- presets list --preset-file presets.json
dotnet run --project src/ResGuard.Cli -c Release -- presets show intel-celeron-n4020-2c2t --preset-file presets.json
dotnet run --project src/ResGuard.Cli -c Release -- launch notepad.exe --preset intel-celeron-n4020-2c2t
```

## Stage 2: calibration and preset database

`CpuCalibrator` measures single-thread integer and floating-point throughput, then
parallel integer throughput with one thread per logical CPU. The relative score is
`sqrt(integer Mops * floating Mops)`; parallel scaling is
`parallel throughput / (single-thread throughput * logical CPUs)`. When
`ResGuard.Bench.dll` is present, the calibrator also reports D3D11
device-to-device copy bandwidth for the default adapter.

`presets.json` is a hardware database, not a table of magic limits:

- `anchor` is one measured triple: CPU, ResGuard score, public PassMark single-thread value;
- each preset stores hardware facts and a public PassMark single-thread reference;
- the estimated ResGuard range is `anchor score * reference / anchor PassMark`, widened
  by `uncertaintyFraction` (default ±15%);
- `PresetAdvisor` turns a score and the machine size into limits: half of the logical CPUs
  (one reserved for Windows), a tier CPU cap (60/70/80/90%) and a tier RAM cap
  (1/2/3/4 GB, 2 GB reserved for the OS), clamped to the 512 MB floor.

Explicit measured ranges (`minCpuScore`/`maxCpuScore` with `dataQuality: measured`)
override the estimate. The score is relative to this build, so the shipped ranges are
estimates until `resguard calibrate` runs on each machine.

Performance tiers (`performancePresets`, schema 3) are named limit bundles
independent of the CPU model: `potato`, `low`, `medium`, `high`, `ps2-emulator`
and `retro-game`. Apply one with `--perf-preset <name>` or the "Быстрый пресет"
selector in the GUI.

## Stage 3: GUI, shortcuts, watchdog

```powershell
dotnet run --project src/ResGuard.Gui -c Release
```

The window supports drag-and-drop of a target `.exe`, explicit core count, CPU
percent of the selected cores, RAM in MiB, an optional kill-on-close switch, a
shortcut generator and a log. The anti-cheat banner states that DLL-injection
features (GPU/FPS limiter and overlay) are not recommended with kernel
anti-cheats and that the current mode is CPU/RAM only, without injection.

Generated shortcuts point at `ResGuard.Gui.exe --launch ...`, so one executable
covers the GUI, the headless launcher and the watchdog.

### Watchdog

`LaunchSession` starts a second instance of the same executable with
`--watchdog`:

- the GUI creates named heartbeat (auto-reset) and shutdown (manual-reset) events;
- the watchdog opens the parent process, the target process and the named Job Object;
- it waits on those handles; a missed heartbeat (default 1000 ms), launcher exit
  or non-zero target exit triggers the rollback;
- rollback restores every registry value from the journal and terminates (or
  clears) the governed job; exceeding the 1000 ms deadline exits with code 3;
- the watchdog writes `%TEMP%\ResGuard\watchdog.log`.

The GUI shows the watchdog PID and logs a warning if the watchdog exits while the
target is still running.

The journal (`%TEMP%\ResGuard\journal-<id>.json`) supports string, expand-string,
DWORD, QWORD, multi-string and binary registry values. The GPU preference changed
by the Stage 4 module is captured into the same journal; NVAPI rollback is still
owned by the Stage 4 graphics module. The watchdog mechanism itself is complete
and tested now.

## Stage 4: graphics module, hook and overlay

### Native hook

`native/ResGuard.Hook` is a C++20 DLL that hooks the presentation path in the
target process:

- DXGI `IDXGISwapChain::Present` and `IDXGISwapChain1::Present1` by patching the
  shared vtable entries (D3D10/11/12, and D3D9 apps that go through DXGI);
- D3D9 `IDirect3DDevice9::Present` and OpenGL `wglSwapBuffers` by a
  prologue-checked inline hook. D3D9 builds a separate vtable on the heap for
  every device, so vtable patching cannot work there. The hook uses a 5-byte
  relative jump through a relay allocated near the target when possible, and
  refuses any prologue it cannot relocate safely.
- Vulkan `vkQueuePresentKHR` when `vulkan-1.dll` is already loaded (installation
  is reported in the shared-state diagnostics). Inline hooking of the loader does
  not intercept the per-device dispatch table used by real Vulkan calls; correct
  Vulkan interception requires a Vulkan layer, which is not implemented yet.

On every present it:

- paces frames to the FPS cap from shared memory (`Sleep` + short QPC spin);
- publishes the frame count and measured FPS;
- reads VRAM usage and budget through `IDXGIAdapter3::QueryVideoMemoryInfo`;
- writes everything to `Local\ResGuard.Hook.<pid>` shared memory.

It never renders in-process and is never injected into anti-cheat processes.
The hook covers DXGI-based D3D10/11/12 applications (and D3D9 apps that go
through DXGI); OpenGL and Vulkan are not hooked.

Build it (MSVC + Windows SDK + CMake):

```powershell
cmake -S native/ResGuard.Hook -B native/build -G "Visual Studio 17 2022" -A x64
cmake --build native/build --config Release
.\scripts\build-native.ps1   # same build and copies to artifacts/native
```

The .NET projects copy `artifacts/native/ResGuard.Hook.dll` to their output when
it exists. `ResGuard.HookTest.exe` is a bounded D3D11/D3D9/OpenGL renderer used by
the integration tests to verify that the FPS cap really applies through DXGI
Present/Present1, the D3D9 inline hook and the OpenGL `wglSwapBuffers` hook.

### Injection guard

`DllInjector` uses `VirtualAllocEx` + `WriteProcessMemory` +
`CreateRemoteThread(LoadLibraryW)`. Before injecting it:

- refuses system processes (csrss, lsass, services, wininit, ...);
- refuses processes with known anti-cheat modules (EAC, BattlEye, Vanguard/vgk, Faceit, ...);
- fails closed when the target cannot be inspected;
- refuses 32-bit or non-x64 targets;
- checks the executable directory for anti-cheat installs.

These checks are best-effort, not a guarantee that an anti-cheat will not react.
The UI disables the hook and overlay when any check matches.

### iGPU switch

`UserGpuPreferences` writes the same per-app value Windows uses in
Settings -> Display -> Graphics: `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`,
value name = executable path, data `GpuPreference=1;` (iGPU) or `2;` (dGPU).
The previous value is captured into the watchdog journal before the write, so a
crash restores it. It takes effect the next time the target creates a graphics device.

### Overlay

The overlay has two implementations:

- **in-process** (`native/ResGuard.Hook/src/overlay.cpp`): a topmost,
  click-through, layered GDI window created by the injected DLL, gated by a
  shared-memory flag. The GUI uses it whenever the GPU hook is active.
- **external** (`OverlayWindow` in WPF): used when there is no hook, for example
  in the CPU/RAM-only mode.

Both show FPS/cap, frame time, VRAM when available, and the target's CPU/RAM.

### Honest limits

- VRAM is monitored, not hard-limited: a user-mode hook cannot enforce a driver
  memory budget. The overlay shows usage against the adapter budget.
- NVAPI is not used yet; GPU rollback currently covers registry values.
- The hook covers DXGI Present/Present1, D3D9 Present and OpenGL
  `wglSwapBuffers`; Vulkan is not hooked yet.
- The hook DLL stays loaded until the target exits; the limiter is disabled
  through shared memory instead of `FreeLibrary` (unloading a live hook is unsafe).

## Per-application use: attach, priority, profiles

The governor is per application, never system-wide.

```powershell
# Limit an already running app by PID (children created after the attach inherit the job)
dotnet run --project src/ResGuard.Cli -c Release -- attach 1234 --cores 0-1 --cpu-percent 60 --ram-mb 2048 --priority below-normal

# Same priority option when launching
dotnet run --project src/ResGuard.Cli -c Release -- launch notepad.exe --priority idle
```

- Attaching assigns the existing process to a new Job Object. Processes that
  existed before the attach are not retroactively enrolled; new children are.
- Priority uses the Job Object priority class (`idle`, `below-normal`, `normal`,
  `above-normal`, `high`) and applies to the whole tree.
- The GUI saves a profile per executable in `%APPDATA%\ResGuard\profiles.json`
  and reloads it when the same target is selected again: cores, CPU, RAM,
  kill-on-close, priority, hook, FPS, GPU and overlay settings.
- The GUI exposes an explicit logical-CPU picker, long CPU/RAM/FPS sliders and a
  detected GPU list. Adapters are classified as integrated or discrete from the
  display-class VRAM registry value; selecting one writes the corresponding
  Windows iGPU/dGPU preference.
- Selecting a target auto-detects its version metadata and category (office,
  browser, development, game, media, communication, system, utility). A saved
  profile wins; otherwise category defaults prefill the controls. System and
  unknown targets do not get automatic limits.
- `--auto` (CLI) and the category selector (GUI) apply the detected category
  defaults. "Только мониторинг" launches without CPU/RAM/affinity limits while
  keeping the hook and overlay available.
- GUI extras: saved-profile picker with delete, process-name filter, a live
  CPU/RAM/process/FPS line, Ctrl+Enter to start, Esc to stop, "copy CLI command"
  and log export, preset import/export, and a light/dark theme toggle
  (`--theme dark` starts the GUI in the dark palette).
- The GUI runs several applications at once: every Start/Attach adds a row with
  its own Job Object, watchdog and optional hook; rows stop individually or all
  at once.

## CLI automation

`resguard launch` additionally supports:

| Option | Meaning |
| --- | --- |
| `--dry-run` | validate and print the plan without starting |
| `--json` | JSONL `plan` and `result` records |
| `--monitor` | no CPU/RAM/affinity limits, statistics only |
| `--timeout <s>` | terminate the governed tree after the timeout |
| `--stats-interval <s>` | print live job statistics every s seconds |
| `--process-memory-mb <mb>` | per-process memory limit (minimum 512) |
| `--auto` | apply software-category defaults when no limit is given |
| `--perf-preset <name>` | apply a performance tier (potato, low, medium, high, ps2-emulator, retro-game) |
| `--priority <level>` | job priority class |

`resguard version` prints the build version and
`resguard presets match "<cpu name>"` maps a CPU name to a preset.

`--disk-mbps` / `--disk-iops` call the documented I/O rate control API.
Microsoft marks `SetIoRateControlInformationJobObject` unsupported since
Windows 10 version 1607; on current Windows the call is accepted but not
enforced (measured on the development machine). No supported user-mode
alternative exists for hard disk bandwidth limits.
- Critical system processes are refused. The anti-cheat guard also refuses
  attach to protected processes.

## Semantics

- `--cores` is an explicit CPU list (`0,2,4` or `0-3`); `--core-count N` uses
  logical CPUs `0..N-1`. They are mutually exclusive.
- `--cpu-percent` is a percentage of the **selected cores**, not of the whole
  machine. With 2 of 16 cores selected, 100% becomes the Windows job rate 1250
  (12.5% of total system capacity). The CLI prints both the requested and the
  quantized effective value.
- Windows Job Objects only support one processor group in this stage: the
  machine must report at most 64 logical processors to use core selection.
- `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` is opt-in via `--kill-on-close`. Without
  it, Ctrl+C clears the limits and leaves the target running.
- Every descendant of the target inherits the job unless it explicitly breaks
  away; breakaway is not enabled by this tool.
- The job memory limit is aggregate committed memory (`JobMemoryLimit`), not
  private working set.
- `--priority` sets the job-wide priority class. `attach <pid>` applies the same
  validated limits to an existing process tree, without kernel anti-cheat or
  system targets.

## Safety floors

Enforced in `LimitPolicy`, `LaunchPlan` and `PresetStore`:

- CPU: at least 5% of one logical core (0.05 core). For N selected cores the
  minimum configured percentage is `5 / N`.
- RAM: at least 512 MB.

These prevent a configuration that starves the Windows shell or the GPU driver
of the resources needed to paint the screen.

## How the TZ requirements map here

- **Watchdog:** implemented (`WatchdogRunner`, `LaunchSession` and the
  `--watchdog` mode). It restores the journal and terminates the governed job
  within the one-second deadline, including the iGPU/dGPU registry preference.
- **Anti-cheat compatibility:** the UI shows the kernel-anti-cheat warning and
  the "CPU/RAM only (no injection)" mode; `AntiCheatDetector` disables the hook
  and overlay for protected targets. The best-effort nature of this guard is
  documented above.
- **Graphics module:** DXGI Present hook, FPS cap, VRAM monitoring, iGPU
  preference and an external overlay. Hard VRAM limiting, NVAPI rollback and
  OpenGL/Vulkan are explicit non-goals of this stage.
- **System lockout protection:** the 5%-of-one-core and 512-MB floors are
  enforced in Core and therefore in the UI path (`LaunchPlan`) as well.

## Tests

```powershell
dotnet run --project tests/ResGuard.Tests -c Release
```

Process-launching lifecycle tests are opt-in:

```powershell
dotnet run --project tests/ResGuard.Tests -c Release -- --integration
```
