# Changelog

## 1.0.2

- Несколько приложений в одной сессии, присоединение к процессу, приоритеты и профили.
- GPU-фильтры и эпохи, 35 аппаратных пресетов и 9 performance-тиров.
- VRAM-бюджет, спарклайны CPU/RAM/FPS/VRAM, настройка оверлея, тёмная и ретро-темы.
- D3D9/OpenGL-хуки, Vulkan layer и GPU copy benchmark.
- Импорт/экспорт пресетов и профилей, расширенная документация и CLI для агентов.

## 1.0.1

- Drag&drop работает по всему окну и принимает ярлыки `.lnk`.
- Поиск процессов учитывает заголовок окна; FL Studio определяется как медиа-приложение.
- Мультиприложение отражено в интерфейсе и README.
- Исправлен путь к самому exe в single-file сборке.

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
