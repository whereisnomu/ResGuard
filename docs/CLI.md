# ResGuard CLI reference

Binary: `src\ResGuard.Cli\bin\<Configuration>\net8.0-windows\resguard.exe`
or run from source with `dotnet run --project src\ResGuard.Cli -- ...`.

ResGuard governs **one application process tree** per invocation. It is not a
system-wide throttle.

## Commands

| Command | Purpose |
| --- | --- |
| `resguard launch <exe> [options] [-- <target args>]` | Start an application inside a Job Object |
| `resguard <exe> [options]` | Shorthand for `launch` |
| `resguard attach <pid> [options]` | Govern an already running process |
| `resguard calibrate [--preset-file <path>]` | CPU micro-benchmark and preset match |
| `resguard hardware [--json]` | CPU, GPU, memory and power facts |
| `resguard presets list [--preset-file <path>]` | List hardware presets |
| `resguard presets show <name> [--preset-file <path>]` | Show one preset |
| `resguard presets match "<cpu name>" [--preset-file <path>]` | Match a CPU name to a preset |
| `resguard version` | Print the build version |
| `resguard help` | Full option help |

## Launch / attach options

| Option | Meaning |
| --- | --- |
| `--cores <list>` | Explicit logical CPUs, e.g. `0,2,4` or `0-3` |
| `--core-count <n>` | First n logical CPUs |
| `--cpu-percent <p>` | CPU hard cap as a percent of the selected cores, `0 < p <= 100` |
| `--ram-mb <mb>` | Job committed-memory limit in MiB, minimum 512 |
| `--process-memory-mb <mb>` | Per-process committed-memory limit in MiB, minimum 512 |
| `--priority <level>` | `idle`, `below-normal`, `normal`, `above-normal`, `high` |
| `--kill-on-close` | Terminate the governed tree when the launcher closes |
| `--new-console` | Start the target in a new console window |
| `--working-dir <path>` | Target working directory |
| `--preset-file <path>` + `--preset <name>` | Apply a hardware preset |
| `--auto` | Apply software-category defaults when no limit is given |
| `--monitor` | No CPU/RAM/affinity limits, statistics only |
| `--timeout <seconds>` | Terminate the governed tree after the timeout |
| `--stats-interval <seconds>` | Print live job statistics every s seconds |
| `--dry-run` | Validate and print the plan without starting |
| `--json` | Machine-readable JSONL `plan` and `result` records |
| `--quiet` | No human-readable output, exit code only |

Everything after `--` is passed to the target unchanged.

## Safety floors

The CLI refuses configurations that would starve the shell:

- CPU below 5% of one logical core: for N selected cores the minimum is `5 / N` percent.
- RAM or per-process memory below 512 MiB.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Success (or the target exited with 0) |
| `2` | Usage, validation or launch error |
| `124` | The governed tree was stopped by `--timeout` |
| target code | Any other target exit code is propagated |
| `130` | Ctrl+C with the limits released |

`presets match` returns `1` when no preset matches.

## JSON output

`--json` writes one JSON object per line. Target output still goes to the same
console, so parse only lines starting with `{"type":`.

Plan record:

```json
{"type":"plan","target":"C:\\Windows\\System32\\cmd.exe","software":{"name":"Microsoft Windows Operating System","publisher":"Microsoft Corporation","version":"10.0.26100.8875","category":"Utility"},"cores":[],"affinityMask":null,"cpuPercent":null,"cpuRateHundredths":0,"ramMegabytes":null,"processMemoryMegabytes":null,"priority":null,"killOnClose":false}
```

Result record:

```json
{"type":"result","exitCode":0,"cpuSeconds":0.031,"peakJobMemoryMegabytes":7.7,"totalProcesses":2,"timedOut":false}
```

`resguard hardware --json` prints one indented object with `cpu`, `cpuid`,
`topology`, `memory`, `power` and `gpus`.

## GUI headless modes

The WPF executable also serves shortcuts and agents:

```powershell
ResGuard.Gui.exe --launch "C:\App\app.exe" --cores 0,2 --cpu-percent 60 --ram-mb 1024 --kill-on-close
ResGuard.Gui.exe --watchdog --parent-pid 1234 --target-pid 5678 --job-name ResGuard.Job.x --journal <path> --heartbeat <event> --shutdown <event>
```

The GUI is the intended place for the watchdog; do not start watchdog processes
by hand unless you are reproducing a bug.
