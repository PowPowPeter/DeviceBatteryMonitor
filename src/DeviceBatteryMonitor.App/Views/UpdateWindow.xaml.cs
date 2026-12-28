using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Animation;
using DeviceBatteryMonitor.Core.Services;

namespace DeviceBatteryMonitor.App.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdateService _updateService;
    private readonly GitHubReleaseInfo _release;
    private readonly string _currentVersion;
    private readonly string _storageDirectory;
    private readonly bool _isPortableMode;
    private readonly bool _animationsEnabled;
    private readonly Action<string> _snoozeCallback;
    private readonly Action<string, string> _recordHistoryCallback;
    private readonly Action _requestAppShutdownForUpdate;

    private CancellationTokenSource? _downloadCts;
    private string? _downloadedFilePath;
    private bool _isDownloading;

    public UpdateWindow(
        UpdateService updateService,
        GitHubReleaseInfo release,
        string currentVersion,
        string storageDirectory,
        bool isPortableMode,
        bool animationsEnabled,
        Action<string> snoozeCallback,
        Action<string, string> recordHistoryCallback,
        Action requestAppShutdownForUpdate)
    {
        InitializeComponent();
        _updateService = updateService;
        _release = release;
        _currentVersion = currentVersion;
        _storageDirectory = storageDirectory;
        _isPortableMode = isPortableMode;
        _animationsEnabled = animationsEnabled;
        _snoozeCallback = snoozeCallback;
        _recordHistoryCallback = recordHistoryCallback;
        _requestAppShutdownForUpdate = requestAppShutdownForUpdate;

        PopulateUi();

        Loaded += (_, _) =>
        {
            if (!_animationsEnabled)
            {
                CardScale.ScaleX = 1;
                CardScale.ScaleY = 1;
                Opacity = 1;
                return;
            }

            Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
            CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = ease });
            CardScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = ease });
        };

        Closing += (_, _) =>
        {
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
        };
    }

    private void PopulateUi()
    {
        TitleText.Text = $"Доступна новая версия {_release.Version}";
        SubtitleText.Text = $"Установлена версия {_currentVersion} · Источник: GitHub Releases";

        if (_release.IsPrerelease)
        {
            BadgeText.Text = "Pre-release";
            BadgeBorder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "WarningSoftBrush");
            BadgeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WarningTextBrush");
        }

        var metaParts = new List<string>();
        if (_release.PublishedAtUtc.HasValue)
            metaParts.Add($"Опубликовано: {_release.PublishedAtUtc.Value.ToLocalTime():dd.MM.yyyy HH:mm}");
        if (!string.IsNullOrWhiteSpace(_release.AuthorLogin))
            metaParts.Add($"Автор: {_release.AuthorLogin}");
        if (_release.SelectedAsset is { SizeBytes: > 0 } asset)
            metaParts.Add($"Размер: {asset.SizeBytes / 1024.0 / 1024.0:0.1} МБ");
        if (!string.IsNullOrWhiteSpace(_release.ExpectedSha256))
            metaParts.Add("SHA-256: есть");

        MetaText.Text = metaParts.Count > 0 ? string.Join(" · ", metaParts) : "—";
        NotesText.Text = string.IsNullOrWhiteSpace(_release.Body)
            ? "Описание изменений не указано."
            : _release.Body.Trim();

        if (_release.SelectedAsset is null)
        {
            NoAssetBanner.Visibility = Visibility.Visible;
            PrimaryActionBtn.Content = "Открыть релиз";
        }
    }

    private async void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        if (_release.SelectedAsset is null)
        {
            OpenReleasePage();
            return;
        }

        // Если уже скачано и проверено — спрашиваем явное подтверждение установки!
        if (!string.IsNullOrWhiteSpace(_downloadedFilePath) && File.Exists(_downloadedFilePath))
        {
            string modeLabel = _isPortableMode ? "Portable Mode (папка Data сохранится)" : "установленной версии (настройки, профили и история сохранятся)";
            var res = MessageBox.Show(
                this,
                $"Установить Device Battery Monitor {_release.Version} для {modeLabel}?\n\nПриложение закроется, выполнит безопасную замену исполняемого файла и перезапустится.",
                "Подтверждение установки",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (res == MessageBoxResult.Yes)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    _recordHistoryCallback(_release.Version, "installing");
                    UpdateService.LaunchPreparedUpdate(_downloadedFilePath, exePath, _isPortableMode);
                    _requestAppShutdownForUpdate();
                }
            }
            return;
        }

        if (_isDownloading)
        {
            _downloadCts?.Cancel();
            return;
        }

        await StartDownloadAsync();
    }

    private async Task StartDownloadAsync()
    {
        _isDownloading = true;
        _downloadCts?.Dispose();
        _downloadCts = new CancellationTokenSource();

        ErrorBanner.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStatusText.Text = "Загрузка и проверка целостности...";
        ProgressMetricsText.Text = "0%";
        ProgressFill.Width = 0;
        PrimaryActionBtn.Content = "Отменить";
        LaterBtn.IsEnabled = false;

        var progress = new Progress<DownloadProgressInfo>(p =>
        {
            double pct = Math.Clamp(p.Percentage, 0, 100);
            ProgressFill.Width = Math.Max(4, ProgressTrack.ActualWidth * (pct / 100.0));
            double mbPerSec = p.BytesPerSecond / 1024.0 / 1024.0;
            ProgressMetricsText.Text = mbPerSec >= 0.1
                ? $"{pct:0}% · {mbPerSec:0.1} МБ/с"
                : $"{pct:0}%";
        });

        try
        {
            _downloadedFilePath = await _updateService.DownloadAndVerifyAsync(
                _release,
                _storageDirectory,
                _currentVersion,
                progress,
                _downloadCts.Token);

            ProgressStatusText.Text = !string.IsNullOrWhiteSpace(_release.ExpectedSha256)
                ? "Загружено и проверено (SHA-256 OK)"
                : "Загружено и готово к установке";
            ProgressFill.Width = ProgressTrack.ActualWidth;
            PrimaryActionBtn.Content = "Установить и перезапустить";
            _recordHistoryCallback(_release.Version, "downloaded");
        }
        catch (OperationCanceledException)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            PrimaryActionBtn.Content = "Скачать обновление";
        }
        catch (InvalidDataException ex)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = ex.Message;
            ErrorBanner.Visibility = Visibility.Visible;
            PrimaryActionBtn.Content = "Повторить";
            _recordHistoryCallback(_release.Version, "integrity_failed");
        }
        catch (Exception ex)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = $"Ошибка загрузки: {ex.Message}";
            ErrorBanner.Visibility = Visibility.Visible;
            PrimaryActionBtn.Content = "Повторить";
            _recordHistoryCallback(_release.Version, "failed");
        }
        finally
        {
            _isDownloading = false;
            LaterBtn.IsEnabled = true;
        }
    }

    private void OnLaterClick(object sender, RoutedEventArgs e)
    {
        _snoozeCallback(_release.Version);
        Close();
    }

    private void OnOpenGitHubClick(object sender, RoutedEventArgs e) => OpenReleasePage();

    private void OpenReleasePage()
    {
        if (string.IsNullOrWhiteSpace(_release.HtmlUrl) || !UpdateService.IsTrustedGitHubHttpsUrl(_release.HtmlUrl))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(_release.HtmlUrl) { UseShellExecute = true });
        }
        catch { }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
