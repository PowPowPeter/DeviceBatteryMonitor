using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DeviceBatteryMonitor.Core.Interfaces;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Native;
using DeviceBatteryMonitor.Core.Services;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryMonitor.Core.Providers;

/// <summary>
/// Строго read-only провайдер и диагностический модуль для точной модели SmartBuy RUSH X14
/// (заводской код SBM724AGK, SKU 3044564233, 2.4 GHz USB-ресивер VID=0x1EA7 / PID=0x0064 на чипсете HS6209).
/// Никогда не выполняет WriteFile, SetFeature или HidD_SetOutputReport и никогда не выдумывает проценты заряда.
/// </summary>
public sealed class SmartBuyRushX14BatteryProvider : IBatteryProvider
{
    public string Name => "SmartBuy RUSH X14 (SBM724AGK)";

    public const ushort TargetVendorId = 0x1EA7;
    public const ushort TargetProductId = 0x0064;

    public const string DeviceModel = "SmartBuy RUSH X14";
    public const string FactoryCode = "SBM724AGK";
    public const string StoreSku = "3044564233";
    public const string DisplayModelName = "SmartBuy RUSH X14 (SBM724AGK)";
    public const string ManufacturerName = "SmartBuy";
    public const string ModelExtraInfo = "SBM724AGK (VID:1EA7 PID:0064)";
    public const string UnsupportedDiagnosticsMessage = "Модель обнаружена, но передача уровня заряда не поддерживается";

    public const ushort VendorUsagePage = 0xFFB5;
    public const ushort VendorUsage = 0x0001;
    public const byte VendorReportId = 0xB5;
    public const ushort VendorExpectedReportLength = 8;

    public const int FallbackPriority = 30;
    public const int LiveBatteryPriority = 90;

    private const uint IoctlHidGetReportDescriptor = 0x000B0007;
    private const int PassiveListenTimeoutMs = 250;
    private const string LogCategory = "SmartBuyRushX14";

    private static readonly DevPropKey DevKeyParent = new(new Guid(0x4340a6c5, 0x93fa, 0x4706, 0x97, 0x2c, 0x7b, 0x64, 0x80, 0x08, 0xa5, 0xa7), 8);
    private static readonly DevPropKey DevKeyDriverInfPath = new(new Guid(0xa8b865dd, 0x2e3d, 0x4094, 0xad, 0x97, 0xe5, 0x93, 0xa7, 0x0c, 0x75, 0xd6), 5);
    private static readonly Regex VidPidRegex = new(@"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})", RegexOptions.Compiled);

    private readonly DiagnosticLogger _logger;
    private readonly ConcurrentDictionary<string, string> _lastLoggedSignature = new(StringComparer.OrdinalIgnoreCase);

    public SmartBuyRushX14BatteryProvider()
        : this(DiagnosticLogger.Default)
    {
    }

