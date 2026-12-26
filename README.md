# Komuta Merkezi (Command Center)

GPU monitoring, AMD tuning, in-game OSD and an FPS limiter in one Windows app — the everyday parts of MSI Afterburner + RTSS.
Built with .NET 8 (WPF) and a native C++ layer; English and Turkish interface.

| Command Center | OSD editor |
| --- | --- |
| ![Dashboard](docs/screenshots/dashboard.png) | ![OSD editor](docs/screenshots/osd-editor.png) |

| Settings |
| --- |
| ![Settings](docs/screenshots/settings.png) |

## Features

- **Command Center:** GPU / CPU graphs and live telemetry; AMD Radeon tuning — core clock limits, voltage, memory
  clock, power limit, fan mode / fan curve, Zero RPM
- **FPS limiter** attached to a game manually (no automatic game scanning or profiles)
- **OSD** with per-statistic toggles, live preview, drag positioning and global hotkeys
- **Profiles** with import / export and automatic backups in `%AppData%\GpuKontrol\backups`
- Default hotkeys: `Ctrl+Alt+O` OSD, `Ctrl+Alt+L` limiter, `Ctrl+Alt+N` next OSD layout, `Ctrl+Alt+F` next FPS preset

## Download

From the [Releases](https://github.com/mudoss/Komuta-Merkezi/releases) page:

- **`KomutaMerkezi.exe`** — portable, self-contained, runs as administrator
- **`KomutaMerkezi-Setup-1.0.0.exe`** — installer (Program Files, Start menu shortcut, uninstall entry)

> **Status:** this project was written but never compiled, run or tested on real hardware before publication.
> OC / UV on NVIDIA is experimental; OSD needs DirectX 9–12, OpenGL (compatibility profile) or Vulkan; CPU
> temperature, power and core clocks need the PawnIO driver. See `docs/ARCHITECTURE.md` for design details.

## Build

Double-click **`build.bat`**. It checks for the .NET 8 SDK, Visual C++ Build Tools and Inno Setup (installing missing
tools via `winget` with your consent), builds the native and .NET parts, and produces:

| Output | Location |
| --- | --- |
| Portable | `Release\Portable\KomutaMerkezi.exe` |
| Installer | `Release\Installer\KomutaMerkezi-Setup-1.0.0.exe` |

## License

[MIT](LICENSE) — third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
