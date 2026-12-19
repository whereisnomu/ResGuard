<div align="center">

# ResGuard

**Ограничения позволяют создавать что-то реально прикольное!**

Ограничитель ресурсов приложений под Windows: CPU, RAM, affinity, приоритет,
GPU/FPS-хук и оверлей. Работает и с запуском, и с уже открытыми приложениями,
и может ограничивать несколько приложений одновременно.

![Windows 10/11 x64](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)
![Hook](https://img.shields.io/badge/hook-C%2B%2B20%20%C2%B7%20DXGI%20%7C%20D3D9%20%7C%20OpenGL-00599C)
![Tests](https://img.shields.io/badge/tests-125%2F125-brightgreen)
![Version](https://img.shields.io/badge/version-1.0.0-blue)
![License](https://img.shields.io/badge/license-MIT-green)
[![Author](https://img.shields.io/badge/author-whereisnomu-181717)](https://github.com/whereisnomu)

</div>

![ResGuard, светлая тема](docs/images/gui-light.png)

## Идея

Современное железо расслабляет: разработчики не оптимизируют код, музыканты
перегружают микс плагинами, художники забывают про бюджет полигонов. ResGuard даёт
возможность «пересесть» на слабую машину образца 2012–2018 годов в один клик и
делать чистые, оптимизированные проекты.

Это **не эмулятор железа**: ResGuard ограничивает реальные ресурсы (Windows Job
Objects, affinity, CPU hard cap, память, FPS) и подбирает их под выбранный
профиль слабого компьютера.

## Возможности

| Возможность | Что делает |
| --- | --- |
| Лимиты CPU и RAM | Job Object: affinity, `CPU_RATE_CONTROL_HARD_CAP`, `JobMemoryLimit`, лимит на процесс |
| Несколько приложений | Каждый запуск/attach добавляет строку со своим Job Object и watchdog |
| Присоединение к процессу | Ограничение уже запущенного приложения по PID |
| Приоритет | `idle`, `below-normal`, `normal`, `above-normal`, `high` |
| Профили | Автосохранение настроек по каждому `.exe`, точный список ядер, категория |
| Автоопределение ПО | Имя, издатель, версия, категория (офис, браузер, игра, IDE, медиа…) + авто-настройки |
| Пресеты | 17 аппаратных конфигураций + 6 performance-тиров (`potato`, `low`, `medium`, `high`, `ps2-emulator`, `retro-game`), импорт/экспорт |
| GPU/FPS-хук | DXGI `Present`/`Present1`, D3D9 `Present`, OpenGL `wglSwapBuffers` |
| Оверлей | Внутрипроцессный GDI-оверлей (FPS, время кадра, VRAM) и внешний WPF-оверлей |
| Watchdog | Отдельный процесс: откат настроек GPU-реестра и завершение Job при сбое/зависании |
| Калибратор | Относительный CPU-score, параллельное масштабирование, GPU copy bandwidth |
| UI | Светлая/тёмная/ретро-тема, живые метрики, горячие клавиши, экспорт журнала |

## Показатели

| Метрика | Значение |
| --- | --- |
| Автотесты | **96/96** (юнит + интеграционные) |
| FPS cap, D3D11 Present/Present1 | **29.9 FPS** при лимите 30 |
| FPS cap, D3D9 Present | **29.9 FPS** при лимите 30 |
| FPS cap, OpenGL wglSwapBuffers | **29.9 FPS** при лимите 30 |
| Откат watchdog | **56 мс** при бюджете 1000 мс |
| GPU copy bandwidth | ~10 GB/s на встроенной Radeon 610M |
| Определённый CPU | 16 ядер / 32 потока, SMT, L3 64 MB |

## Скриншоты

![ResGuard, тёмная тема](docs/images/gui-dark.png)

![ResGuard, ретро-тема](docs/images/gui-retro.png)

## Быстрый старт

Требования: Windows 10/11 x64, .NET 8 SDK, для GPU-хука — MSVC + Windows SDK + CMake.

```powershell
git clone <this repository>
cd resguard
dotnet build ResGuard.sln -c Release

# опционально: собрать нативный хук
.\scripts\build-native.ps1

# GUI
.\src\ResGuard.Gui\bin\Release\net8.0-windows\ResGuard.Gui.exe
```

CLI:

```powershell
# 2 ядра, 60% CPU, 1 ГБ RAM для запускаемого приложения
.\src\ResGuard.Cli\bin\Release\net8.0-windows\resguard.exe launch "C:\Apps\app.exe" --core-count 2 --cpu-percent 60 --ram-mb 1024

# присоединиться к уже запущенному процессу
.\src\ResGuard.Cli\bin\Release\net8.0-windows\resguard.exe attach 1234 --cores 0-1 --priority below-normal

# что за железо и что за ПО
.\src\ResGuard.Cli\bin\Release\net8.0-windows\resguard.exe hardware --json
```

## Упаковка

```powershell
# портативная self-contained сборка GUI + CLI в artifacts\publish
.\scripts\publish.ps1

# MSIX поверх портативной сборки (без подписи)
.\scripts\package-msix.ps1

# подпись сертификатом (нужен ваш PFX)
.\scripts\package-msix.ps1 -PfxPath .\cert.pfx -PfxPassword "..."
```

MSIX без подписи не устанавливается: для установки нужен сертификат подписи кода
(это отдельный шаг, сертификат предоставляет пользователь).

### Подпись и установка (dev-сертификат)

```powershell
$cert = New-SelfSignedCertificate -Type Custom -Subject "CN=whereisnomu" `
    -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My `
    -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3")
$password = ConvertTo-SecureString "resguard-dev" -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath dev-cert.pfx -Password $password
Export-Certificate -Cert $cert -FilePath dev-cert.cer

.\scripts\package-msix.ps1 -PfxPath dev-cert.pfx -PfxPassword resguard-dev
```

Доверие сертификату требует подтверждения пользователя в диалоге Windows:

```text
двойной клик dev-cert.cer
  -> Установить сертификат
  -> Текущий пользователь
  -> Доверенные корневые центры сертификации
```

После этого:

```powershell
signtool verify /pa artifacts\msix\ResGuard.msix
Add-AppxPackage artifacts\msix\ResGuard.msix
```

Важно: `signtool verify` доверяет сертификату из `CurrentUser`, но
`Add-AppxPackage` проверяет подпись через хранилище **компьютера**. Без
доверия в `LocalMachine\TrustedPeople` установка возвращает
`0x800B0109` («корневой сертификат подписи не доверен»). Добавление
сертификата на уровне компьютера требует прав администратора:

```powershell
# в сеансе администратора
Import-Certificate -FilePath dev-cert.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage artifacts\msix\ResGuard.msix
```

Dev-сертификат нужен только для локальной проверки. Для распространения
используйте свой сертификат подписи кода (PFX) с тем же `Publisher`, что в
`AppxManifest.xml` (`CN=whereisnomu` или ваша организация).

## CLI для агентов и программистов

- `--json` — JSONL-записи `plan`/`result`, `--quiet` — только код выхода.
- `--dry-run` — проверить конфигурацию без запуска.
- `--monitor` — без лимитов, только статистика.
- `--timeout <сек>`, `--stats-interval <сек>` — ограниченное время жизни и живые метрики.
- `--auto` и `--perf-preset` — автоматические лимиты по ПО или тиру.
- `hardware --json` — топология, кэши, CPUID, память, питание, GPU.

Полные справочники: [docs/CLI.md](docs/CLI.md) и [docs/AGENT_GUIDE.md](docs/AGENT_GUIDE.md).

## Как это работает

- **Job Objects** (`CreateJobObjectW` → `SetInformationJobObject` →
  `CreateProcessW(CREATE_SUSPENDED)` → `AssignProcessToJobObject` → `ResumeThread`)
  ограничивают дерево процессов целиком.
- **Watchdog** живёт отдельным процессом, получает heartbeat и при сбое
  восстанавливает значения реестра из журнала и освобождает Job.
- **Нативный хук** (`ResGuard.Hook.dll`) патчит `Present`/`Present1` DXGI,
  `Present` D3D9 (inline-hook с проверкой пролога) и `wglSwapBuffers` OpenGL;
  FPS-кап и pacing общие для всех API.
- **Пресеты** хранят реальные характеристики железа; оценка score-диапазона
  калибруется по одной измеренной опорной точке и помечается как `estimated`.

## Честные ограничения

- **Vulkan**: хук `vkQueuePresentKHR` устанавливается, но загрузчик Vulkan
  диспетчеризует device-функции через таблицу ICD, поэтому реальный Present не
  перехватывается. Для корректного перехвата нужен Vulkan layer.
- **Жёсткий VRAM-лимит** из user-mode невозможен; VRAM только мониторится.
- **Power limit GPU через NVAPI/ADL** не реализован.
- **Дисковое I/O**: Microsoft помечает `SetIoRateControlInformationJobObject`
  неподдерживаемым с Windows 10 1607; вызов принимается, но не применяется.
- **iGPU/dGPU** переключается штатным предпочтением Windows, а не жёстким
  выбором адаптера.
- **Античиты**: DLL-инъекция не рекомендуется для игр с kernel-античитами
  (EAC, Vanguard, BattlEye). Для них есть режим «Только CPU/RAM».

## Структура

```text
src/ResGuard.Core/     Job Objects, запуск, пресеты, профили, watchdog, графика
src/ResGuard.Cli/      консольный интерфейс
src/ResGuard.Gui/      WPF-приложение (+ --launch и --watchdog)
native/ResGuard.Hook/  C++20 хуки, оверлей, GPU benchmark
tests/ResGuard.Tests/  автотесты и фикстуры нагрузки
```

## Автор

[whereisnomu](https://github.com/whereisnomu)
