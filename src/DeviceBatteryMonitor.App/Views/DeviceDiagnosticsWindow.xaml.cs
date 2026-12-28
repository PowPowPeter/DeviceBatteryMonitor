using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.App.ViewModels;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;
using Microsoft.Win32;

namespace DeviceBatteryMonitor.App.Views;

public partial class DeviceDiagnosticsWindow : Window
{
    private readonly ThemeService _theme;
    private readonly Func<DeviceCardViewModel?> _getLatestCard;
    private readonly int _globalWarn;
    private readonly int _globalLow;
    private readonly int _globalCrit;
    private DeviceCardViewModel _card;
    private string _latestTextReport = string.Empty;
    private string _latestJsonReport = string.Empty;

    public DeviceDiagnosticsWindow(
        ThemeService theme,
        DeviceCardViewModel card,
        Func<DeviceCardViewModel?> getLatestCard,
        int globalWarn,
        int globalLow,
        int globalCrit)
    {
        InitializeComponent();
        _theme = theme;
        _card = card;
        _getLatestCard = getLatestCard;
        _globalWarn = globalWarn;
        _globalLow = globalLow;
        _globalCrit = globalCrit;

        SourceInitialized += (_, _) => DwmInterop.ApplyWindowChrome(this, _theme.IsDarkActive);
        StateChanged += (_, _) => UpdateMaxButtonGlyph();
        Loaded += async (_, _) =>
        {
            UpdateMaxButtonGlyph();
            await RunDiagnosticsAsync();
        };
    }

