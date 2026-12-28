using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.Core.Models;
using Microsoft.Win32;

namespace DeviceBatteryMonitor.App.Views;

public partial class SmartBuyDiagnosticsWindow : Window
{
    private readonly ThemeService _theme;
    private readonly Func<SmartBuyDiagnosticsReport?, CancellationToken, Task<SmartBuyDiagnosticsReport>> _runDiagnostics;
    private readonly CancellationTokenSource _cts = new();

    private SmartBuyDiagnosticsReport? _baselineSnapshot;
    private SmartBuyDiagnosticsReport? _currentReport;
    private bool _isBusy;

    public SmartBuyDiagnosticsWindow(
        ThemeService theme,
        Func<SmartBuyDiagnosticsReport?, CancellationToken, Task<SmartBuyDiagnosticsReport>> runDiagnostics)
    {
        InitializeComponent();
        _theme = theme;
        _runDiagnostics = runDiagnostics;

        SourceInitialized += (_, _) => DwmInterop.ApplyWindowChrome(this, _theme.IsDarkActive);
        StateChanged += (_, _) => UpdateMaxButtonGlyph();
        Loaded += async (_, _) =>
        {
            UpdateMaxButtonGlyph();
            await ExecuteDiagnosticsAsync(compareWithBaseline: false, saveAsBaselineIfMissing: true);
        };
        Closed += (_, _) =>
        {
            _cts.Cancel();
            _cts.Dispose();
        };
    }

