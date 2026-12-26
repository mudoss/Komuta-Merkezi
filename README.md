# Komuta Merkezi (Command Center)

**Komuta Merkezi** brings the everyday parts of MSI Afterburner + RTSS into a single, independent Windows
application:

- **GPU monitoring** with live graphs and an in-game **OSD** (with a live-preview editor),
- **AMD GPU tuning** — core clock limits, voltage, memory clock, power limit, fan mode / fan curve, Zero RPM,
- **FPS limiter** for games,
- **Profiles** with import / export,
- **Global hotkeys**.

Built with .NET 8 (WPF) and a native C++ layer (hook, injector, Vulkan layer, watchdog). Interface in **English
and Turkish**, following the Windows theme, accent colour and Windows 10/11 style.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4)
![C++](https://img.shields.io/badge/native-C%2B%2B-00599C)
![License](https://img.shields.io/badge/license-MIT-green)

## Screenshots

| Command Center (dashboard) | OSD editor |
| --- | --- |
| ![Dashboard](docs/screenshots/dashboard.png) | ![OSD editor](docs/screenshots/osd-editor.png) |

| Settings |
| --- |
| ![Settings](docs/screenshots/settings.png) |

## Download

- **`Komuta Merkezi.exe`** — portable, self-contained (no .NET installation needed), runs with administrator rights.
- **`Komuta Merkezi.zip`** — contains the installer `KomutaMerkezi-Setup-1.0.0.exe` (Program Files, Start menu
  shortcut, uninstall entry).

from the [Releases](https://github.com/mudoss/Komuta-Merkezi/releases) page.

> **Status — please read.** This project was written but **never compiled, run or tested on any hardware** before
> it was published here. The first build and all experiments happen on your machine. Build or runtime errors are
> possible. Know what each setting does before you change it; an overclock that freezes Windows cannot always be
> recovered. When the system boots again the safe settings are restored.

Requirements: Windows 10/11 x64, internet for the NuGet packages (and for installing tools if they are missing).
The app runs as administrator (sensor driver and GPU settings).

## Features

- **Command Center (Afterburner layout):** sliders on the left, live graphs of the OSD-selected statistics on the
  right (GPU Edge and Junction separate; min/max, CSV export). Settings apply to AMD Radeon only: core min/max
  clock, voltage, memory clock, power limit, fan mode / fan curve, Zero RPM. Controls that are not supported show
  "not supported". There is no temperature limit in ADLX.
- **FPS limiter:** independent of the OSD. You attach it to a game **manually** (chosen from a list). No automatic
  game scanning, profiles or transitions.
- **OSD:** every statistic can be toggled separately; the preview uses the same drawing code as the in-game OSD;
  position it by dragging.
- **Profiles:** managed manually; import / export; automatic settings backups in `%AppData%\GpuKontrol\backups`.
- **Default hotkeys:** `Ctrl+Alt+O` OSD, `Ctrl+Alt+L` limiter, `Ctrl+Alt+N` next OSD layout, `Ctrl+Alt+F` next FPS preset.
- **Signature:** the `build.bat` scripts sign with a self-signed "mudoss" certificate. The warning disappears only
  on a PC that trusts the certificate; to undo: `powershell -ExecutionPolicy Bypass -File installer\sign.ps1 -Untrust`.

## Known limitations (read carefully)

- **Not tested.** No feature has been verified on real hardware. No RTSS-level frame pacing is claimed; that can
  only be seen in your own tests.
- **OC / UV:** AMD (ADLX) is complete; NVIDIA (NVML) is **experimental, never tested on a real card**: core/memory
  clock offsets, clock cap, power and temperature limits, fixed/software fan. There is no voltage–frequency curve
  editing. On Intel, monitoring only.
- **OSD:** available for DirectX 9/10/11/12, OpenGL (compatibility profile) and Vulkan. There is no OSD in the
  OpenGL core profile — contexts in the OpenGL core profile are not drawn. Colours may look different under HDR.
- **DirectX 8 and older are not supported** (a deliberate decision). Under DirectX 12 the OSD uses command-queue
  capture; multi-queue games may have problems.
- **Anti-cheat:** in protected games the attach is refused; the OSD and limiter cannot be used there. No protection
  is bypassed.
- **Attaching to a game is manual** and is done after the game has started. The Vulkan layer takes effect when the
  game is restarted.
- **CPU temperature, power and core clocks** need the PawnIO driver. The official installer is embedded in the
  program; setup installs it silently and hides it from the *Add or remove programs* list; the portable build
  installs it with your consent (no internet needed).
- **OC / UV safety:** a 20-second monitoring loop is not a stress test. A completely frozen Windows cannot be
  recovered immediately; when the system runs again, safe settings are restored.
- The interface is built in code; some controls may keep their Windows default look.

Architecture and security design: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
Third-party licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Build from source (one step)

1. Extract the ZIP into a folder (the path may contain spaces or brackets).
2. Double-click **`build.bat`**.

The script checks for the .NET 8 SDK, Visual C++ Build Tools and Inno Setup in order. Missing tools are installed
with your consent through the official method (`winget`). It then builds the native components (x64 + x86) and the
.NET application in Release, produces the self-contained x64 portable build and the Inno Setup installer, and
verifies all outputs.

| Output | Location |
| --- | --- |
| Portable | `Release\Portable\KomutaMerkezi.exe` |
| Installer | `Release\Installer\KomutaMerkezi-Setup-1.0.0.exe` |
| Build logs | `Release\logs\` |

A GitHub Actions workflow (`.github/workflows/build.yml`) runs the same build on every push to `main`.

## Project layout

| Path | Purpose |
| --- | --- |
| `src/app/` | .NET 8 WPF application: `Core/` (driver setup, game attach/link), `Driver/`, `Gpu/` (controller, native bindings, profiles, safe store), `Monitoring/` (sensors, fallbacks), `Osd/` (OSD service, stats, atlas, pixel font), `Settings/`, `Ui/`, `Fonts/`, `Theme.xaml`, `App.xaml` |
| `src/native/` | C++ layer: `common/`, `gpu/`, `hook/`, `injector/`, `vulkan/`, `watchdog/`, `third_party/`; `build-native.cmd` |
| `installer/` | `GpuKontrol.iss` (Inno Setup), `sign.ps1` (self-signed certificate), wizard images |
| `docs/ARCHITECTURE.md` | Architecture and security design |
| `build.bat` | One-click build |
| `sertifikaya-guven.bat` | Trust the self-signed certificate (Turkish file name) |

## License

[MIT](LICENSE) — free to use, modify and redistribute. Third-party components are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