    private async Task RunDiagnosticsAsync()
    {
        var fresh = _getLatestCard();
        if (fresh is not null) _card = fresh;

        StatusTextBlock.Text = "Проверка (read-only)...";
        var model = _card.Model;

        TitleBarText.Text = $"Диагностика — {_card.DisplayName}";
        DeviceNameText.Text = _card.DisplayName;
        DeviceSubText.Text = $"{_card.CategoryText} · {_card.ConnectionKindText} · {_card.ConnectionStatusText}";
        ArtPreview.Category = _card.Category;
        ArtPreview.GlowBrush = _card.IconAccentBrush;
        ArtTile.Background = _card.SoftIconBackground;

        var identityRows = new List<DiagRow>
        {
            new("Отображаемое имя", _card.DisplayName),
            new("Исходное имя в Windows", ValueOrDash(model.OriginalName)),
            new("Производитель", ValueOrDash(model.Manufacturer)),
            new("Категория", _card.CategoryText),
            new("Тип подключения", _card.ConnectionKindText),
            new("Статус подключения", model.IsConnected ? "Подключено" : "Отключено"),
            new("Идентификатор (Device ID)", model.Id),
            new("Bluetooth MAC", ValueOrDash(model.BluetoothAddress)),
            new("USB VID / PID", model.VendorId.HasValue && model.ProductId.HasValue ? $"0x{model.VendorId.Value:X4} / 0x{model.ProductId.Value:X4}" : "—"),
            new("Последнее появление", model.LastSeenUtc.HasValue ? model.LastSeenUtc.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") : "—"),
            new("Обновление заряда", model.LastBatteryUpdateUtc.HasValue ? model.LastBatteryUpdateUtc.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") : "—")
        };
        IdentityList.ItemsSource = identityRows;

        var batteryRows = new List<DiagRow>
        {
            new("Текущий заряд", _card.PrimaryBatteryText),
            new("Кэшированный заряд", model.LastKnownPercentage.HasValue ? $"{model.LastKnownPercentage.Value}% ({(model.IsBatteryFromCache ? "кэш" : "последний")})" : "—"),
            new("Состояние питания", _card.BatterySubtitle),
            new("Источник данных", _card.SourceText),
            new("Пороги (Warn / Low / Crit)", $"{model.EffectiveWarningThreshold(_globalWarn)}% / {model.EffectiveLowThreshold(_globalLow)}% / {model.EffectiveCriticalThreshold(_globalCrit)}%"),
            new("Прогноз автономности", _card.HasRuntimeEstimate ? _card.RuntimeBadgeText : "—"),
            new("Скорость разряда", model.DrainRatePercentPerHour.HasValue ? $"{model.DrainRatePercentPerHour.Value:0.0} %/ч" : "—"),
            new("Диагностическое примечание", ValueOrDash(_card.DiagnosticsText))
        };
        BatteryList.ItemsSource = batteryRows;

        var hidInterfaces = await Task.Run(() =>
            HidDiagnosticsHelper.ProbeByVidPid(model.VendorId, model.ProductId)
                .Select(h => new HidRow(h.Path, h.Metrics))
                .ToList());
        var matchingLogs = await Task.Run(() => FindMatchingLogLines(model));

        if (model.VendorId.HasValue && model.ProductId.HasValue)
        {
            InterfacesTitle.Text = $"3. Найденные HID-интерфейсы ({hidInterfaces.Count})";
            InterfacesNote.Text = hidInterfaces.Count > 0
                ? "Выполнено безопасное перечисление HID-коллекций без записи и управляющих команд."
                : "Совпадающие активные HID-коллекции для указанного VID/PID не найдены (возможно, устройство отключено или использует Bluetooth).";
            InterfacesList.ItemsSource = hidInterfaces;
        }
        else
        {
            InterfacesTitle.Text = "3. Интерфейсы и протоколы";
            InterfacesNote.Text = model.ConnectionKind is ConnectionKind.Bluetooth or ConnectionKind.BluetoothLe
                ? "Устройство работает по Bluetooth / BLE. Телеметрия заряда считывается через Windows PnP (DEVPKEY_Bluetooth_BatteryLevel) и/или GATT Battery Service (0x180F / 0x2A19) без команд управления."
                : "Для данного устройства не указаны USB VID/PID — доступен опрос через стандартные системные провайдеры Windows.";
            InterfacesList.ItemsSource = new[]
            {
                new HidRow("Провайдер / канал", $"Source={model.Source}  |  Connection={model.ConnectionKind}  |  Connected={model.IsConnected}")
            };
        }

        LogsTitle.Text = $"4. Записи журнала по устройству ({matchingLogs.Count})";
        LogsTextBox.Text = matchingLogs.Count > 0
            ? string.Join(Environment.NewLine + Environment.NewLine, matchingLogs)
            : "В diagnostics.log пока нет записей, относящихся к этому устройству.";

        BuildExportPayloads(identityRows, batteryRows, hidInterfaces, matchingLogs);
        StatusTextBlock.Text = $"Готово ({DateTime.Now:HH:mm:ss})";
    }

    private static List<string> FindMatchingLogLines(DeviceInfo model)
    {
        var all = DiagnosticLogger.Default.ReadRecentLines(200);
        var needles = new List<string>();
        if (!string.IsNullOrWhiteSpace(model.OriginalName) && model.OriginalName.Length >= 4) needles.Add(model.OriginalName);
        if (!string.IsNullOrWhiteSpace(model.BluetoothAddress)) needles.Add(model.BluetoothAddress.Replace(":", ""));
        if (model.VendorId.HasValue && model.ProductId.HasValue)
        {
            needles.Add($"VID=0x{model.VendorId.Value:X4} PID=0x{model.ProductId.Value:X4}");
            needles.Add($"VID_{model.VendorId.Value:X4}&PID_{model.ProductId.Value:X4}");
        }

        if (needles.Count == 0) return [];
        return all.Where(line => needles.Any(n => line.Contains(n, StringComparison.OrdinalIgnoreCase))).Take(25).ToList();
    }

    private void BuildExportPayloads(List<DiagRow> idRows, List<DiagRow> batRows, List<HidRow> hidRows, List<string> logs)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Device Battery Monitor — Диагностика: {_card.DisplayName}");
        sb.AppendLine($"Дата: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('=', 60));
        sb.AppendLine("[1] Идентификаторы");
        foreach (var r in idRows) sb.AppendLine($"  {r.Label}: {r.Value}");
        sb.AppendLine("[2] Батарея и источник");
        foreach (var r in batRows) sb.AppendLine($"  {r.Label}: {r.Value}");
        sb.AppendLine("[3] Интерфейсы");
        foreach (var h in hidRows) sb.AppendLine($"  {h.Header} => {h.Metrics}");
        sb.AppendLine("[4] Журнал");
        foreach (var l in logs) sb.AppendLine($"  {l}");
        _latestTextReport = sb.ToString();

        _latestJsonReport = JsonSerializer.Serialize(new
        {
            generatedAt = DateTimeOffset.UtcNow,
            device = _card.DisplayName,
            identity = idRows.ToDictionary(r => r.Label, r => r.Value),
            battery = batRows.ToDictionary(r => r.Label, r => r.Value),
            hidInterfaces = hidRows,
            matchingLogs = logs
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RunDiagnosticsAsync();

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try { if (!string.IsNullOrEmpty(_latestTextReport)) Clipboard.SetText(_latestTextReport); } catch { }
    }

    private void OnExportTxtClick(object sender, RoutedEventArgs e)
    {
        var safe = SanitizeFileName(_card.DisplayName);
        var dlg = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", DefaultExt = ".txt", FileName = $"Diagnostics_{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.txt" };
        if (dlg.ShowDialog(this) == true)
            File.WriteAllText(dlg.FileName, _latestTextReport, new UTF8Encoding(false));
    }

    private void OnExportJsonClick(object sender, RoutedEventArgs e)
    {
        var safe = SanitizeFileName(_card.DisplayName);
        var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", DefaultExt = ".json", FileName = $"Diagnostics_{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.json" };
        if (dlg.ShowDialog(this) == true)
            File.WriteAllText(dlg.FileName, _latestJsonReport, new UTF8Encoding(false));
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
    private void UpdateMaxButtonGlyph() => MaxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";

    private static string ValueOrDash(string? v) => string.IsNullOrWhiteSpace(v) ? "—" : v;
    private static string SanitizeFileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private sealed record DiagRow(string Label, string Value);
    private sealed record HidRow(string Header, string Metrics);
}
