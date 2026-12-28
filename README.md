<div align="center">

<img src="docs/assets/logo.png" width="76" height="76" alt="Device Battery Monitor" />

# Device Battery Monitor

Реальный заряд беспроводных мышей, клавиатур, наушников и геймпадов в Windows 10/11.

<p>
  <a href="README.md"><img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-active-2563eb?style=flat-square" alt="Русский" /></a>
  <a href="README.en.md"><img src="https://img.shields.io/badge/English-README-27272a?style=flat-square" alt="English" /></a>
  <a href="README.de.md"><img src="https://img.shields.io/badge/Deutsch-README-27272a?style=flat-square" alt="Deutsch" /></a>
</p>

<p>
  <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest"><img src="https://img.shields.io/github/v/release/PowPowPeter/DeviceBatteryMonitor?style=flat-square&label=release&color=1f6feb" alt="Latest release" /></a>
  <a href="https://github.com/PowPowPeter/DeviceBatteryMonitor/actions"><img src="https://img.shields.io/github/actions/workflow/status/PowPowPeter/DeviceBatteryMonitor/ci.yml?branch=main&style=flat-square&label=build" alt="Build status" /></a>
  <img src="https://img.shields.io/badge/Windows%2010%2F11-.NET%208-27272a?style=flat-square" alt="Windows 10/11 .NET 8" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-27272a?style=flat-square" alt="MIT License" /></a>
</p>

