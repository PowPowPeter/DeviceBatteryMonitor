using System.Diagnostics;
using System.IO;
using System.Windows;
using DeviceBatteryMonitor.App.Interop;
using DeviceBatteryMonitor.App.Services;
using DeviceBatteryMonitor.Core.Services;

namespace DeviceBatteryMonitor.App.Views;

public partial class DiagnosticLogsWindow : Window
{
    private readonly ThemeService _theme;
    private readonly Action _refreshLogs;
    private readonly Func<IReadOnlyList<string>> _getLines;
    private readonly string _logDir;

    public DiagnosticLogsWindow(
        ThemeService theme,
        Action refreshLogs,
        Func<IReadOnlyList<string>> getLines,
        string storageDirectory)
    {
        InitializeComponent();
        _theme = theme;
        _refreshLogs = refreshLogs;
        _getLines = getLines;
        _logDir = Path.Combine(storageDirectory, "logs");

        SourceInitialized += (_, _) => DwmInterop.ApplyWindowChrome(this, _theme.IsDarkActive);
        StateChanged += (_, _) => UpdateMaxButtonGlyph();
        Loaded += (_, _) =>
        {
            UpdateMaxButtonGlyph();
            LogPathText.Text = Path.Combine(_logDir, "diagnostics.log");
            LoadEntries();
        };
    }

    private void LoadEntries()
    {
        _refreshLogs();
        var lines = _getLines();
        CountText.Text = $"{lines.Count}";
        LogsTextBox.Text = lines.Count > 0
            ? string.Join(Environment.NewLine + Environment.NewLine, lines)
            : "Журнал диагностики пока пуст.";
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => LoadEntries();

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrEmpty(LogsTextBox.Text))
                Clipboard.SetText(LogsTextBox.Text);
        }
        catch { }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_logDir);
            Process.Start(new ProcessStartInfo("explorer.exe", _logDir) { UseShellExecute = true });
        }
        catch { }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateMaxButtonGlyph()
    {
        MaxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }
}
