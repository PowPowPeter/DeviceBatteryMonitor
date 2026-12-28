# Contributing

Thank you for your interest in **Device Battery Monitor**!

## Reporting issues or requesting device support

Open an issue with:
- manufacturer and model name;
- `VID` / `PID` and connection type (Bluetooth / BLE / USB 2.4 GHz / wired);
- an exported TXT/JSON report from the **Diagnostics** window.

## Rules for new battery providers

- **No fabricated or estimated percentages.**
- **Strictly read-only probes** — never send write or firmware commands to unknown HID interfaces.
- Cover parsing and logic with unit tests in `tests/DeviceBatteryMonitor.Core.Tests`.

## Local verification before a pull request

```powershell
dotnet test DeviceBatteryMonitor.sln -c Release
dotnet build DeviceBatteryMonitor.sln -c Release
```