[**Скачать DeviceBatteryMonitor.exe**](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe) · [Все релизы](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases) · [Changelog / Issues](https://github.com/PowPowPeter/DeviceBatteryMonitor/issues)

</div>

---

## Интерфейс

| Главная — список | Главная — сетка |
| :---: | :---: |
| ![Главная — список](docs/screenshots/home_list.png) | ![Главная — сетка](docs/screenshots/home_grid.png) |

| Настройка устройства (Dark) | Настройка устройства (Light) |
| :---: | :---: |
| ![Настройка устройства — тёмная тема](docs/screenshots/customization_dark.png) | ![Настройка устройства — светлая тема](docs/screenshots/customization_light.png) |

| Аналитика и быстрые настройки | Настройки |
| :---: | :---: |
| ![Аналитика и быстрые настройки](docs/screenshots/customization_analytics.png) | ![Настройки](docs/screenshots/settings.png) |

---

## Возможности

- **Только реальные данные** — никаких выдуманных или приблизительных процентов. Если устройство не отдаёт заряд через доступные протоколы, отображается `—`.
- **Кастомная дизайн-система** (`DeviceBatteryMonitor.DesignSystem`) — собственные шаблоны контролов, кольца заряда, графики и векторные иллюстрации типов устройств без размытия на любом DPI.
- **Индивидуальная настройка каждого устройства** — имя, категория и иконка, цвета иконки и индикатора, четыре цветовые зоны, порядок, видимость в трее / компактной панели / Floating HUD и персональные пороги уведомлений.
- **Floating HUD и Gaming Mode** — плавающая панель поверх окон с прозрачностью, масштабом, глобальной горячей клавишей (`Ctrl+Alt+B`), быстрым переключателем в боковой панели и экономичным режимом опроса.
- **История и аналитика** — запись реальных изменений заряда, графики за сутки / неделю / месяц / всё время, оценка автономности, журнал подключений и экспорт CSV / JSON.
- **Универсальная диагностика** — выбор любого обнаруженного устройства, просмотр VID/PID, HID-интерфейсов и дескрипторов в режиме read-only, экспорт отчёта в TXT/JSON и отдельное окно журнала.
- **Обновления через GitHub Releases** — проверка по SemVer, опциональные Pre-release, загрузка с проверкой SHA-256 и безопасной заменой с возможностью отката.
- **Персонализация и переносимость** — тёмная, светлая и системная темы, 5 акцентов, языки **RU / EN / DE**, автозапуск с Windows, Portable Mode (`portable.flag` / `--portable`) и резервное копирование настроек.

---

## Поддерживаемые протоколы

| Протокол / источник | Детали | Поддержка |
| :--- | :--- | :---: |
| **Bluetooth Classic / LE (PnP)** | `DEVPKEY_Bluetooth_BatteryLevel`, статус `AssociationEndpoint` | Да |
| **Bluetooth LE GATT** | Battery Service `0x180F` / `0x2A19` | Да |
| **Logitech HID++ 2.0** | Unifying, Logi Bolt, LIGHTSPEED, Nano (`0x1004` / `0x1000` / `0x0005`) | Да |
| **Sony PlayStation HID** | DualShock 4, DualSense, DualSense Edge (USB / Bluetooth) | Да |
| **Windows Gaming Input / XInput** | Точный `%` или уровни `Empty` / `Low` / `Medium` / `Full` | Да |
| **Стандартный HID Battery** | Usage Page `0x06/0x20`, `0x85/0x65..0x66` | Да |
| **Проприетарные 2.4 ГГц приёмники** | Не все модели передают уровень заряда по стандартным API; только read-only проверка | Частично |

> Не все беспроводные модели (особенно часть бюджетных 2.4 ГГц мышей и гарнитур) сообщают уровень заряда системе. В таких случаях приложение корректно показывает статус подключения и `—`, не подставляя случайные или расчётные проценты.

---

## Быстрый старт

1. Скачайте [`DeviceBatteryMonitor.exe`](https://github.com/PowPowPeter/DeviceBatteryMonitor/releases/latest/download/DeviceBatteryMonitor.exe) (автономный файл, Windows x64, .NET Runtime не требуется).
2. Запустите — установка не нужна.
3. При необходимости включите автозапуск в разделе **Настройки → Система и профили**.

Для **Portable Mode** создайте пустой файл `portable.flag` рядом с EXE либо запустите его с аргументом `--portable` — конфигурация и история сохранятся в папке `Data\`.

<details>
<summary><strong>Сборка из исходников</strong></summary>

Требуется [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), Windows 10 (19041+) или Windows 11.

```powershell
git clone https://github.com/PowPowPeter/DeviceBatteryMonitor.git
cd DeviceBatteryMonitor

# Модульные тесты (135 тестов)
dotnet test DeviceBatteryMonitor.sln -c Release

# Сборка решения
dotnet build DeviceBatteryMonitor.sln -c Release

# Автономный один EXE (без .NET Runtime)
powershell -ExecutionPolicy Bypass -File .\publish.ps1

# Компактная сборка (требуется .NET 8 Desktop Runtime)
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -FrameworkDependent
```

Результат появится в `publish\DeviceBatteryMonitor.exe`.

</details>

<details>
<summary><strong>Структура проекта</strong></summary>

```text
DeviceBatteryMonitor/
├── .github/workflows/ci.yml              # GitHub Actions (сборка и тесты)
├── docs/
│   ├── assets/logo.png                   # Логотип 256×256
│   └── screenshots/                      # Скриншоты интерфейса
├── src/
│   ├── DeviceBatteryMonitor.Core/        # Модели, провайдеры Windows API, аналитика, обновления
│   ├── DeviceBatteryMonitor.DesignSystem/# Токены тем, шаблоны контролов, иллюстрации, графики
│   └── DeviceBatteryMonitor.App/         # WPF-интерфейс, HUD, Gaming Mode, диагностика, RU/EN/DE
├── tests/
│   └── DeviceBatteryMonitor.Core.Tests/  # 135 модульных тестов
├── DeviceBatteryMonitor.sln
├── publish.ps1
├── CONTRIBUTING.md
└── LICENSE
```

</details>

## Ограничения

- **Только Windows 10 (19041+) / Windows 11** — приложение построено на WPF / .NET 8 и нативных Windows API (`SetupAPI`, `CfgMgr32`, WinRT GATT, XInput).
- **Плавающий HUD** — отдельное окно поверх остальных приложений, не нативный виджет Xbox Game Bar SDK.
- **Оборудование** — если прошивка устройства не отдаёт уровень заряда по стандартным интерфейсам, процент получить невозможно.

## Лицензия

[MIT](LICENSE)
