using System.Net;
using System.Text;
using System.Text.Json;

namespace DeviceBatteryMonitor.Core.Services;

public enum UpdateCheckStatus
{
    NotConfigured = 0,
    UpToDate = 1,
    UpdateAvailable = 2,
    Error = 3
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string CurrentVersion,
    string? LatestVersion = null,
    string? ReleaseUrl = null,
    string? DownloadUrl = null,
    string? Notes = null,
    string? ErrorMessage = null);

/// <summary>
/// Лёгкая автономная проверка, загрузка обновлений и резервный откат к предыдущей версии EXE.
/// Работает только при явно заданном пользователем URL JSON-ленты / GitHub Releases API.
/// </summary>
public sealed class UpdateCheckService
{
    private static readonly HttpClient SharedClient = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = false
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeviceBatteryMonitor/2.0");
        return client;
    }

    public static string GetRollbackDirectory(string storageDirectory) =>
        Path.Combine(storageDirectory, "rollback");

    public static string GetRollbackExePath(string storageDirectory) =>
        Path.Combine(GetRollbackDirectory(storageDirectory), "DeviceBatteryMonitor.prev.exe");

    public static string GetRollbackMetaPath(string storageDirectory) =>
        Path.Combine(GetRollbackDirectory(storageDirectory), "rollback.json");

    public static bool HasRollbackBackup(string storageDirectory) =>
        File.Exists(GetRollbackExePath(storageDirectory));

    public static string? GetRollbackVersion(string storageDirectory)
    {
        try
        {
            string meta = GetRollbackMetaPath(storageDirectory);
            if (!File.Exists(meta)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(meta));
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool SaveCurrentExeForRollback(string storageDirectory, string currentVersion, string? exePath = null)
    {
        try
        {
            string? src = string.IsNullOrWhiteSpace(exePath) ? Environment.ProcessPath : exePath;
            if (string.IsNullOrWhiteSpace(src) || !File.Exists(src))
                return false;

            string dir = GetRollbackDirectory(storageDirectory);
            Directory.CreateDirectory(dir);
            string dst = GetRollbackExePath(storageDirectory);
            string tmpDst = dst + ".tmp";
            File.Copy(src, tmpDst, overwrite: true);
            File.Move(tmpDst, dst, overwrite: true);

            string meta = JsonSerializer.Serialize(new
            {
                version = currentVersion,
                savedUtc = DateTimeOffset.UtcNow,
                originalPath = src
            });
            string metaPath = GetRollbackMetaPath(storageDirectory);
            string tmpMeta = metaPath + ".tmp";
            File.WriteAllText(tmpMeta, meta, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmpMeta, metaPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, string? feedUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(feedUrl))
            return new UpdateCheckResult(UpdateCheckStatus.NotConfigured, currentVersion);

        if (!Uri.TryCreate(feedUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: "Invalid URL");
        }

        try
        {
            using var resp = await SharedClient.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            string json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseResponseJson(currentVersion, json);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: ex.Message);
        }
    }

    public async Task<string> DownloadUpdateAsync(
        string downloadUrl,
        string storageDirectory,
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException("Некорректный URL загрузки: разрешены только HTTPS-ссылки.");
        }

        string updatesDir = Path.Combine(storageDirectory, "updates");
        Directory.CreateDirectory(updatesDir);
        string rawFileName = Path.GetFileName(uri.LocalPath);
        string fileName = string.IsNullOrWhiteSpace(rawFileName) ? "DeviceBatteryMonitor_update.exe" : rawFileName;
        string targetPath = UpdateService.ResolveSafeDownloadPath(updatesDir, fileName, "DeviceBatteryMonitor_update.exe");
        string tmpPath = targetPath + ".tmp";

        try
        {
            using var resp = await SendGetHttpsAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            await using (var remote = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var local = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await remote.CopyToAsync(local, cancellationToken).ConfigureAwait(false);
            }

            if (new FileInfo(tmpPath).Length == 0)
                throw new InvalidDataException("Загруженный файл обновления пуст.");

            // Перед заменой сохраняем текущую версию для безопасного отката
            SaveCurrentExeForRollback(storageDirectory, currentVersion);
            File.Move(tmpPath, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            throw;
        }
    }

    private static async Task<HttpResponseMessage> SendGetHttpsAsync(Uri initialUri, HttpCompletionOption completionOption, CancellationToken cancellationToken)
    {
        var current = initialUri;
        for (int hop = 0; hop <= 5; hop++)
        {
            if (!string.Equals(current.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                !current.IsDefaultPort ||
                !string.IsNullOrEmpty(current.UserInfo))
            {
                throw new InvalidOperationException("Заблокировано перенаправление на небезопасный URL.");
            }

            var resp = await SharedClient.GetAsync(current, completionOption, cancellationToken).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = resp.Headers.Location;
                resp.Dispose();
                if (location is null)
                    throw new InvalidOperationException("Редирект без заголовка Location.");
                current = location.IsAbsoluteUri ? location : new Uri(current, location);
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Превышено допустимое число перенаправлений.");
    }

    public static UpdateCheckResult ParseResponseJson(string currentVersion, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string? rawVersion = null;
            string? url = null;
            string? downloadUrl = null;
            string? notes = null;

            if (root.TryGetProperty("tag_name", out var tagEl) && tagEl.ValueKind == JsonValueKind.String)
                rawVersion = tagEl.GetString();
            else if (root.TryGetProperty("version", out var verEl) && verEl.ValueKind == JsonValueKind.String)
                rawVersion = verEl.GetString();

            if (root.TryGetProperty("html_url", out var htmlUrlEl) && htmlUrlEl.ValueKind == JsonValueKind.String)
                url = htmlUrlEl.GetString();
            else if (root.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
                url = urlEl.GetString();

            if (root.TryGetProperty("download_url", out var dlEl) && dlEl.ValueKind == JsonValueKind.String)
                downloadUrl = dlEl.GetString();
            else if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    if (asset.TryGetProperty("name", out var nEl) && nEl.GetString() is string name &&
                        (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) &&
                        asset.TryGetProperty("browser_download_url", out var bUrl) && bUrl.ValueKind == JsonValueKind.String)
                    {
                        downloadUrl = bUrl.GetString();
                        break;
                    }
                }
            }

            if (root.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.String)
                notes = bodyEl.GetString();
            else if (root.TryGetProperty("notes", out var notesEl) && notesEl.ValueKind == JsonValueKind.String)
                notes = notesEl.GetString();

            if (string.IsNullOrWhiteSpace(rawVersion))
                return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: "Version field missing");

            string cleanLatest = rawVersion.Trim().TrimStart('v', 'V');
            string cleanCurrent = currentVersion.Trim().TrimStart('v', 'V');

            if (Version.TryParse(NormalizeVersion(cleanLatest), out var latestV) &&
                Version.TryParse(NormalizeVersion(cleanCurrent), out var currentV))
            {
                return latestV > currentV
                    ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, currentVersion, cleanLatest, url, downloadUrl, notes)
                    : new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion, cleanLatest, url, downloadUrl, notes);
            }

            return !string.Equals(cleanLatest, cleanCurrent, StringComparison.OrdinalIgnoreCase)
                ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, currentVersion, cleanLatest, url, downloadUrl, notes)
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion, cleanLatest, url, downloadUrl, notes);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, currentVersion, ErrorMessage: ex.Message);
        }
    }

    private static string NormalizeVersion(string v)
    {
        var dash = v.IndexOf('-');
        if (dash > 0) v = v[..dash];
        var parts = v.Split('.');
        return parts.Length == 2 ? v + ".0" : v;
    }
}
