# Changelog

## 1.0.0

### Ядро
- Job Object launcher: affinity, CPU hard cap, job и per-process memory, priority,
  опциональный `KILL_ON_JOB_CLOSE`.
- Присоединение к уже запущенному процессу и несколько приложений в одной GUI-сессии.
- Профили по приложениям, автоопределение ПО и категорий.
- Защитные пороги: 5% одного ядра, 512 МБ.

### Графика
- Хуки DXGI `Present`/`Present1`, D3D9 `Present`, OpenGL `wglSwapBuffers`.
- Vulkan layer для `vkQueuePresentKHR`.
- FPS-лимитер, GPU copy bandwidth benchmark, внутрипроцессный и внешний оверлеи.
- Переключение iGPU/dGPU с откатом watchdog.

### Безопасность и автоматизация
- Watchdog с бюджетом отката 1 секунда.
- Античит-детект и режим «Только CPU/RAM».
- CLI: JSONL, dry-run, monitor, timeout, живые метрики, пресеты, `hardware --json`.
- MSIX-установщик и портативная self-contained сборка.

### Ограничения
- Нет жёсткого VRAM-cap и NVAPI power limit.
- Дисковое I/O не поддерживается Windows 10 1607+.