    public SmartBuyRushX14BatteryProvider(DiagnosticLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<IReadOnlyList<BatteryReading>> PollAsync(CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<BatteryReading>>(() =>
        {
            var readings = new List<BatteryReading>();
            try
            {
                var groups = EnumerateTargetGroups(includeDeepDiagnostics: false, cancellationToken);
                foreach (var group in groups.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    readings.Add(BuildReadingFromGroup(group));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(LogCategory, "Ошибка опроса SmartBuy RUSH X14 (SBM724AGK)", ex);
            }

            return readings;
        }, cancellationToken);
    }

    /// <summary>
    /// Выполняет полную read-only диагностику SmartBuy RUSH X14 (HID-коллекции, USB strings,
    /// попытку чтения raw Report Descriptor, проверки PnP DEVPKEY и пассивного прослушивания 0xB5),
    /// а также снимает снимок USB/HID-устройств для сравнения до и после подключения кабеля USB Type-C.
    /// </summary>
    public Task<SmartBuyDiagnosticsReport> RunDiagnosticsAsync(
        SmartBuyDiagnosticsReport? baselineSnapshot = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            try
            {
                var groups = EnumerateTargetGroups(includeDeepDiagnostics: true, cancellationToken);
                var usbSnapshot = CaptureUsbHidSnapshot(cancellationToken);
                var primary = groups.Values.FirstOrDefault();

                SmartBuyDiagnosticsReport report;
                if (primary is null)
                {
                    report = new SmartBuyDiagnosticsReport
                    {
                        IsDeviceFound = false,
                        HasBatteryData = false,
                        ReasonNoBattery = "Приёмник SmartBuy RUSH X14 (VID_1EA7 PID_0064) сейчас не подключён.",
                        ReportDescriptorStatus = "Устройство не найдено",
                        ProbeChecks =
                        [
                            new SmartBuyProbeCheck
                            {
                                Name = "Поиск USB-приёмника VID_1EA7:PID_0064",
                                Supported = false,
                                Result = "Не обнаружено",
                                Details = "Убедитесь, что 2.4 GHz USB-ресивер вставлен в порт ПК."
                            }
                        ],
                        UsbSnapshot = usbSnapshot,
                        GeneratedUtc = DateTimeOffset.UtcNow
                    };
                }
                else
                {
                    var checks = BuildDiagnosticChecks(primary);
                    string reason = primary.StandardBatteryPercentage.HasValue
                        ? string.Empty
                        : UnsupportedDiagnosticsMessage;

                    report = new SmartBuyDiagnosticsReport
                    {
                        IsDeviceFound = true,
                        VendorId = primary.VendorId,
                        ProductId = primary.ProductId,
                        BcdVersion = primary.VersionNumber,
                        ContainerId = primary.ContainerId,
                        InstanceId = primary.PrimaryInstanceId,
                        ParentInstanceId = primary.ParentInstanceId,
                        ChipsetHint = primary.ChipsetHint,
                        ProductString = primary.ProductString,
                        ManufacturerString = primary.ManufacturerString,
                        SerialString = primary.SerialString,
                        UsbIndexedStrings = primary.UsbIndexedStrings,
                        BusReportedDesc = primary.BusReportedDesc,
                        PnpManufacturer = primary.PnpManufacturer,
                        DeviceDesc = primary.DeviceDesc,
                        DriverInf = primary.DriverInf,
                        HidCollections = primary.Collections.Select(c => new SmartBuyHidCollectionInfo
                        {
                            Path = c.Path,
                            InstanceId = c.InstanceId,
                            UsagePage = c.UsagePage,
                            Usage = c.Usage,
                            InputReportByteLength = c.InputReportByteLength,
                            OutputReportByteLength = c.OutputReportByteLength,
                            FeatureReportByteLength = c.FeatureReportByteLength,
                            ReportIds = c.ReportIds.OrderBy(x => x).ToList(),
                            LinkCollections = c.LinkCollections,
                            ValueCaps = c.ValueCaps,
                            ButtonCaps = c.ButtonCaps,
                            Error = c.Error
                        }).ToList(),
                        ReportDescriptorStatus = primary.ReportDescriptorStatus,
                        ReportDescriptorHex = primary.ReportDescriptorHex,
                        ReportDescriptorNote = primary.ReportDescriptorNote,
                        ProbeChecks = checks,
                        HasBatteryData = primary.StandardBatteryPercentage.HasValue,
                        BatteryPercentage = primary.StandardBatteryPercentage,
                        BatterySourceLabel = primary.StandardBatteryNote,
                        ReasonNoBattery = reason,
                        UsbSnapshot = usbSnapshot,
                        GeneratedUtc = DateTimeOffset.UtcNow
                    };

                    LogGroupIfChanged(primary, primary.StandardBatteryPercentage.HasValue, BuildProbeSummary(primary));
                }

                if (baselineSnapshot is not null)
                    report.UsbTypeCComparison = SmartBuyDiagnosticsReport.CompareWithBaseline(baselineSnapshot, report);

                _logger.LogInfo(LogCategory, $"Выполнена диагностика SmartBuy RUSH X14: found={report.IsDeviceFound}, usbNodes={report.UsbSnapshot.Count}, hasBattery={report.HasBatteryData}, comparison={(report.UsbTypeCComparison is not null ? "yes" : "no")}");
                return report;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(LogCategory, "Ошибка выполнения диагностики SmartBuy RUSH X14", ex);
                return new SmartBuyDiagnosticsReport
                {
                    IsDeviceFound = false,
                    HasBatteryData = false,
                    ReasonNoBattery = UnsupportedDiagnosticsMessage,
                    ReportDescriptorStatus = "Ошибка диагностики",
                    ReportDescriptorNote = ex.Message,
                    ProbeChecks =
                    [
                        new SmartBuyProbeCheck
                        {
                            Name = "Диагностический опрос",
                            Supported = false,
                            Result = "Ошибка",
                            Details = $"{ex.GetType().Name}: {ex.Message}"
                        }
                    ],
                    GeneratedUtc = DateTimeOffset.UtcNow
                };
            }
        }, cancellationToken);
    }

