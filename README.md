# ResGuard

Windows resource governor for CPU, RAM and (later) GPU limits.

Stage 1 (current): console launcher built on Windows Job Objects.
Stage 2 (next): CPU calibrator and JSON preset database.
Stage 3: GUI, shortcuts and watchdog.
Stage 4: graphics module, FPS/VRAM limiter and overlay.

## Safety rules baked into the tool

- CPU hard cap can never be configured below 5% of a single logical core.
- RAM limit can never be configured below 512 MB.
- `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` is opt-in (`--kill-on-close`), so closing
  the launcher releases limits without killing the target by default.
- All child processes of the target stay inside the same Job Object.
