using System.Text;

namespace DeviceBatteryMonitor.Core.Services;

/// <summary>
/// Потокобезопасный облегчённый логгер с ротацией файлов для диагностики HID-устройств и протоколов.
/// Записывает в %LocalAppData%\DeviceBatteryMonitor\logs\diagnostics.log и никогда не выбрасывает исключения наружу.
/// </summary>
public sealed class DiagnosticLogger
{
    public const long DefaultMaxFileBytes = 1024 * 1024; // 1 МБ
    public const int DefaultMaxArchiveFiles = 2;

    private readonly object _writeLock = new();
    private readonly long _maxFileBytes;
    private readonly int _maxArchiveFiles;

    public string LogDirectory { get; }
    public string LogFilePath { get; }

    public static DiagnosticLogger Default { get; } = new();

    public DiagnosticLogger(
        string? logDirectory = null,
        long maxFileBytes = DefaultMaxFileBytes,
        int maxArchiveFiles = DefaultMaxArchiveFiles)
    {
        LogDirectory = string.IsNullOrWhiteSpace(logDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DeviceBatteryMonitor",
                "logs")
            : logDirectory;

        LogFilePath = Path.Combine(LogDirectory, "diagnostics.log");
        _maxFileBytes = Math.Max(4 * 1024, maxFileBytes);
        _maxArchiveFiles = Math.Clamp(maxArchiveFiles, 1, 10);
    }

    public void LogInfo(string category, string message) => Write("INFO", category, message);

    public void LogWarning(string category, string message) => Write("WARN", category, message);

    public void LogError(string category, string message, Exception? exception = null)
    {
        string fullMessage = exception is null
            ? message
            : $"{message} | {exception.GetType().Name}: {exception.Message}";
        Write("ERROR", category, fullMessage);
    }

    public void LogDeviceCollection(
        string category,
        ushort vendorId,
        ushort productId,
        ushort versionNumber,
        string? productName,
        string? manufacturer,
        Guid? containerId,
        string? instanceId,
        ushort usagePage,
        ushort usage,
        ushort inputReportByteLength,
        ushort outputReportByteLength,
        ushort featureReportByteLength,
        IReadOnlyCollection<string> valueCapsSummary)
    {
        var sb = new StringBuilder();
        sb.Append($"VID=0x{vendorId:X4} PID=0x{productId:X4} Ver=0x{versionNumber:X4}");
        if (!string.IsNullOrWhiteSpace(productName))
            sb.Append($" Product=\"{productName}\"");
        if (!string.IsNullOrWhiteSpace(manufacturer))
            sb.Append($" Manufacturer=\"{manufacturer}\"");
        if (containerId.HasValue && containerId.Value != Guid.Empty)
            sb.Append($" ContainerId={containerId.Value:D}");
        if (!string.IsNullOrWhiteSpace(instanceId))
            sb.Append($" InstanceId=\"{instanceId}\"");
        sb.Append($" UsagePage=0x{usagePage:X4} Usage=0x{usage:X4}");
        sb.Append($" InLen={inputReportByteLength} OutLen={outputReportByteLength} FeatLen={featureReportByteLength}");

        if (valueCapsSummary.Count > 0)
        {
            sb.Append(" ValueCaps=[");
            sb.Append(string.Join("; ", valueCapsSummary));
            sb.Append(']');
        }
        else
        {
            sb.Append(" ValueCaps=[]");
        }

        Write("INFO", category, sb.ToString());
    }

    public void LogProbeOutcome(
        string category,
        ushort vendorId,
        ushort productId,
        string protocol,
        bool succeeded,
        string details)
    {
        string status = succeeded ? "OK" : "UNSUPPORTED";
        Write(succeeded ? "INFO" : "WARN", category, $"VID=0x{vendorId:X4} PID=0x{productId:X4} Protocol={protocol} Status={status} Details={details}");
    }

    public void Write(string level, string category, string message)
    {
        string sanitizedLevel = (string.IsNullOrWhiteSpace(level) ? "INFO" : level.Trim())
            .Replace("\r", string.Empty)
            .Replace("\n", string.Empty);
        string sanitizedCategory = (string.IsNullOrWhiteSpace(category) ? "General" : category.Trim())
            .Replace("\r", " ")
            .Replace("\n", " ");
        string sanitizedMessage = (message ?? string.Empty).Replace("\r", " ").Replace("\n", " | ");
        string line = $"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{sanitizedLevel}] [{sanitizedCategory}] {sanitizedMessage}{Environment.NewLine}";

        lock (_writeLock)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                RotateIfNeeded(Encoding.UTF8.GetByteCount(line));
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // Диагностический лог не должен нарушать работу мониторинга.
            }
        }
    }

    public List<string> ReadRecentLines(int maxLines = 50)
    {
        int limit = Math.Clamp(maxLines, 1, 500);
        lock (_writeLock)
        {
            try
            {
                if (!File.Exists(LogFilePath))
                    return [];

                using var fs = new FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long tailBytes = Math.Min(fs.Length, 128L * 1024);
                fs.Seek(-tailBytes, SeekOrigin.End);

                using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                if (tailBytes < fs.Length)
                    _ = reader.ReadLine(); // Пропускаем потенциально обрезанную первую строку.

                var queue = new Queue<string>(limit);
                while (reader.ReadLine() is { } line)
                {
                    if (queue.Count == limit)
                        queue.Dequeue();
                    queue.Enqueue(line);
                }

                var result = queue.ToList();
                result.Reverse();
                return result;
            }
            catch
            {
                return [];
            }
        }
    }

    private void RotateIfNeeded(int incomingBytes)
    {
        var info = new FileInfo(LogFilePath);
        if (!info.Exists || info.Length + incomingBytes <= _maxFileBytes)
            return;

        for (int i = _maxArchiveFiles; i >= 1; i--)
        {
            string dst = $"{LogFilePath}.{i}";
            if (i == _maxArchiveFiles && File.Exists(dst))
                File.Delete(dst);

            string src = i == 1 ? LogFilePath : $"{LogFilePath}.{i - 1}";
            if (File.Exists(src))
            {
                if (File.Exists(dst))
                    File.Delete(dst);
                File.Move(src, dst);
            }
        }
    }
}
