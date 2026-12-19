# Using ResGuard from an agent

ResGuard limits exactly one application tree. It never throttles the whole
system, so every call needs an explicit target (an `.exe` path or a PID).

## Safe workflow

1. Inspect the machine once per session:

   ```powershell
   resguard hardware --json
   ```

   Use `topology.logicalProcessors` and `memory.totalMegabytes` when choosing
   `--cores` and `--ram-mb`, and `gpus` before enabling the hook.

2. Validate a launch without starting anything:

   ```powershell
   resguard launch "C:\Apps\app.exe" --cores 0-1 --cpu-percent 60 --ram-mb 1024 --dry-run --json
   ```

3. Run with structured output and a bounded lifetime:

   ```powershell
   resguard launch "C:\Apps\app.exe" --cores 0-1 --cpu-percent 60 --ram-mb 1024 --timeout 300 --json
   ```

4. Parse the last line whose `type` is `result`; the target's own stdout may be
   interleaved with the JSONL records.

## Rules the tool enforces

- CPU is never below 5% of one logical core (`5 / N` percent for N cores).
- Job and per-process memory are never below 512 MiB.
- System processes, anti-cheat processes and 32-bit targets are refused for
  attach/injection.
- `--cores` and `--core-count` are mutually exclusive.

Do not try to bypass those refusals, target `csrss`/`lsass`/`services`, or inject
into anti-cheat games. The UI disables the hook when an anti-cheat is detected;
the CLI injector refuses it.

## Choosing limits

| Workload | Suggested start |
| --- | --- |
| Office / IDE | `--priority below-normal --cpu-percent 70 --ram-mb 2048` |
| Browser / media | `--cpu-percent 80 --ram-mb 4096` |
| Old game | `--cores 0-1 --cpu-percent 80 --ram-mb 2048` (hook only for DXGI) |
| Benchmark / test | `--monitor --timeout 60 --stats-interval 5` |

`--auto` applies the detected software category defaults when no limit is given.
`resguard presets match "<cpu name>"` maps the installed CPU to a preset.

## Machine-readable facts

- `resguard hardware --json` - CPU topology, caches, CPUID, memory, power, GPUs.
- `resguard calibrate --preset-file presets.json` - relative CPU score and a
  recommended preset.
- `%APPDATA%\ResGuard\profiles.json` - per-application saved settings (GUI).
- `%TEMP%\ResGuard\watchdog.log` - watchdog decisions and rollback timing.

## Exit codes

`0` success, `2` usage/validation error, `124` timeout, `130` Ctrl+C after
releasing limits, otherwise the target exit code.

## GUI

The WPF app is the human surface, but the same executable also supports
`--launch` (headless, used by shortcuts) and `--watchdog` (crash rollback). An
agent that needs a persistent, crash-safe session should start the GUI session or
keep the CLI process alive in the background; the Job Object limits belong to the
process tree, and the watchdog only exists while its launcher lives.
