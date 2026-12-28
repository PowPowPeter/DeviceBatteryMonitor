<div align="center">

<img src="docs/assets/logo.png" width="76" height="76" alt="Device Battery Monitor" />

# Device Battery Monitor

Real battery levels for wireless mice, keyboards, headsets, and gamepads on Windows 10/11.

<p>
  <a href="README.md"><img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-README-27272a?style=flat-square" alt="Русский" /></a>
  <a href="README.en.md"><img src="https://img.shields.io/badge/English-active-2563eb?style=flat-square" alt="English" /></a>
  <a href="README.de.md"><img src="https://img.shields.io/badge/Deutsch-README-27272a?style=flat-square" alt="Deutsch" /></a>
</p>

<p>
  <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest"><img src="https://img.shields.io/github/v/release/PowPowPeter/DeviceBatteryMonitor?style=flat-square&label=release&color=1f6feb" alt="Latest release" /></a>
  <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/actions"><img src="https://img.shields.io/github/actions/workflow/status/PowPowPeter/DeviceBatteryMonitor/ci.yml?branch=main&style=flat-square&label=build" alt="Build status" /></a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-.NET%208-27272a?style=flat-square" alt="Windows 10/11 .NET 8" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-27272a?style=flat-square" alt="MIT License" /></a>
</p>

[**Download DeviceBatteryMonitor.exe**](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe) · [All releases](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases) · [Issues](https://github.com/PowPowPeter/DeviceBatteryMonitor/issues)

</div>

---

## Interface

| Home — list | Home — grid |
| :---: | :---: |
| ![Home — list](docs/screenshots/home_list.png) | ![Home — grid](docs/screenshots/home_grid.png) |

| Device customization (Dark) | Device customization (Light) |
| :---: | :---: |
| ![Device customization — dark theme](docs/screenshots/customization_dark.png) | ![Device customization — light theme](docs/screenshots/customization_light.png) |

| Analytics & quick settings | Settings |
| :---: | :---: |
| ![Analytics and quick settings](docs/screenshots/customization_analytics.png) | ![Settings](docs/screenshots/settings.png) |

---

## Features

- **Real data only** — no fabricated or estimated percentages. When a device does not expose battery telemetry over supported protocols, `—` is shown instead.
- **Custom design system** (`DeviceBatteryMonitor.DesignSystem`) — custom control templates, battery rings, charts, and crisp DPI-independent vector device artwork.
- **Per-device customization** — custom name, category and icon, icon and indicator colors, four battery color zones, ordering, visibility in tray / compact panel / Floating HUD, and individual alert thresholds.
- **Floating HUD & Gaming Mode** — always-on-top translucent overlay with scale control, global hotkey (`Ctrl+Alt+B`), quick sidebar toggle, and reduced background polling.
- **History & analytics** — logs actual battery readings over day / week / month / all time, runtime estimation, connection timeline, and CSV / JSON export.
- **Universal diagnostics** — pick any detected device to inspect VID/PID, HID interfaces, and report descriptors in read-only mode, export TXT/JSON reports, and open the diagnostic log viewer on demand.
- **GitHub auto-update** — SemVer release checks, optional pre-releases, SHA-256 verification, and safe replacement with rollback support.
- **Personalization & portability** — dark, light, and system themes, 5 accent colors, **RU / EN / DE** UI languages, launch at login, Portable Mode (`portable.flag` / `--portable`), and settings backup/restore.

---

## Supported protocols

| Protocol / source | Details | Support |
| :--- | :--- | :---: |
| **Bluetooth Classic / LE (PnP)** | `DEVPKEY_Bluetooth_BatteryLevel`, `AssociationEndpoint` state | Yes |
| **Bluetooth LE GATT** | Battery Service `0x180F` / `0x2A19` | Yes |
| **Logitech HID++ 2.0** | Unifying, Logi Bolt, LIGHTSPEED, Nano (`0x1004` / `0x1000` / `0x0005`) | Yes |
| **Sony PlayStation HID** | DualShock 4, DualSense, DualSense Edge (USB / Bluetooth) | Yes |
| **Windows Gaming Input / XInput** | Exact `%` or discrete `Empty` / `Low` / `Medium` / `Full` levels | Yes |
| **Standard HID Battery** | Usage Page `0x06/0x20`, `0x85/0x65..0x66` | Yes |
| **Proprietary 2.4 GHz receivers** | Not every model reports battery over standard APIs; read-only probing only | Partial |

> Not all wireless peripherals—especially certain budget 2.4 GHz mice and headsets—report battery telemetry to Windows. In those cases, Device Battery Monitor shows the connection status and `—` rather than inventing a percentage.

---

## Quick start

1. Download [`DeviceBatteryMonitor.exe`](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe) (self-contained Windows x64 binary, no .NET Runtime needed).
2. Run it — no installer required.
3. Optionally enable startup launch under **Settings → System & Profiles**.

For **Portable Mode**, place an empty `portable.flag` file next to the executable or launch with `--portable`; settings and history are stored in `Data\`.

<details>
<summary><strong>Build from source</strong></summary>

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10 (19041+) or Windows 11.

```powershell
git clone https://github.com/PowPowPeter/DeviceBatteryMonitor.git
cd DeviceBatteryMonitor

# Run unit tests (135 tests)
dotnet test DeviceBatteryMonitor.sln -c Release

# Build solution
dotnet build DeviceBatteryMonitor.sln -c Release

# Publish self-contained single-file EXE
powershell -ExecutionPolicy Bypass -File .\publish.ps1

# Framework-dependent EXE (requires .NET 8 Desktop Runtime)
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -FrameworkDependent
```

Output is written to `publish\DeviceBatteryMonitor.exe`.

</details>

<details>
<summary><strong>Project layout</strong></summary>

```text
DeviceBatteryMonitor/
├── .github/workflows/ci.yml              # GitHub Actions (build & tests)
├── docs/
│   ├── assets/logo.png                   # 256×256 app logo
│   └── screenshots/                      # UI screenshots
├── src/
│   ├── DeviceBatteryMonitor.Core/        # Models, Windows API providers, analytics, updater
│   ├── DeviceBatteryMonitor.DesignSystem/# Theme tokens, control templates, artwork, charts
│   └── DeviceBatteryMonitor.App/         # WPF shell, HUD, Gaming Mode, diagnostics, RU/EN/DE
├── tests/
│   └── DeviceBatteryMonitor.Core.Tests/  # 135 unit tests
├── DeviceBatteryMonitor.sln
├── publish.ps1
├── CONTRIBUTING.md
└── LICENSE
```

</details>

## Limitations

- **Windows 10 (19041+) / Windows 11 only** — built with WPF / .NET 8 and native Windows APIs (`SetupAPI`, `CfgMgr32`, WinRT GATT, XInput).
- **Floating HUD** — a standalone always-on-top window, not a native Xbox Game Bar SDK widget.
- **Hardware support** — if a device's firmware does not expose battery telemetry over standard interfaces, its percentage cannot be read.

## License

[MIT](LICENSE)