    private async Task ExecuteDiagnosticsAsync(bool compareWithBaseline, bool saveAsBaselineIfMissing)
    {
        if (_isBusy)
            return;

        SetBusy(true, compareWithBaseline ? "Сравнение с базовым снимком..." : "Выполняется read-only проверка...");
        try
        {
            var baselineArg = compareWithBaseline ? _baselineSnapshot : null;
            var report = await _runDiagnostics(baselineArg, _cts.Token);
            if (_cts.IsCancellationRequested)
                return;

            _currentReport = report;
            if (saveAsBaselineIfMissing && _baselineSnapshot is null)
                _baselineSnapshot = report;

            RenderReport(report);
            StatusTextBlock.Text = $"Готово ({report.GeneratedUtc.ToLocalTime():HH:mm:ss})";
        }
        catch (OperationCanceledException)
        {
            // Окно закрыто во время опроса.
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "Ошибка диагностики";
            ReasonTextBlock.Text = $"Не удалось выполнить диагностику: {ex.Message}";
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void RenderReport(SmartBuyDiagnosticsReport report)
    {
        // 1. Модель и идентификаторы
        var rows = new List<KeyValueRow>
        {
            new("Модель", report.Model),
            new("Заводской код", report.FactoryCode),
            new("Артикул (SKU)", report.Sku),
            new("Режим подключения", report.ConnectionMode),
            new("Устройство обнаружено", report.IsDeviceFound ? "Да" : "Нет"),
            new("VID / PID / BCD", report.VendorId.HasValue && report.ProductId.HasValue
                ? $"0x{report.VendorId.Value:X4} / 0x{report.ProductId.Value:X4} (BCD {(report.BcdVersion.HasValue ? $"0x{report.BcdVersion.Value:X4}" : "—")})"
                : "—"),
            new("Чипсет приёмника (USB)", ValueOrDash(report.ChipsetHint)),
            new("Сенсор (спецификация)", ValueOrDash(report.SensorHint)),
            new("ContainerId", report.ContainerId.HasValue && report.ContainerId.Value != Guid.Empty ? report.ContainerId.Value.ToString("D") : "—"),
            new("InstanceId", ValueOrDash(report.InstanceId)),
            new("ParentInstanceId", ValueOrDash(report.ParentInstanceId)),
            new("USB Product / Mfg / Serial", $"{ValueOrDash(report.ProductString)} / {ValueOrDash(report.ManufacturerString)} / {ValueOrDash(report.SerialString)}"),
            new("USB Indexed Strings", report.UsbIndexedStrings.Count > 0 ? string.Join(", ", report.UsbIndexedStrings) : "—"),
            new("Bus Reported Desc", ValueOrDash(report.BusReportedDesc)),
            new("PnP Manufacturer / Desc", $"{ValueOrDash(report.PnpManufacturer)} / {ValueOrDash(report.DeviceDesc)}"),
            new("Driver INF", ValueOrDash(report.DriverInf))
        };
        IdentityList.ItemsSource = rows;

        // 2. HID-интерфейсы
        HidSectionTitle.Text = $"2. Найденные HID-интерфейсы ({report.HidCollections.Count})";
        var hidItems = report.HidCollections.Select(c =>
        {
            var detailParts = new List<string>();
            if (c.ReportIds.Count > 0)
                detailParts.Add($"ReportIDs: {string.Join(", ", c.ReportIds.Select(id => $"0x{id:X2}"))}");
            if (c.LinkCollections.Count > 0)
                detailParts.Add($"LinkCollections: {string.Join("; ", c.LinkCollections)}");
            if (c.ValueCaps.Count > 0)
                detailParts.Add($"ValueCaps: {string.Join("; ", c.ValueCaps)}");
            if (c.ButtonCaps.Count > 0)
                detailParts.Add($"ButtonCaps: {string.Join("; ", c.ButtonCaps)}");
            if (!string.IsNullOrWhiteSpace(c.Error))
                detailParts.Add($"Ошибка: {c.Error}");

            return new HidCollectionRow(
                Header: ValueOrDash(c.InstanceId ?? c.Path),
                Metrics: $"UsagePage=0x{c.UsagePage:X4}  Usage=0x{c.Usage:X4}  |  In={c.InputReportByteLength} B  Out={c.OutputReportByteLength} B  Feat={c.FeatureReportByteLength} B",
                Details: detailParts.Count > 0 ? string.Join("\n", detailParts) : "Дополнительные caps отсутствуют.");
        }).ToList();

        HidCollectionsList.ItemsSource = hidItems;
        HidEmptyText.Visibility = hidItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 3. HID Report Descriptor
        DescriptorStatusText.Text = report.ReportDescriptorStatus;
        DescriptorNoteText.Text = !string.IsNullOrWhiteSpace(report.ReportDescriptorNote)
            ? report.ReportDescriptorNote
            : "Подробности не возвращены.";
        if (!string.IsNullOrWhiteSpace(report.ReportDescriptorHex))
        {
            DescriptorHexBox.Text = report.ReportDescriptorHex;
            DescriptorHexBox.Visibility = Visibility.Visible;
        }
        else
        {
            DescriptorHexBox.Text = string.Empty;
            DescriptorHexBox.Visibility = Visibility.Collapsed;
        }

        // 4. Проверки протоколов
        bool isDark = _theme.IsDarkActive;
        var okBg = new SolidColorBrush(Color.FromArgb(44, 52, 211, 153));
        var okFg = new SolidColorBrush(isDark ? Color.FromRgb(110, 231, 183) : Color.FromRgb(5, 150, 105));
        var noBg = new SolidColorBrush(Color.FromArgb(32, 148, 163, 184));
        var noFg = new SolidColorBrush(isDark ? Color.FromRgb(203, 213, 225) : Color.FromRgb(71, 85, 105));

        ProbeChecksList.ItemsSource = report.ProbeChecks.Select(ch => new ProbeCheckRow(
            Name: ch.Name,
            Result: ch.Result,
            Details: ValueOrDash(ch.Details),
            BadgeText: ch.Supported ? "Да" : "Нет",
            BadgeBackground: ch.Supported ? okBg : noBg,
            BadgeForeground: ch.Supported ? okFg : noFg)).ToList();

        // 5. Наличие данных об аккумуляторе
        if (report.HasBatteryData && report.BatteryPercentage.HasValue)
        {
            HasBatteryValueText.Text = $"Да — {report.BatteryPercentage.Value}%";
            HasBatteryValueText.Foreground = okFg;
            HasBatterySubText.Text = $"Источник: {ValueOrDash(report.BatterySourceLabel)}";
        }
        else
        {
            HasBatteryValueText.Text = "Нет";
            HasBatteryValueText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextPrimaryBrush");
            HasBatterySubText.Text = "Процент заряда не передаётся приёмником в Windows API (значение: —).";
        }

        // 6. Причина отсутствия %
        ReasonTextBlock.Text = report.HasBatteryData && report.BatteryPercentage.HasValue
            ? "Данные о заряде получены напрямую через проверенный read-only протокол."
            : ValueOrDash(report.ReasonNoBattery);
        ReasonHintTextBlock.Visibility = report.HasBatteryData ? Visibility.Collapsed : Visibility.Visible;

        // 7. Базовый снимок и diff USB Type-C
        BaselineInfoText.Text = _baselineSnapshot is not null
            ? $"Базовый снимок: {_baselineSnapshot.GeneratedUtc.ToLocalTime():HH:mm:ss} ({_baselineSnapshot.UsbSnapshot.Count} устр.)"
            : "Базовый снимок не сохранён";

        if (report.UsbTypeCComparison is not null)
        {
            UsbComparisonStatusText.Text = report.UsbTypeCComparison.StatusText;
            var diffRows = new List<DiffRow>();
            var addBrush = new SolidColorBrush(isDark ? Color.FromRgb(110, 231, 183) : Color.FromRgb(5, 150, 105));
            var remBrush = new SolidColorBrush(isDark ? Color.FromRgb(252, 165, 165) : Color.FromRgb(220, 38, 38));

            foreach (var d in report.UsbTypeCComparison.AddedDevices)
                diffRows.Add(new DiffRow($"+ [{d.Class ?? "?"}] {d.FriendlyName ?? "—"} ({d.InstanceId})", addBrush));
            foreach (var d in report.UsbTypeCComparison.RemovedDevices)
                diffRows.Add(new DiffRow($"- [{d.Class ?? "?"}] {d.FriendlyName ?? "—"} ({d.InstanceId})", remBrush));

            UsbDiffList.ItemsSource = diffRows;
        }
        else
        {
            UsbDiffList.ItemsSource = null;
        }
    }

    private void SetBusy(bool busy, string? statusText)
    {
        _isBusy = busy;
        RefreshBtn.IsEnabled = !busy;
        CaptureBaselineBtn.IsEnabled = !busy;
        CompareUsbBtn.IsEnabled = !busy && _baselineSnapshot is not null;
        ExportTxtBtn.IsEnabled = !busy && _currentReport is not null;
        ExportJsonBtn.IsEnabled = !busy && _currentReport is not null;
        if (!string.IsNullOrEmpty(statusText))
            StatusTextBlock.Text = statusText;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) =>
        await ExecuteDiagnosticsAsync(compareWithBaseline: false, saveAsBaselineIfMissing: true);

    private void OnCaptureBaselineClick(object sender, RoutedEventArgs e)
    {
        if (_currentReport is null)
            return;

        _baselineSnapshot = _currentReport;
        BaselineInfoText.Text = $"Базовый снимок: {_baselineSnapshot.GeneratedUtc.ToLocalTime():HH:mm:ss} ({_baselineSnapshot.UsbSnapshot.Count} устр.)";
        UsbComparisonStatusText.Text = "Базовый беспроводной снимок зафиксирован. Подключите кабель USB Type-C и нажмите «Сравнить с USB Type-C».";
        UsbDiffList.ItemsSource = null;
        CompareUsbBtn.IsEnabled = !_isBusy;
    }

    private async void OnCompareUsbTypeCClick(object sender, RoutedEventArgs e) =>
        await ExecuteDiagnosticsAsync(compareWithBaseline: true, saveAsBaselineIfMissing: false);

    private void OnExportTxtClick(object sender, RoutedEventArgs e)
    {
        if (_currentReport is null)
            return;

        string defaultName = $"SmartBuy_RUSH_X14_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить диагностический отчёт (TXT)",
            Filter = "Текстовые файлы (*.txt)|*.txt|Все файлы (*.*)|*.*",
            DefaultExt = ".txt",
            FileName = defaultName
        };

        if (dialog.ShowDialog(this) == true)
        {
            File.WriteAllText(dialog.FileName, _currentReport.ToTextReport(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            StatusTextBlock.Text = "TXT сохранён";
        }
    }

    private void OnExportJsonClick(object sender, RoutedEventArgs e)
    {
        if (_currentReport is null)
            return;

        string defaultName = $"SmartBuy_RUSH_X14_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.json";
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить диагностический отчёт (JSON)",
            Filter = "Файлы JSON (*.json)|*.json|Все файлы (*.*)|*.*",
            DefaultExt = ".json",
            FileName = defaultName
        };

        if (dialog.ShowDialog(this) == true)
        {
            File.WriteAllText(dialog.FileName, _currentReport.ToJsonReport(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            StatusTextBlock.Text = "JSON сохранён";
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaxButtonGlyph()
    {
        MaxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        MaxBtn.ToolTip = WindowState == WindowState.Maximized ? "Восстановить" : "Развернуть";
    }

    private static string ValueOrDash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;

    private sealed record KeyValueRow(string Label, string Value);
    private sealed record HidCollectionRow(string Header, string Metrics, string Details);
    private sealed record ProbeCheckRow(string Name, string Result, string Details, string BadgeText, Brush BadgeBackground, Brush BadgeForeground);
    private sealed record DiffRow(string Text, Brush Brush);
}