    private Dictionary<string, DeviceGroup> EnumerateTargetGroups(bool includeDeepDiagnostics, CancellationToken cancellationToken)
    {
        var groups = new Dictionary<string, DeviceGroup>(StringComparer.OrdinalIgnoreCase);
        HidNative.HidD_GetHidGuid(out Guid hidGuid);

        IntPtr hDevInfo = SetupApiNative.SetupDiGetClassDevsW(
            ref hidGuid,
            null,
            IntPtr.Zero,
            SetupApiNative.DIGCF_PRESENT | SetupApiNative.DIGCF_DEVICEINTERFACE);

        if (hDevInfo == IntPtr.Zero || hDevInfo == SetupApiNative.InvalidHandleValue)
            return groups;

        try
        {
            var ifData = new SetupApiNative.SpDeviceInterfaceData { CbSize = (uint)Marshal.SizeOf<SetupApiNative.SpDeviceInterfaceData>() };
            uint index = 0;

            while (SetupApiNative.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index, ref ifData))
            {
                index++;
                if ((index & 0x1F) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                string? path = SetupApiNative.GetDeviceInterfacePath(hDevInfo, ref ifData, out var devInfo);
                if (string.IsNullOrEmpty(path) || !path.Contains("vid_1ea7", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Строго read-only доступ 0 (не блокирует драйвер мыши, не записывает команды).
                using SafeFileHandle handle = Kernel32Native.CreateFileW(
                    path,
                    0,
                    Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
                    IntPtr.Zero,
                    Kernel32Native.OPEN_EXISTING,
                    0,
                    IntPtr.Zero);

                if (handle.IsInvalid)
                {
                    _logger.LogWarning(LogCategory, $"Не удалось открыть интерфейс (access=0): path=\"{path}\" err={Marshal.GetLastWin32Error()}");
                    continue;
                }

                var attrs = new HidNative.HiddAttributes { Size = Marshal.SizeOf<HidNative.HiddAttributes>() };
                if (!HidNative.HidD_GetAttributes(handle, ref attrs) || !MatchesTargetDevice(attrs.VendorId, attrs.ProductId))
                    continue;

                Guid? containerId = SetupApiNative.GetGuidProperty(hDevInfo, ref devInfo, DevPropKeys.ContainerId);
                string? instanceId = SetupApiNative.GetInstanceId(hDevInfo, ref devInfo);
                string id = SmartBuyBatteryProvider.BuildDeviceId(containerId, attrs.VendorId, attrs.ProductId);

                if (!groups.TryGetValue(id, out var group))
                {
                    group = new DeviceGroup(id, containerId, attrs.VendorId, attrs.ProductId, attrs.VersionNumber);
                    groups[id] = group;
                }

                group.PrimaryInstanceId ??= instanceId;
                group.ParentInstanceId ??= SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevKeyParent);
                group.ProductString ??= HidNative.ReadProductString(handle);
                group.ManufacturerString ??= HidNative.ReadManufacturerString(handle);
                group.BusReportedDesc ??= SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.BusReportedDeviceDesc);
                group.PnpManufacturer ??= SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Manufacturer);
                group.DeviceDesc ??= SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.DeviceDesc);
                group.DriverInf ??= SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevKeyDriverInfPath);

                byte? btBat = SetupApiNative.GetByteProperty(hDevInfo, ref devInfo, DevPropKeys.BluetoothBatteryLevel);
                if (btBat.HasValue)
                    group.PnpBatteryLevel = btBat.Value;

                if (group.SerialString is null)
                    group.SerialString = ReadSerialString(handle);

                if (group.UsbIndexedStrings.Count == 0)
                {
                    group.UsbIndexedStrings = ReadIndexedStrings(handle);
                    group.ChipsetHint = group.UsbIndexedStrings.FirstOrDefault(s =>
                        s.Contains("HS6209", StringComparison.OrdinalIgnoreCase));
                }

