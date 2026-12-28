# Contributing

Спасибо за интерес к **Device Battery Monitor**!

## Как предложить улучшение или поддержку новой модели

1. Откройте Issue с указанием:
   - модели устройства и производителя;
   - `VID` / `PID` и типа подключения (Bluetooth / BLE / USB 2.4 GHz / кабель);
   - отчёта из окна **Диагностика** (TXT/JSON).
2. Для новых провайдеров батареи придерживайтесь правил проекта:
   - **Никаких выдуманных или приблизительных процентов.**
   - **Строго read-only запросы** — не отправляйте команды записи/прошивки на неизвестные HID-интерфейсы.
   - Покрывайте парсеры и логику модульными тестами в `tests/DeviceBatteryMonitor.Core.Tests`.

## Локальная проверка перед Pull Request

```powershell
dotnet test DeviceBatteryMonitor.sln -c Release
dotnet build DeviceBatteryMonitor.sln -c Release
```
