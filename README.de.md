<div align="center">

<img src="docs/assets/logo.png" width="76" height="76" alt="Device Battery Monitor" />

# Device Battery Monitor

Echter Akkustand für kabellose Mäuse, Tastaturen, Headsets und Gamepads unter Windows 10/11.

<p>
  <a href="README.md"><img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-README-27272a?style=flat-square" alt="Русский" /></a>
  <a href="README.en.md"><img src="https://img.shields.io/badge/English-README-27272a?style=flat-square" alt="English" /></a>
  <a href="README.de.md"><img src="https://img.shields.io/badge/Deutsch-active-2563eb?style=flat-square" alt="Deutsch" /></a>
</p>

<p>
  <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest"><img src="https://img.shields.io/github/v/release/PowPowPeter/DeviceBatteryMonitor?style=flat-square&label=release&color=1f6feb" alt="Latest release" /></a>
  <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/actions"><img src="https://img.shields.io/github/actions/workflow/status/PowPowPeter/DeviceBatteryMonitor/ci.yml?branch=main&style=flat-square&label=build" alt="Build status" /></a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-.NET%208-27272a?style=flat-square" alt="Windows 10/11 .NET 8" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-27272a?style=flat-square" alt="MIT License" /></a>
</p>

[**DeviceBatteryMonitor.exe herunterladen**](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe) · [Alle Releases](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases) · [Issues](https://github.com/PowPowPeter/DeviceBatteryMonitor/issues)

</div>

---

## Oberfläche

| Startseite — Liste | Startseite — Raster |
| :---: | :---: |
| ![Startseite — Liste](docs/screenshots/home_list.png) | ![Startseite — Raster](docs/screenshots/home_grid.png) |

| Geräteanpassung (Dunkel) | Geräteanpassung (Hell) |
| :---: | :---: |
| ![Geräteanpassung — dunkles Design](docs/screenshots/customization_dark.png) | ![Geräteanpassung — helles Design](docs/screenshots/customization_light.png) |

| Analyse & Schnellzugriff | Einstellungen |
| :---: | :---: |
| ![Analyse und Schnellzugriff](docs/screenshots/customization_analytics.png) | ![Einstellungen](docs/screenshots/settings.png) |

---

## Funktionen

- **Nur echte Messwerte** — keine erfundenen oder geschätzten Prozentzahlen. Wenn ein Gerät keinen Akkustand liefert, wird `—` angezeigt.
- **Eigenes Design-System** (`DeviceBatteryMonitor.DesignSystem`) — angepasste Steuerelemente, Akkuringe, Diagramme und skalierbare Vektorillustrationen für jede DPI-Stufe.
- **Individuelle Geräteanpassung** — eigener Name, Kategorie und Symbol, Farben für Symbol und Anzeige, vier Farbzonen, Reihenfolge, Sichtbarkeit in Tray / Kompaktansicht / Floating HUD sowie eigene Warnschwellen.
- **Floating HUD & Gaming Mode** — halbtransparentes Overlay über Fenstern mit Skalierung, globalem Hotkey (`Ctrl+Alt+B`), Schnellschalter in der Seitenleiste und reduziertem Hintergrund-Polling.
- **Verlauf & Analyse** — Aufzeichnung echter Akkustände für Tag / Woche / Monat / Gesamt, Laufzeitschätzung, Verbindungsverlauf und CSV-/JSON-Export.
- **Universelle Diagnose** — Auswahl jedes erkannten Geräts, Anzeige von VID/PID, HID-Schnittstellen und Deskriptoren im Read-only-Modus, TXT/JSON-Export und separates Protokollfenster.
- **GitHub Auto-Update** — Versionsprüfung nach SemVer, optionale Pre-Releases, SHA-256-Prüfung und sicherer Austausch mit Rollback.
- **Personalisierung & portabler Modus** — dunkles, helles und System-Design, 5 Akzentfarben, Sprachen **RU / EN / DE**, Autostart, Portable Mode (`portable.flag` / `--portable`) und Einstellungs-Backups.

---

## Unterstützte Protokolle

| Protokoll / Quelle | Details | Unterstützung |
| :--- | :--- | :---: |
| **Bluetooth Classic / LE (PnP)** | `DEVPKEY_Bluetooth_BatteryLevel`, `AssociationEndpoint`-Status | Ja |
| **Bluetooth LE GATT** | Battery Service `0x180F` / `0x2A19` | Ja |
| **Logitech HID++ 2.0** | Unifying, Logi Bolt, LIGHTSPEED, Nano (`0x1004` / `0x1000` / `0x0005`) | Ja |
| **Sony PlayStation HID** | DualShock 4, DualSense, DualSense Edge (USB / Bluetooth) | Ja |
| **Windows Gaming Input / XInput** | Exakte `%` oder Stufen `Empty` / `Low` / `Medium` / `Full` | Ja |
| **Standard-HID-Batterie** | Usage Page `0x06/0x20`, `0x85/0x65..0x66` | Ja |
| **Proprietäre 2,4-GHz-Empfänger** | Nicht jedes Modell meldet den Akkustand über Standard-APIs; nur Read-only | Teilweise |

> Nicht alle kabellosen Geräte — insbesondere einige günstige 2,4-GHz-Mäuse und Headsets — melden ihren Akkustand an Windows. In diesen Fällen zeigt Device Battery Monitor den Verbindungsstatus und `—`, ohne Prozentwerte zu erfinden.

---

## Schnellstart

1. [`DeviceBatteryMonitor.exe`](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe) herunterladen (eigenständige Windows-x64-Datei, keine .NET-Runtime erforderlich).
2. Starten — keine Installation nötig.
3. Optional den Autostart unter **Einstellungen → System & Profile** aktivieren.

Für den **Portable Mode** einfach eine leere Datei `portable.flag` neben die EXE legen oder mit `--portable` starten — Einstellungen und Verlauf werden in `Data\` gespeichert.

<details>
<summary><strong>Aus dem Quellcode kompilieren</strong></summary>

Voraussetzungen: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), Windows 10 (19041+) oder Windows 11.

```powershell
git clone https://github.com/PowPowPeter/DeviceBatteryMonitor.git
cd DeviceBatteryMonitor

# Modultests (135 Tests)
dotnet test DeviceBatteryMonitor.sln -c Release

# Projektmappe kompilieren
dotnet build DeviceBatteryMonitor.sln -c Release

# Eigenständige Single-File-EXE veröffentlichen
powershell -ExecutionPolicy Bypass -File .\publish.ps1

# Kompakte EXE (.NET 8 Desktop Runtime erforderlich)
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -FrameworkDependent
```

Die fertige Datei liegt unter `publish\DeviceBatteryMonitor.exe`.

</details>

<details>
<summary><strong>Projektstruktur</strong></summary>

```text
DeviceBatteryMonitor/
├── .github/workflows/ci.yml              # GitHub Actions (Build & Tests)
├── docs/
│   ├── assets/logo.png                   # Logo 256×256
│   └── screenshots/                      # Screenshots der Oberfläche
├── src/
│   ├── DeviceBatteryMonitor.Core/        # Modelle, Windows-API-Provider, Analyse, Updater
│   ├── DeviceBatteryMonitor.DesignSystem/# Design-Tokens, Vorlagen, Illustrationen, Diagramme
│   └── DeviceBatteryMonitor.App/         # WPF-Oberfläche, HUD, Gaming Mode, Diagnose, RU/EN/DE
├── tests/
│   └── DeviceBatteryMonitor.Core.Tests/  # 135 Modultests
├── DeviceBatteryMonitor.sln
├── publish.ps1
├── CONTRIBUTING.md
└── LICENSE
```

</details>

## Einschränkungen

- **Nur Windows 10 (19041+) / Windows 11** — basiert auf WPF / .NET 8 und nativen Windows-APIs (`SetupAPI`, `CfgMgr32`, WinRT GATT, XInput).
- **Floating HUD** — eigenständiges Fenster im Vordergrund, kein natives Xbox-Game-Bar-SDK-Widget.
- **Hardware** — wenn die Firmware keinen Akkustand über Standardschnittstellen ausgibt, lässt sich kein Prozentwert ermitteln.

## Lizenz

[MIT](LICENSE)