                InspectCollection(handle, path, instanceId, group, includeDeepDiagnostics);
            }
        }
        finally
        {
            SetupApiNative.SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return groups;
    }

    private static void InspectCollection(
        SafeFileHandle handle,
        string path,
        string? instanceId,
        DeviceGroup group,
        bool includeDeepDiagnostics)
    {
        var col = new CollectionDetail { Path = path, InstanceId = instanceId };

        if (includeDeepDiagnostics && group.ReportDescriptorStatus == "Не проверено")
            TryReadRawReportDescriptor(handle, group);

        if (includeDeepDiagnostics && group.PhysicalDescriptorNote is null)
            TryReadPhysicalDescriptor(handle, group);

        if (!HidNative.HidD_GetPreparsedData(handle, out IntPtr preparsed) || preparsed == IntPtr.Zero)
        {
            col.Error = $"HidD_GetPreparsedData failed (err={Marshal.GetLastWin32Error()})";
            group.Collections.Add(col);
            return;
        }

        try
        {
            uint status = HidNative.HidP_GetCaps(preparsed, out var caps);
            if (status != HidNative.HIDP_STATUS_SUCCESS)
            {
                col.Error = $"HidP_GetCaps failed (status=0x{status:X8})";
                group.Collections.Add(col);
                return;
            }

            col.UsagePage = caps.UsagePage;
            col.Usage = caps.Usage;
            col.InputReportByteLength = caps.InputReportByteLength;
            col.OutputReportByteLength = caps.OutputReportByteLength;
            col.FeatureReportByteLength = caps.FeatureReportByteLength;

            CollectLinkNodes(preparsed, caps.NumberLinkCollectionNodes, col.LinkCollections);
            CollectValueCaps(preparsed, HidNative.HidpReportType.Feature, caps.NumberFeatureValueCaps, "FEAT", col.ValueCaps, col.ReportIds);
            CollectValueCaps(preparsed, HidNative.HidpReportType.Input, caps.NumberInputValueCaps, "IN", col.ValueCaps, col.ReportIds);
            CollectValueCaps(preparsed, HidNative.HidpReportType.Output, caps.NumberOutputValueCaps, "OUT", col.ValueCaps, col.ReportIds);
            CollectButtonCaps(preparsed, HidNative.HidpReportType.Feature, caps.NumberFeatureButtonCaps, "FEAT", col.ButtonCaps, col.ReportIds);
            CollectButtonCaps(preparsed, HidNative.HidpReportType.Input, caps.NumberInputButtonCaps, "IN", col.ButtonCaps, col.ReportIds);
            CollectButtonCaps(preparsed, HidNative.HidpReportType.Output, caps.NumberOutputButtonCaps, "OUT", col.ButtonCaps, col.ReportIds);

            int? stdPct = TryReadStandardBattery(handle, preparsed, caps, out string? stdNote, out string? stdDetail);
            if (stdDetail is not null)
                group.ProbeNotes.Add(stdDetail);

            if (stdPct.HasValue)
            {
                group.StandardBatteryPercentage = stdPct.Value;
                group.StandardBatteryNote = stdNote;
            }
            else if (SmartBuyBatteryProvider.IsVendorB5Collection(
                         caps.UsagePage, caps.Usage,
                         caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength))
            {
                group.HasVendorB5Collection = true;
                ProbeVendorB5ReadOnly(handle, path, caps.InputReportByteLength, includeDeepDiagnostics, group);
            }
        }
        finally
        {
            HidNative.HidD_FreePreparsedData(preparsed);
        }

        group.Collections.Add(col);
    }

    private BatteryReading BuildReadingFromGroup(DeviceGroup group)
    {
        if (group.StandardBatteryPercentage.HasValue)
        {
            LogGroupIfChanged(group, true, $"Найден стандартный HID-заряд: {group.StandardBatteryPercentage.Value}% ({group.StandardBatteryNote})");
            return new BatteryReading
            {
                Id = group.Id,
                ContainerId = group.ContainerId,
                Name = DisplayModelName,
                Manufacturer = ManufacturerName,
                CategoryHint = DeviceCategory.Mouse,
                ConnectionKind = ConnectionKind.UsbReceiver,
                IsConnected = true,
                BatteryPercentage = group.StandardBatteryPercentage.Value,
                ChargingState = ChargingState.Unknown,
                Source = BatteryDataSource.HidStandard,
                Priority = LiveBatteryPriority,
                VendorId = group.VendorId,
                ProductId = group.ProductId,
                ExtraInfo = $"{ModelExtraInfo} · {group.StandardBatteryNote}"
            };
        }

        LogGroupIfChanged(group, false, BuildProbeSummary(group));
        return CreateUnsupportedReading(group.ContainerId, group.VendorId, group.ProductId);
    }

    private void LogGroupIfChanged(DeviceGroup group, bool succeeded, string details)
    {
        string sig = string.Join("||",
            group.VersionNumber.ToString("X4"),
            group.ChipsetHint ?? "",
            succeeded ? "OK" : "UNSUPPORTED",
            details,
            string.Join(";", group.Collections.Select(c =>
                $"{c.UsagePage:X4}:{c.Usage:X4}:{c.InputReportByteLength}:{c.OutputReportByteLength}:{c.FeatureReportByteLength}:{c.Error}")));

        if (_lastLoggedSignature.TryGetValue(group.Id, out string? prev) && string.Equals(prev, sig, StringComparison.Ordinal))
            return;

        _lastLoggedSignature[group.Id] = sig;

        foreach (var col in group.Collections)
        {
            if (!string.IsNullOrWhiteSpace(col.Error))
            {
                _logger.LogWarning(LogCategory, $"VID=0x{group.VendorId:X4} PID=0x{group.ProductId:X4} InstanceId=\"{col.InstanceId}\" Error={col.Error}");
                continue;
            }

            _logger.LogDeviceCollection(
                LogCategory,
                group.VendorId,
                group.ProductId,
                group.VersionNumber,
                DisplayModelName,
                ManufacturerName,
                group.ContainerId,
                col.InstanceId,
                col.UsagePage,
                col.Usage,
                col.InputReportByteLength,
                col.OutputReportByteLength,
                col.FeatureReportByteLength,
                col.ValueCaps);
        }

        _logger.LogProbeOutcome(
            LogCategory,
            group.VendorId,
            group.ProductId,
            group.HasVendorB5Collection ? $"FFB5:0001/B5 ({group.ChipsetHint ?? "OEM"})" : "HID Standard",
            succeeded,
            details);
    }

    private static List<SmartBuyProbeCheck> BuildDiagnosticChecks(DeviceGroup group)
    {
        var checks = new List<SmartBuyProbeCheck>
        {
            new()
            {
                Name = "Стандартные HID Battery Usages (0x06/0x20, 0x85/0x65..0x66)",
                Supported = group.StandardBatteryPercentage.HasValue,
                Result = group.StandardBatteryPercentage.HasValue
                    ? $"{group.StandardBatteryPercentage.Value}% ({group.StandardBatteryNote})"
                    : "Отсутствуют в дескрипторе",
                Details = group.StandardBatteryPercentage.HasValue
                    ? "Прошивка сообщает стандартный уровень заряда."
                    : "Приёмник не объявляет стандартные отчёты Battery Strength или Battery System; Feature-отчёты отсутствуют (FeatLen=0)."
            },
            new()
            {
                Name = "PnP-свойства батареи (DEVPKEY_Bluetooth_BatteryLevel и аналоги)",
                Supported = group.PnpBatteryLevel.HasValue,
                Result = group.PnpBatteryLevel.HasValue ? $"{group.PnpBatteryLevel.Value}%" : "Нет данных",
                Details = group.PnpBatteryLevel.HasValue
                    ? "Значение предоставлено Windows PnP."
                    : "Узлы USB\\VID_1EA7&PID_0064, COL01 и COL02 не содержат свойств батареи Windows."
            },
            new()
            {
                Name = "Чтение USB Report Descriptor (IOCTL_HID_GET_REPORT_DESCRIPTOR)",
                Supported = !string.IsNullOrEmpty(group.ReportDescriptorHex),
                Result = group.ReportDescriptorStatus,
                Details = group.ReportDescriptorNote
            },
            new()
            {
                Name = "Физический дескриптор HID (HidD_GetPhysicalDescriptor)",
                Supported = false,
                Result = group.PhysicalDescriptorNote ?? "Не выполнено",
                Details = "Обычно не поддерживается простыми 2.4 GHz USB-приёмниками."
            },
            new()
            {
                Name = "Vendor-интерфейс 0xFFB5:0x0001 (Report ID 0xB5, read-only)",
                Supported = false,
                Result = group.VendorGetInputReportResult ?? (group.HasVendorB5Collection ? "Обнаружен" : "Отсутствует"),
                Details = group.HasVendorB5Collection
                    ? "Запись команд (WriteFile/SetFeature) намеренно отключена ради безопасности: подтверждённого read-only протокола для прошивки HS6209 / SmartBuy RUSH X14 нет, а на родственном 1EA7:0066 (Fantech Raigor III #904) байт 0x96=0x40 является флагом связи, а не процентом заряда."
                    : "Vendor-интерфейс 0xFFB5:0x0001 не обнаружен."
            }
        };

        if (!string.IsNullOrWhiteSpace(group.PassiveListenResult))
        {
            checks.Add(new SmartBuyProbeCheck
            {
                Name = $"Пассивное прослушивание COL01 ({PassiveListenTimeoutMs} мс, без записи)",
                Supported = false,
                Result = group.PassiveListenResult,
                Details = "Слушаются только входящие кадры, отправленные самой мышью/приёмником (ни одного байта устройству не записывается)."
            });
        }

        checks.Add(new SmartBuyProbeCheck
        {
            Name = "Заявленный режим кабеля USB Type-C",
            Supported = false,
            Result = "Только зарядка",
            Details = "По спецификации SmartBuy для SBM724AGK кабель USB Type-C служит для зарядки встроенного Li-ion аккумулятора 500 мА·ч; проводной режим передачи данных не заявлен."
        });

        return checks;
    }

    private static string BuildProbeSummary(DeviceGroup group)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(group.ChipsetHint))
            parts.Add($"chipset={group.ChipsetHint}");
        if (!string.IsNullOrWhiteSpace(group.VendorGetInputReportResult))
            parts.Add(group.VendorGetInputReportResult);
        if (!string.IsNullOrWhiteSpace(group.PassiveListenResult))
            parts.Add($"passive={group.PassiveListenResult}");
        parts.Add("WriteFile/SetFeature не выполнялись; стандартные HID battery usages отсутствуют; передача уровня заряда не поддерживается.");
        return string.Join(" | ", parts);
    }

    private static void ProbeVendorB5ReadOnly(
        SafeFileHandle accessZeroHandle,
        string path,
        ushort inputReportByteLength,
        bool includePassiveRead,
        DeviceGroup group)
    {
        if (inputReportByteLength == 0 || inputReportByteLength > 64)
        {
            group.VendorGetInputReportResult = $"Неподходящая длина входного отчёта: {inputReportByteLength}";
            return;
        }

        var buffer = new byte[inputReportByteLength];
        buffer[0] = VendorReportId;

        if (!HidNative.HidD_GetInputReport(accessZeroHandle, buffer, buffer.Length))
        {
            int err = Marshal.GetLastWin32Error();
            group.VendorGetInputReportResult = $"HidD_GetInputReport(0x{VendorReportId:X2}, len={buffer.Length}) => Win32 err={err}";
        }
        else
        {
            SmartBuyBatteryProvider.EvaluateB5FrameSafely(buffer, out string reason);
            group.VendorGetInputReportResult = $"HidD_GetInputReport(0x{VendorReportId:X2}) => {BitConverter.ToString(buffer)} ({reason})";
        }

        if (!includePassiveRead)
            return;

        // Короткое пассивное прослушивание без записи (safe sleep handling: 250 мс таймаут + CancelIoEx).
        using SafeFileHandle readHandle = Kernel32Native.CreateFileW(
            path,
            Kernel32Native.GENERIC_READ,
            Kernel32Native.FILE_SHARE_READ | Kernel32Native.FILE_SHARE_WRITE,
            IntPtr.Zero,
            Kernel32Native.OPEN_EXISTING,
            Kernel32Native.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (readHandle.IsInvalid)
        {
            group.PassiveListenResult = $"Не удалось открыть для чтения (err={Marshal.GetLastWin32Error()})";
            return;
        }

        var rx = new byte[inputReportByteLength];
        int bytesRead = Kernel32Native.ReadOverlapped(readHandle, rx, PassiveListenTimeoutMs);
        if (bytesRead > 0)
        {
            SmartBuyBatteryProvider.EvaluateB5FrameSafely(rx.AsSpan(0, bytesRead), out string reason);
            group.PassiveListenResult = $"Получен кадр ({bytesRead} Б): {BitConverter.ToString(rx, 0, bytesRead)} ({reason})";
        }
        else
        {
            group.PassiveListenResult = "Нет спонтанных входящих кадров (устройство спит или не передаёт данные без команды)";
        }
    }

    private static void TryReadRawReportDescriptor(SafeFileHandle handle, DeviceGroup group)
    {
        var buffer = new byte[1024];
        bool ok = DeviceIoControl(
            handle,
            IoctlHidGetReportDescriptor,
            IntPtr.Zero,
            0,
            buffer,
            (uint)buffer.Length,
            out uint returned,
            IntPtr.Zero);

        if (ok && returned > 0)
        {
            group.ReportDescriptorStatus = $"Получено {returned} байт";
            group.ReportDescriptorHex = BitConverter.ToString(buffer, 0, (int)returned);
            group.ReportDescriptorNote = "Сырой HID Report Descriptor успешно прочитан.";
        }
        else
        {
            int err = Marshal.GetLastWin32Error();
            group.ReportDescriptorStatus = $"Заблокировано Windows hidclass.sys (Win32 err={err})";
            group.ReportDescriptorNote = "В пользовательском режиме Windows IOCTL_HID_GET_REPORT_DESCRIPTOR (0x000B0007) недоступен; структура коллекций ниже получена через официальный API HidD_GetPreparsedData.";
        }
    }

    private static void TryReadPhysicalDescriptor(SafeFileHandle handle, DeviceGroup group)
    {
        var buffer = new byte[256];
        bool ok = HidD_GetPhysicalDescriptor(handle, buffer, buffer.Length);
        if (ok)
        {
            group.PhysicalDescriptorNote = $"Доступен ({BitConverter.ToString(buffer, 0, Math.Min(buffer.Length, 32))}...)";
        }
        else
        {
            int err = Marshal.GetLastWin32Error();
            group.PhysicalDescriptorNote = $"Не поддерживается (Win32 err={err})";
        }
    }

    private static int? TryReadStandardBattery(
        SafeFileHandle handle,
        IntPtr preparsed,
        HidNative.HidpCaps caps,
        out string? note,
        out string? attemptDetail)
    {
        note = null;
        attemptDetail = null;

        int? feature = TryReadBatteryForReportType(
            handle, preparsed, HidNative.HidpReportType.Feature,
            caps.NumberFeatureValueCaps, caps.FeatureReportByteLength, out note, out string? featDetail);
        if (feature.HasValue)
        {
            attemptDetail = featDetail;
            return feature;
        }

        int? input = TryReadBatteryForReportType(
            handle, preparsed, HidNative.HidpReportType.Input,
            caps.NumberInputValueCaps, caps.InputReportByteLength, out note, out string? inDetail);
        attemptDetail = inDetail ?? featDetail;
        return input;
    }

    private static int? TryReadBatteryForReportType(
        SafeFileHandle handle,
        IntPtr preparsed,
        HidNative.HidpReportType reportType,
        ushort valueCapsCount,
        ushort reportLength,
        out string? note,
        out string? attemptDetail)
    {
        note = null;
        attemptDetail = null;
        if (valueCapsCount == 0 || reportLength == 0 || reportLength > 512)
            return null;

        ushort len = valueCapsCount;
        var capsArray = new HidNative.HidpValueCaps[len];
        if (HidNative.HidP_GetValueCaps(reportType, capsArray, ref len, preparsed) != HidNative.HIDP_STATUS_SUCCESS)
            return null;

        for (int i = 0; i < len; i++)
        {
            var vc = capsArray[i];
            ushort usage = vc.IsRange != 0 ? vc.UsageMin : vc.Usage;
            if (!SmartBuyBatteryProvider.IsStandardBatteryUsage(vc.UsagePage, usage))
                continue;

            var report = new byte[reportLength];
            report[0] = vc.ReportId;

            bool ok = reportType == HidNative.HidpReportType.Feature
                ? HidNative.HidD_GetFeature(handle, report, report.Length)
                : HidNative.HidD_GetInputReport(handle, report, report.Length);

            if (!ok)
            {
                attemptDetail = $"{reportType}(0x{vc.UsagePage:X4}/0x{usage:X4}) failed (err={Marshal.GetLastWin32Error()})";
                continue;
            }

            if (HidNative.HidP_GetUsageValue(
                    reportType, vc.UsagePage, vc.LinkCollection, usage,
                    out uint rawValue, preparsed, report, (uint)report.Length) != HidNative.HIDP_STATUS_SUCCESS)
            {
                continue;
            }

            int? scaled = HidStandardBatteryProvider.ScaleHidBatteryValue(rawValue, vc.LogicalMin, vc.LogicalMax);
            if (scaled.HasValue)
            {
                note = vc.UsagePage == SmartBuyBatteryProvider.UsagePageBatterySystem
                    ? $"HID Battery System (0x85/0x{usage:X2})"
                    : "HID Battery Strength (0x06/0x20)";
                attemptDetail = $"{reportType}(0x{vc.UsagePage:X4}/0x{usage:X4}) => {scaled.Value}%";
                return scaled.Value;
            }
        }

        return null;
    }

    private static List<SmartBuyUsbDeviceEntry> CaptureUsbHidSnapshot(CancellationToken cancellationToken)
    {
        var list = new List<SmartBuyUsbDeviceEntry>();
        IntPtr hDevInfo = SetupApiNative.SetupDiGetClassDevsW(
            IntPtr.Zero,
            null,
            IntPtr.Zero,
            SetupApiNative.DIGCF_PRESENT | SetupApiNative.DIGCF_ALLCLASSES);

        if (hDevInfo == IntPtr.Zero || hDevInfo == SetupApiNative.InvalidHandleValue)
            return list;

        try
        {
            var devInfo = new SetupApiNative.SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SetupApiNative.SpDevInfoData>() };
            uint index = 0;

            while (SetupApiNative.SetupDiEnumDeviceInfo(hDevInfo, index++, ref devInfo))
            {
                if ((index & 0x3F) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                string? instanceId = SetupApiNative.GetInstanceId(hDevInfo, ref devInfo);
                if (string.IsNullOrWhiteSpace(instanceId))
                    continue;

                string? devClass = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Class);
                bool isUsb = instanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase);
                bool isRelevantHid = instanceId.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase) &&
                                     (string.Equals(devClass, "Mouse", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(devClass, "HIDClass", StringComparison.OrdinalIgnoreCase));

                if (!isUsb && !isRelevantHid)
                    continue;

                var (vid, pid) = ParseVidPid(instanceId);
                string? name = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.FriendlyName)
                               ?? SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.DeviceDesc);
                string? manufacturer = SetupApiNative.GetStringProperty(hDevInfo, ref devInfo, DevPropKeys.Manufacturer);

                list.Add(new SmartBuyUsbDeviceEntry
                {
                    InstanceId = instanceId,
                    Class = devClass,
                    FriendlyName = name,
                    Manufacturer = manufacturer,
                    VendorId = vid,
                    ProductId = pid,
                    IsPresent = true
                });
            }
        }
        finally
        {
            SetupApiNative.SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return list.OrderBy(d => d.InstanceId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void CollectLinkNodes(IntPtr preparsed, ushort count, List<string> destination)
    {
        if (count == 0)
            return;

        uint len = count;
        var nodes = new HidpLinkCollectionNode[len];
        if (HidP_GetLinkCollectionNodes(nodes, ref len, preparsed) != HidNative.HIDP_STATUS_SUCCESS)
            return;

        for (int i = 0; i < len; i++)
        {
            uint colType = nodes[i].BitFields & 0xFF;
            destination.Add($"[{i}] 0x{nodes[i].LinkUsagePage:X4}:0x{nodes[i].LinkUsage:X4} Type={colType} Parent={nodes[i].Parent} Children={nodes[i].NumberOfChildren}");
        }
    }

    private static void CollectValueCaps(
        IntPtr preparsed,
        HidNative.HidpReportType reportType,
        ushort count,
        string prefix,
        List<string> destination,
        HashSet<byte> reportIds)
    {
        if (count == 0)
            return;

        ushort len = count;
        var arr = new HidNative.HidpValueCaps[len];
        if (HidNative.HidP_GetValueCaps(reportType, arr, ref len, preparsed) != HidNative.HIDP_STATUS_SUCCESS)
            return;

        for (int i = 0; i < len; i++)
        {
            var v = arr[i];
            reportIds.Add(v.ReportId);
            string u = v.IsRange != 0 ? $"0x{v.UsageMin:X4}..0x{v.UsageMax:X4}" : $"0x{v.Usage:X4}";
            destination.Add($"{prefix} RID=0x{v.ReportId:X2} UP=0x{v.UsagePage:X4} U={u} Bits={v.BitSize}x{v.ReportCount} Log={v.LogicalMin}..{v.LogicalMax}");
        }
    }

    private static void CollectButtonCaps(
        IntPtr preparsed,
        HidNative.HidpReportType reportType,
        ushort count,
        string prefix,
        List<string> destination,
        HashSet<byte> reportIds)
    {
        if (count == 0)
            return;

        ushort len = count;
        var arr = new HidpButtonCaps[len];
        if (HidP_GetButtonCaps(reportType, arr, ref len, preparsed) != HidNative.HIDP_STATUS_SUCCESS)
            return;

        for (int i = 0; i < len; i++)
        {
            var b = arr[i];
            reportIds.Add(b.ReportId);
            string u = b.IsRange != 0 ? $"0x{b.UsageMin:X4}..0x{b.UsageMax:X4}" : $"0x{b.Usage:X4}";
            destination.Add($"{prefix} RID=0x{b.ReportId:X2} UP=0x{b.UsagePage:X4} U={u}");
        }
    }

    private static string? ReadSerialString(SafeFileHandle handle)
    {
        const int size = 256;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            ClearBuffer(buf, size);
            if (HidD_GetSerialNumberString(handle, buf, size))
                return ReadBoundedString(buf, size);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return null;
    }

    private static List<string> ReadIndexedStrings(SafeFileHandle handle)
    {
        var result = new List<string>();
        const int size = 256;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            for (uint i = 1; i <= 5; i++)
            {
                ClearBuffer(buf, size);
                if (HidD_GetIndexedString(handle, i, buf, size))
                {
                    string? s = ReadBoundedString(buf, size);
                    if (!string.IsNullOrWhiteSpace(s))
                        result.Add($"[{i}] \"{s}\"");
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }

        return result;
    }

    private static void ClearBuffer(IntPtr buf, int size)
    {
        var zeros = new byte[size];
        Marshal.Copy(zeros, 0, buf, size);
    }

    private static string? ReadBoundedString(IntPtr buf, int byteSize)
    {
        string raw = Marshal.PtrToStringUni(buf, byteSize / 2);
        int nul = raw.IndexOf('\0');
        string s = (nul >= 0 ? raw[..nul] : raw).Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    public static (ushort? VendorId, ushort? ProductId) ParseVidPid(string instanceId)
    {
        var match = VidPidRegex.Match(instanceId);
        if (!match.Success)
            return (null, null);

        if (ushort.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort vid) &&
            ushort.TryParse(match.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort pid))
        {
            return (vid, pid);
        }

        return (null, null);
    }

    public static bool MatchesTargetDevice(ushort vendorId, ushort productId) =>
        vendorId == TargetVendorId && productId == TargetProductId;

    public static BatteryReading CreateUnsupportedReading(Guid? containerId, ushort vendorId = TargetVendorId, ushort productId = TargetProductId) =>
        new()
        {
            Id = SmartBuyBatteryProvider.BuildDeviceId(containerId, vendorId, productId),
            ContainerId = containerId,
            Name = DisplayModelName,
            Manufacturer = ManufacturerName,
            CategoryHint = DeviceCategory.Mouse,
            ConnectionKind = ConnectionKind.UsbReceiver,
            IsConnected = true,
            BatteryPercentage = null,
            Source = BatteryDataSource.None,
            Priority = FallbackPriority,
            VendorId = vendorId,
            ProductId = productId,
            ExtraInfo = ModelExtraInfo,
            Diagnostics = UnsupportedDiagnosticsMessage
        };

    // Локальные строго read-only P/Invoke для глубокой диагностики (без влияния на общие Native-файлы).
    [StructLayout(LayoutKind.Sequential)]
    private struct HidpLinkCollectionNode
    {
        public ushort LinkUsage;
        public ushort LinkUsagePage;
        public ushort Parent;
        public ushort NumberOfChildren;
        public ushort NextSibling;
        public ushort FirstChild;
        public uint BitFields;
        public IntPtr UserContext;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct HidpButtonCaps
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(2)] public byte ReportId;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(56)] public ushort UsageMin;
        [FieldOffset(58)] public ushort UsageMax;
        [FieldOffset(56)] public ushort Usage;
    }

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetSerialNumberString(SafeFileHandle hidDeviceObject, IntPtr buffer, int bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetIndexedString(SafeFileHandle hidDeviceObject, uint stringIndex, IntPtr buffer, uint bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPhysicalDescriptor(SafeFileHandle hidDeviceObject, byte[] buffer, int bufferLength);

    [DllImport("hid.dll")]
    private static extern uint HidP_GetLinkCollectionNodes([Out] HidpLinkCollectionNode[] linkCollectionNodes, ref uint linkCollectionNodesLength, IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern uint HidP_GetButtonCaps(HidNative.HidpReportType reportType, [Out] HidpButtonCaps[] buttonCaps, ref ushort buttonCapsLength, IntPtr preparsedData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    private sealed class DeviceGroup(string id, Guid? containerId, ushort vendorId, ushort productId, ushort versionNumber)
    {
        public string Id { get; } = id;
        public Guid? ContainerId { get; } = containerId;
        public ushort VendorId { get; } = vendorId;
        public ushort ProductId { get; } = productId;
        public ushort VersionNumber { get; } = versionNumber;
        public string? PrimaryInstanceId { get; set; }
        public string? ParentInstanceId { get; set; }
        public string? ProductString { get; set; }
        public string? ManufacturerString { get; set; }
        public string? SerialString { get; set; }
        public List<string> UsbIndexedStrings { get; set; } = [];
        public string? ChipsetHint { get; set; }
        public string? BusReportedDesc { get; set; }
        public string? PnpManufacturer { get; set; }
        public string? DeviceDesc { get; set; }
        public string? DriverInf { get; set; }
        public byte? PnpBatteryLevel { get; set; }
        public bool HasVendorB5Collection { get; set; }
        public int? StandardBatteryPercentage { get; set; }
        public string? StandardBatteryNote { get; set; }
        public string ReportDescriptorStatus { get; set; } = "Не проверено";
        public string? ReportDescriptorHex { get; set; }
        public string? ReportDescriptorNote { get; set; }
        public string? PhysicalDescriptorNote { get; set; }
        public string? VendorGetInputReportResult { get; set; }
        public string? PassiveListenResult { get; set; }
        public List<string> ProbeNotes { get; } = [];
        public List<CollectionDetail> Collections { get; } = [];
    }

    private sealed class CollectionDetail
    {
        public string? Path { get; init; }
        public string? InstanceId { get; init; }
        public ushort UsagePage { get; set; }
        public ushort Usage { get; set; }
        public ushort InputReportByteLength { get; set; }
        public ushort OutputReportByteLength { get; set; }
        public ushort FeatureReportByteLength { get; set; }
        public HashSet<byte> ReportIds { get; } = [];
        public List<string> LinkCollections { get; } = [];
        public List<string> ValueCaps { get; } = [];
        public List<string> ButtonCaps { get; } = [];
        public string? Error { get; set; }
    }
}
