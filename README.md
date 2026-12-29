# Komuta Merkezi

Komuta Merkezi is an all-in-one GPU monitoring, AMD tuning, and in-game OSD utility.

## What It Is Used For
Komuta Merkezi combines GPU/CPU hardware monitoring, AMD performance tuning, an in-game On-Screen Display (OSD), and an FPS limiter into a single powerful Windows application.

---

## Program Features

- **📊 Hardware Monitoring**: Track GPU, CPU, VRAM, and temperature metrics.
- **⚡ AMD Tuning**: Fine-tune clock speeds, voltages, and fan curves.
- **🖥️ In-Game OSD**: Real-time performance overlay while gaming.
- **⏱️ FPS Limiter**: Control frame rates for smoother gameplay.
- **🎛️ Profiles & safe apply**: save and apply GPU profiles; if applying a setting fails, the previous settings are restored.
- **🧩 OSD editor**: design your own overlay — which values to show, their colours and positions — and preview it live.
- **🎮 Global hotkeys**: toggle the OSD or the FPS limiter while in a game (defaults: `Home` = OSD, `End` = FPS limiter); every hotkey can be changed in Settings.
- **🖥️ Works in many games**: the overlay and limiter support Vulkan, DirectX 12, DirectX 11 and OpenGL games; OSD and FPS limiter are independent of each other.
- **🌐 Turkish & English**, tray icon and a dark interface.

---

## Screenshots / Previews

![Preview](docs/screenshots/dashboard.png)

![Preview](docs/screenshots/osd-editor.png)

![Preview](docs/screenshots/settings.png)

![Preview](installer/wizard-side.png)

---

## How to Use

1. Open Komuta Merkezi to monitor system hardware.
2. Configure performance tuning or enable the in-game OSD overlay before launching games.

---

## Download & Install

1. Download `KomutaMerkezi-Setup-1.0.0.exe` from the [Releases](https://github.com/mudoss/Komuta-Merkezi/releases) page and run it (administrator permission is required); `KomutaMerkezi.exe` is the portable build.
2. The setup silently installs the **PawnIO** sensor driver used for CPU temperature, power and clock readings. Without it, CPU temperature and power may not be shown.
3. Requires 64-bit Windows 10 or 11. AMD tuning needs a supported AMD GPU / driver; monitoring also works with NVIDIA.
4. If Windows blocks the driver on your PC, run `sertifikaya-guven.bat` as administrator once.

---

## License

Komuta Merkezi is licensed under the **PolyForm Noncommercial License 1.0.0** — see [LICENSE](LICENSE) or <https://polyformproject.org/licenses/noncommercial/1.0.0>.

- **Allowed:** personal and other non-commercial use (study, hobby projects, private entertainment, research, non-commercial organizations).
- **Not allowed:** commercial use, commercial distribution, or selling the software.

Copyright (c) 2026 mudoss. For commercial licensing, contact the author.
