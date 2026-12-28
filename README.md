<div align="center">

<img src="src/DeviceBatteryMonitor.App/Assets/app.ico" width="88" height="88" alt="Device Battery Monitor" />

# Device Battery Monitor

**Красивое и лёгкое приложение для Windows 10/11, которое показывает реальный заряд беспроводных мышей, клавиатур, наушников и геймпадов.**

[![Latest Release](https://img.shields.io/github/v/release/PowPowPeter/DeviceBatteryMonitor?style=for-the-badge&color=7c3aed)](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/PowPowPeter/DeviceBatteryMonitor/total?style=for-the-badge&color=38bdf8)](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/PowPowPeter/DeviceBatteryMonitor/ci.yml?branch=main&style=for-the-badge&label=build)](https://github.com/PowPowPeter/DeviceBatteryMonitor/actions)
[![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4?style=for-the-badge&logo=windows11&logoColor=white)](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-8.0-512bd4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![License](https://img.shields.io/badge/License-MIT-34d399?style=for-the-badge)](LICENSE)

<br />

### ⬇️ [Скачать DeviceBatteryMonitor.exe (Последний релиз)](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe)

<sub>Автономный один файл (Windows x64, .NET Runtime не требуется) · Все версии: <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/releases">Releases</a></sub>

</div>

---

## Скриншоты

| Главная (список) | Главная (сетка) |
| :---: | :---: |
| ![Главная — список](docs/screenshots/home_list.png) | ![Главная — сетка](docs/screenshots/home_grid.png) |

| Светлая тема | Статистика и график |
| :---: | :---: |
| ![Светлая тема](docs/screenshots/home_light.png) | ![Статистика](docs/screenshots/analytics.png) |

| Виджеты и Floating HUD | Диагностика |
| :---: | :---: |
| ![Виджеты](docs/screenshots/widgets.png) | ![Диагностика](docs/screenshots/diagnostics.png) |

| Gaming Mode | Настройки |
| :---: | :---: |
| ![Gaming Mode](docs/screenshots/gaming.png) | ![Настройки](docs/screenshots/settings.png) |

---

## Возможности

- **Только реальные данные** — никаких фейковых или приблизительных процентов; если устройство не передаёт заряд, приложение честно пишет об этом.
- **Собственная дизайн-система (`DeviceBatteryMonitor.DesignSystem`)** — кастомные шаблоны кнопок, переключателей, слайдеров, списков, колец заряда и графиков в стиле Velo-Volts × Logi Options+.
- **Объёмные векторные иллюстрации устройств** — мышь, TWS-наушники в кейсе, полноразмерные наушники, клавиатура 75%, геймпад, колонка и стилус (чёткие на любом DPI, без внешних картинок).
- **Сворачиваемая боковая панель** с 5 разделами: **Главная**, **Статистика**, **Виджеты**, **Диагностика**, **Настройки** + **Gaming Mode**.
- **История и аналитика** — автоматическая запись изменений заряда, фильтры диапазона (`За сутки` / `За неделю` / `За месяц` / `За всё время`), честный прогноз автономности, журнал подключений и экспорт **CSV / JSON**.
- **Floating HUD** — плавающая панель поверх окон и игр с мини-режимом, настройкой прозрачности и масштаба, выбором устройств и глобальной горячей клавишей (`Ctrl+Alt+B`).
- **Умные уведомления** — пороги **30% / 20% / 10%** с гистерезисом, кастомные toast-уведомления с иконкой устройства, события подключения/отключения, 100%, недоступности данных и ошибок.
- **Персонализация** — тёмная, светлая и системная темы, 5 акцентных цветов, настройка скругления углов, плотность карточек, отключение анимаций, языки **Русский / English / Deutsch**.
- **Трей, Portable Mode и бэкапы** — автозапуск с Windows, хранение данных рядом с EXE (`portable.flag` / `--portable`), экспорт/импорт настроек и встроенная проверка обновлений с откатом.
- **Отдельное окно журнала диагностики** — открывается по кнопке **«Открыть журнал»**, не загромождает экран диагностики; поддерживаются копирование и открытие папки логов.

---

## Поддерживаемые протоколы и устройства

| Источник / Протокол | Что поддерживается | Статус |
| :--- | :--- | :---: |
| **Bluetooth Classic / LE (PnP)** | `DEVPKEY_Bluetooth_BatteryLevel` + статус `AssociationEndpoint` | ✅ Работает |
| **Bluetooth LE GATT** | Battery Service `0x180F` / `0x2A19` | ✅ Работает |
| **Logitech HID++ 2.0** | Unifying, Logi Bolt, LIGHTSPEED, Nano (`0x1004` / `0x1000` / `0x0005`) | ✅ Работает |
| **Sony PlayStation HID** | DualShock 4, DualSense / DualSense Edge (USB / BT) | ✅ Работает |
| **Windows Gaming Input / XInput** | Точный `%` по мВт·ч или уровни `Пусто` / `Низкий` / `Средний` / `Полный` | ✅ Работает |
| **Стандартный HID Battery** | `0x06/0x20`, `0x85/0x65..0x66` | ✅ Работает |
| **SmartBuy RUSH X14 (`SBM724AGK`)** | `VID_1EA7:PID_0064` (`HS6209`), только read-only + отдельная диагностика | ⚠️ Приёмник не отдаёт `%` |

> **Про SmartBuy RUSH X14 (`SBM724AGK`):** безопасная read-only проверка показала, что радиоприёмник `HS6209` (`0xFFB5`) возвращает `ERROR_GEN_FAILURE` на чтение отчёта, а кабель USB Type-C работает только для зарядки. Приложение честно сообщает *«Модель обнаружена, но передача уровня заряда не поддерживается»* и не подставляет выдуманные проценты.

---

## Быстрый старт

### Вариант 1 — Готовый EXE (рекомендуется)
1. Скачайте [`DeviceBatteryMonitor.exe`](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe).
2. Запустите файл — установка не требуется.
3. По желанию включите **«Запускать вместе с Windows»** в разделе **Настройки → Система и профили**.

> Для **Portable Mode** создайте пустой файл `portable.flag` рядом с `DeviceBatteryMonitor.exe` или запустите с флагом `--portable` — данные будут храниться в папке `Data\`.

### Вариант 2 — Сборка из исходников

Требуется [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) на Windows 10 (19041+) / Windows 11.

```powershell
# Клонировать репозиторий
git clone https://github.com/PowPowPeter/DeviceBatteryMonitor.git
cd DeviceBatteryMonitor

# Запустить тесты (45 тестов)
dotnet test DeviceBatteryMonitor.sln -c Release

# Собрать решение
dotnet build DeviceBatteryMonitor.sln -c Release

# Опубликовать автономный один EXE (без .NET Runtime)
powershell -ExecutionPolicy Bypass -File .\publish.ps1

# Компактный вариант (требуется .NET 8 Desktop Runtime)
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -FrameworkDependent
```

Готовый файл появится в `publish\DeviceBatteryMonitor.exe`.

---

## Архитектура

```text
DeviceBatteryMonitor/
├── .github/workflows/ci.yml              # GitHub Actions (сборка и тесты)
├── docs/screenshots/                     # Скриншоты интерфейса
├── src/
│   ├── DeviceBatteryMonitor.Core/        # Модели, Windows API провайдеры, аналитика, уведомления, бэкапы
│   ├── DeviceBatteryMonitor.DesignSystem/# Токены тем, кастомные стили, DbmDeviceArt, кольца и графики
│   └── DeviceBatteryMonitor.App/         # WPF-оболочка, HUD, Gaming Mode, окна диагностики, RU/EN/DE, app.ico
├── tests/
│   └── DeviceBatteryMonitor.Core.Tests/  # 45 модульных тестов
├── DeviceBatteryMonitor.sln
├── publish.ps1
├── CONTRIBUTING.md
└── LICENSE
```

## Ограничения

- **Только Windows 10 (19041+) / Windows 11** — проект использует WPF / .NET 8 и нативные Windows API (`SetupAPI`, `CfgMgr32`, WinRT GATT, XInput). Для Linux и macOS потребуется отдельный UI-слой (например, Avalonia UI) и платформенные бэкенды (`UPower` / `IOKit`).
- Некоторые бюджетные 2.4 ГГц мыши не передают телеметрию аккумулятора по HID.

## Лицензия

Распространяется по лицензии [MIT](LICENSE).
