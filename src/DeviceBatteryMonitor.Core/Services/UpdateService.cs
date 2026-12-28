using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeviceBatteryMonitor.Core.Models;

namespace DeviceBatteryMonitor.Core.Services;

public sealed record GitHubReleaseAsset(
    string Name,
    string DownloadUrl,
    long SizeBytes,
    string? Sha256Digest = null);

public sealed record GitHubReleaseInfo(
    string TagName,
    string Version,
    string? Title,
    string? Body,
    string? HtmlUrl,
    string? AuthorLogin,
    DateTimeOffset? PublishedAtUtc,
    bool IsDraft,
    bool IsPrerelease,
    IReadOnlyList<GitHubReleaseAsset> Assets,
    GitHubReleaseAsset? SelectedAsset = null,
    string? ExpectedSha256 = null,
    string? ChecksumAssetUrl = null);

public enum GitHubUpdateStatus
{
    UpToDate = 0,
    UpdateAvailable = 1,
    RateLimited = 2,
    NetworkError = 3,
    Error = 4
}

public sealed record GitHubUpdateCheckResult(
    GitHubUpdateStatus Status,
    string CurrentVersion,
    GitHubReleaseInfo? Release = null,
    string? ErrorMessage = null,
    DateTimeOffset? RateLimitResetUtc = null);

public sealed record DownloadProgressInfo(
    long BytesReceived,
    long? TotalBytes,
    double Percentage,
    double BytesPerSecond);

/// <summary>
/// Полноценный сервис проверки, безопасной загрузки и подготовки установки обновлений через GitHub Releases API.
/// </summary>
public sealed partial class UpdateService
{
    public const string DefaultOwner = "PowPowPeter";
    public const string DefaultRepo = "DeviceBatteryMonitor";

    private static readonly HashSet<string> TrustedDownloadHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com"
    };

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private const int MaxRedirects = 5;

    private static readonly HttpClient DefaultHttpClient = CreateDefaultClient();

    [GeneratedRegex(@"(?i)\b([0-9a-f]{64})\b", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256HexRegex();

    private readonly HttpClient _http;
    public string Owner { get; }
    public string Repo { get; }
    public string ReleasesApiUrl => $"https://api.github.com/repos/{Owner}/{Repo}/releases?per_page=20";

    public UpdateService(string? owner = null, string? repo = null, HttpClient? httpClient = null)
    {
        string resolvedOwner = string.IsNullOrWhiteSpace(owner) ? DefaultOwner : owner.Trim();
        string resolvedRepo = string.IsNullOrWhiteSpace(repo) ? DefaultRepo : repo.Trim();
        if (!IsValidRepoSegment(resolvedOwner))
            throw new ArgumentException("Некорректное имя владельца GitHub-репозитория.", nameof(owner));
        if (!IsValidRepoSegment(resolvedRepo))
            throw new ArgumentException("Некорректное имя GitHub-репозитория.", nameof(repo));

        Owner = resolvedOwner;
        Repo = resolvedRepo;
        _http = httpClient ?? DefaultHttpClient;
    }

    public static bool IsValidRepoSegment(string? segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment.Length > 100 || segment is "." or "..")
            return false;

        foreach (char c in segment)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
                return false;
        }
        return true;
    }

    private static HttpClient CreateDefaultClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = false
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DeviceBatteryMonitor/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    public static bool ShouldRunAutomaticCheck(AppSettings settings, DateTimeOffset nowUtc)
    {
        if (!settings.AutoCheckUpdates || settings.UpdateFrequency == UpdateCheckFrequency.Manual)
            return false;

        if (!settings.LastUpdateCheckUtc.HasValue)
            return true;

        var minInterval = settings.UpdateFrequency switch
        {
            UpdateCheckFrequency.Daily => TimeSpan.FromDays(1),
            UpdateCheckFrequency.Every3Days => TimeSpan.FromDays(3),
            UpdateCheckFrequency.Weekly => TimeSpan.FromDays(7),
            _ => TimeSpan.MaxValue
        };

        return (nowUtc - settings.LastUpdateCheckUtc.Value) >= minInterval;
    }

    public static bool ShouldNotify(AppSettings settings, string latestVersion, DateTimeOffset nowUtc)
    {
        if (!settings.NotifyOnUpdates || string.IsNullOrWhiteSpace(latestVersion))
            return false;

        if (string.Equals(settings.LastNotifiedUpdateVersion, latestVersion, StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.Equals(settings.SnoozedUpdateVersion, latestVersion, StringComparison.OrdinalIgnoreCase) &&
            settings.SnoozedUpdateUntilUtc.HasValue &&
            settings.SnoozedUpdateUntilUtc.Value > nowUtc)
        {
            return false;
        }

        return true;
    }

    public async Task<GitHubUpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        bool includePrereleases = false,
        OSPlatform? osOverride = null,
        Architecture? archOverride = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await SendGetWithValidatedRedirectsAsync(
                ReleasesApiUrl,
                HttpCompletionOption.ResponseContentRead,
                u => IsTrustedGitHubApiUrl(u),
                isApiRequest: true,
                cancellationToken).ConfigureAwait(false);

            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                DateTimeOffset? resetUtc = null;
                if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var vals) &&
                    long.TryParse(vals.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long epoch))
                {
                    try { resetUtc = DateTimeOffset.FromUnixTimeSeconds(epoch); }
                    catch (ArgumentOutOfRangeException) { resetUtc = null; }
                }

                string msg = resetUtc.HasValue
                    ? $"Превышен лимит GitHub API. Повторите после {resetUtc.Value.ToLocalTime():HH:mm}."
                    : "Превышен лимит запросов GitHub API.";
                return new GitHubUpdateCheckResult(GitHubUpdateStatus.RateLimited, currentVersion, ErrorMessage: msg, RateLimitResetUtc: resetUtc);
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new GitHubUpdateCheckResult(
                    GitHubUpdateStatus.Error,
                    currentVersion,
                    ErrorMessage: $"GitHub API вернул HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}).");
            }

            string json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var targetOs = osOverride ?? DetectCurrentOs();
            var targetArch = archOverride ?? RuntimeInformation.OSArchitecture;
            return ParseReleasesJson(currentVersion, json, includePrereleases, targetOs, targetArch, Owner, Repo);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new GitHubUpdateCheckResult(
                GitHubUpdateStatus.NetworkError,
                currentVersion,
                ErrorMessage: $"Нет связи с GitHub: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new GitHubUpdateCheckResult(GitHubUpdateStatus.Error, currentVersion, ErrorMessage: ex.Message);
        }
    }

    public static GitHubUpdateCheckResult ParseReleasesJson(
        string currentVersion,
        string json,
        bool includePrereleases,
        OSPlatform osPlatform,
        Architecture architecture) =>
        ParseReleasesJson(currentVersion, json, includePrereleases, osPlatform, architecture, expectedOwner: null, expectedRepo: null);

    public static GitHubUpdateCheckResult ParseReleasesJson(
        string currentVersion,
        string json,
        bool includePrereleases,
        OSPlatform osPlatform,
        Architecture architecture,
        string? expectedOwner,
        string? expectedRepo)
    {
        if (!SemVer.TryParse(currentVersion, out var curVer))
            return new GitHubUpdateCheckResult(GitHubUpdateStatus.Error, currentVersion, ErrorMessage: $"Некорректная текущая версия: {currentVersion}");

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
                return new GitHubUpdateCheckResult(GitHubUpdateStatus.Error, currentVersion, ErrorMessage: "Неожиданный формат ответа GitHub Releases API.");

            GitHubReleaseInfo? bestRelease = null;
            SemVer bestVer = default;

            foreach (var el in root.EnumerateArray())
            {
                bool isDraft = el.TryGetProperty("draft", out var dEl) && dEl.ValueKind == JsonValueKind.True;
                if (isDraft) continue;

                bool isPre = el.TryGetProperty("prerelease", out var pEl) && pEl.ValueKind == JsonValueKind.True;
                if (isPre && !includePrereleases) continue;

                string? tag = el.TryGetProperty("tag_name", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : null;
                if (!SemVer.TryParse(tag, out var relVer)) continue;

                if (bestRelease is not null && !(relVer > bestVer))
                    continue;

                var assets = new List<GitHubReleaseAsset>();
                var checksumAssets = new List<(string Name, string Url)>();
                if (el.TryGetProperty("assets", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in aEl.EnumerateArray())
                    {
                        string? name = a.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                        string? url = a.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
                        long size = a.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                            continue;

                        if (!IsTrustedGitHubHttpsUrl(url, expectedOwner, expectedRepo))
                            continue;

                        string? digest = null;
                        if (a.TryGetProperty("digest", out var digEl) && digEl.ValueKind == JsonValueKind.String)
                        {
                            string? dStr = digEl.GetString();
                            if (dStr?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true)
                            {
                                string candidate = dStr[7..].Trim();
                                if (IsValidSha256Hex(candidate))
                                    digest = candidate.ToLowerInvariant();
                            }
                        }

                        if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("checksums", StringComparison.OrdinalIgnoreCase))
                        {
                            checksumAssets.Add((name, url));
                        }

                        assets.Add(new GitHubReleaseAsset(name, url, size, digest));
                    }
                }

                var selected = SelectBestAsset(assets, osPlatform, architecture, expectedOwner, expectedRepo);
                string? checksumAssetUrl = SelectBestChecksumAssetUrl(checksumAssets, selected?.Name);

                string? body = el.TryGetProperty("body", out var bEl) && bEl.ValueKind == JsonValueKind.String ? bEl.GetString() : null;
                string? rawHtmlUrl = el.TryGetProperty("html_url", out var hEl) && hEl.ValueKind == JsonValueKind.String ? hEl.GetString() : null;
                string? htmlUrl = IsTrustedGitHubHttpsUrl(rawHtmlUrl, expectedOwner, expectedRepo) ? rawHtmlUrl : null;
                string? title = el.TryGetProperty("name", out var nmEl) && nmEl.ValueKind == JsonValueKind.String ? nmEl.GetString() : tag;
                string? author = null;
                if (el.TryGetProperty("author", out var auEl) && auEl.ValueKind == JsonValueKind.Object &&
                    auEl.TryGetProperty("login", out var lgEl) && lgEl.ValueKind == JsonValueKind.String)
                {
                    author = lgEl.GetString();
                }

                DateTimeOffset? pub = null;
                if (el.TryGetProperty("published_at", out var pubEl) && pubEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(pubEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedPub))
                {
                    pub = parsedPub;
                }

                string? expectedSha = selected?.Sha256Digest ?? TryExtractSha256FromNotes(body, selected?.Name);

                bestVer = relVer;
                bestRelease = new GitHubReleaseInfo(
                    TagName: tag ?? relVer.ToString(),
                    Version: relVer.ToString(),
                    Title: title,
                    Body: body,
                    HtmlUrl: htmlUrl,
                    AuthorLogin: author,
                    PublishedAtUtc: pub,
                    IsDraft: false,
                    IsPrerelease: isPre,
                    Assets: assets,
                    SelectedAsset: selected,
                    ExpectedSha256: expectedSha,
                    ChecksumAssetUrl: checksumAssetUrl);
            }

            if (bestRelease is null)
                return new GitHubUpdateCheckResult(GitHubUpdateStatus.UpToDate, currentVersion);

            return bestVer > curVer
                ? new GitHubUpdateCheckResult(GitHubUpdateStatus.UpdateAvailable, currentVersion, bestRelease)
                : new GitHubUpdateCheckResult(GitHubUpdateStatus.UpToDate, currentVersion, bestRelease);
        }
        catch (Exception ex)
        {
            return new GitHubUpdateCheckResult(GitHubUpdateStatus.Error, currentVersion, ErrorMessage: ex.Message);
        }
    }

    public static GitHubReleaseAsset? SelectBestAsset(
        IReadOnlyList<GitHubReleaseAsset> assets,
        OSPlatform osPlatform,
        Architecture architecture) =>
        SelectBestAsset(assets, osPlatform, architecture, expectedOwner: null, expectedRepo: null);

    public static GitHubReleaseAsset? SelectBestAsset(
        IReadOnlyList<GitHubReleaseAsset> assets,
        OSPlatform osPlatform,
        Architecture architecture,
        string? expectedOwner,
        string? expectedRepo)
    {
        if (assets.Count == 0) return null;

        string archToken = architecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "x64"
        };
        string otherArchToken = archToken == "arm64" ? "x64" : "arm64";

        bool IsChecksumOrMeta(string name) =>
            name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".sig", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".asc", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("checksum", StringComparison.OrdinalIgnoreCase);

        int Score(GitHubReleaseAsset asset)
        {
            string n = asset.Name.ToLowerInvariant();
            if (IsChecksumOrMeta(n)) return -1;

            bool isWinExt = n.EndsWith(".exe") || n.EndsWith(".msi");
            bool isLinExt = n.EndsWith(".appimage") || n.EndsWith(".deb") || n.EndsWith(".tar.gz");
            bool isMacExt = n.EndsWith(".dmg") || n.EndsWith(".pkg");
            bool isZip = n.EndsWith(".zip");

            bool mentionsWin = n.Contains("win");
            bool mentionsLin = n.Contains("linux");
            bool mentionsMac = n.Contains("mac") || n.Contains("osx") || n.Contains("darwin");

            if (osPlatform == OSPlatform.Windows)
            {
                if (mentionsLin || mentionsMac || isLinExt || isMacExt) return -1;
                if (!isWinExt && !isZip) return -1;
                if (n.Contains(otherArchToken)) return -1;
                int s = isWinExt ? 100 : 40;
                if (n.Contains(archToken)) s += 30;
                if (mentionsWin) s += 15;
                if (n.Contains("setup") || n.Contains("installer")) s += 5;
                return s;
            }
            if (osPlatform == OSPlatform.Linux)
            {
                if (mentionsWin || mentionsMac || isWinExt || isMacExt) return -1;
                if (!isLinExt && !(isZip && mentionsLin)) return -1;
                if (n.Contains(otherArchToken)) return -1;
                int s = isLinExt ? 100 : 40;
                if (n.Contains(archToken)) s += 30;
                if (mentionsLin) s += 15;
                return s;
            }
            if (osPlatform == OSPlatform.OSX)
            {
                if (mentionsWin || mentionsLin || isWinExt || isLinExt) return -1;
                if (!isMacExt && !(isZip && mentionsMac)) return -1;
                if (n.Contains(otherArchToken)) return -1;
                int s = isMacExt ? 100 : 40;
                if (n.Contains(archToken)) s += 30;
                if (mentionsMac) s += 15;
                return s;
            }
            return -1;
        }

        return assets
            .Select(a => (Asset: a, Score: Score(a)))
            .Where(x => x.Score > 0 && IsTrustedGitHubHttpsUrl(x.Asset.DownloadUrl, expectedOwner, expectedRepo))
            .OrderByDescending(x => x.Score)
            .Select(x => x.Asset)
            .FirstOrDefault();
    }

    public static bool IsTrustedGitHubHttpsUrl(string? url) =>
        IsTrustedGitHubHttpsUrl(url, expectedOwner: null, expectedRepo: null);

    public static bool IsTrustedGitHubHttpsUrl(string? url, string? expectedOwner, string? expectedRepo)
    {
        if (string.IsNullOrWhiteSpace(url) || ContainsControlChars(url))
            return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
            return false;
        if (!TrustedDownloadHosts.Contains(uri.Host))
            return false;

        if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(expectedOwner) && !string.IsNullOrWhiteSpace(expectedRepo))
        {
            string rawPath = ExtractRawPath(url);
            string decodedRawPath = Uri.UnescapeDataString(rawPath);
            if (rawPath.Contains('\\') || decodedRawPath.Contains('\\') ||
                HasTraversalSegment(rawPath) || HasTraversalSegment(decodedRawPath))
            {
                return false;
            }

            string decodedPath = Uri.UnescapeDataString(uri.AbsolutePath);
            if (decodedPath.Contains('\\') || HasTraversalSegment(decodedPath))
                return false;

            string expectedPrefix = $"/{expectedOwner.Trim()}/{expectedRepo.Trim()}/releases/";
            if (!decodedPath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static string ExtractRawPath(string url)
    {
        int schemeSep = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep < 0)
            return string.Empty;

        int pathStart = url.IndexOf('/', schemeSep + 3);
        if (pathStart < 0)
            return "/";

        int queryOrFrag = url.IndexOfAny(['?', '#'], pathStart);
        return queryOrFrag >= 0 ? url[pathStart..queryOrFrag] : url[pathStart..];
    }

    private static bool IsTrustedGitHubApiUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || ContainsControlChars(url))
            return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               uri.IsDefaultPort &&
               string.IsNullOrEmpty(uri.UserInfo) &&
               string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> DownloadAndVerifyAsync(
        GitHubReleaseInfo release,
        string storageDirectory,
        string currentVersion,
        IProgress<DownloadProgressInfo>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var asset = release.SelectedAsset
            ?? throw new InvalidOperationException("В этом релизе нет подходящего файла для вашей ОС и архитектуры.");

        if (!IsTrustedGitHubHttpsUrl(asset.DownloadUrl, Owner, Repo))
            throw new InvalidOperationException("Недоверенный URL загрузки: разрешены только HTTPS-ссылки GitHub для указанного репозитория.");

        if (!string.IsNullOrWhiteSpace(release.ExpectedSha256) && !IsValidSha256Hex(release.ExpectedSha256.Trim()))
            throw new InvalidDataException("Некорректный формат ожидаемой контрольной суммы SHA-256.");

        // 1. Загружаем во временную папку (не трогая запущенный EXE!) с проверкой отсутствия path traversal.
        string updatesRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DeviceBatteryMonitor", "updates"));
        string safeVersion = SanitizeVersionSegment(release.Version);
        string tempDir = Path.GetFullPath(Path.Combine(updatesRoot, safeVersion));
        EnsurePathInsideDirectory(tempDir, updatesRoot);
        Directory.CreateDirectory(tempDir);

        string targetPath = ResolveSafeDownloadPath(tempDir, asset.Name, $"DeviceBatteryMonitor_{safeVersion}.exe");
        string tmpPath = targetPath + ".tmp";

        try
        {
            using var resp = await SendGetWithValidatedRedirectsAsync(
                asset.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                u => IsTrustedGitHubHttpsUrl(u, Owner, Repo),
                isApiRequest: false,
                cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long? total = resp.Content.Headers.ContentLength ?? (asset.SizeBytes > 0 ? asset.SizeBytes : null);
            var sw = Stopwatch.StartNew();
            long received = 0;
            var buffer = new byte[81920];
            var lastReport = TimeSpan.Zero;

            await using (var remote = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var local = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length, useAsync: true))
            {
                while (true)
                {
                    int read = await remote.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0) break;
                    await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    received += read;

                    if (sw.Elapsed - lastReport >= TimeSpan.FromMilliseconds(100))
                    {
                        lastReport = sw.Elapsed;
                        double bps = sw.Elapsed.TotalSeconds > 0 ? received / sw.Elapsed.TotalSeconds : 0;
                        double pct = total is > 0 ? Math.Clamp(received * 100.0 / total.Value, 0, 100) : 0;
                        progress?.Report(new DownloadProgressInfo(received, total, pct, bps));
                    }
                }
            }

            if (received == 0)
            {
                TryDelete(tmpPath);
                throw new InvalidDataException("Загруженный файл обновления пуст.");
            }

            double finalBps = sw.Elapsed.TotalSeconds > 0 ? received / sw.Elapsed.TotalSeconds : received;
            progress?.Report(new DownloadProgressInfo(received, total ?? received, 100, finalBps));

            // 2. Проверка SHA-256 контрольной суммы, если она опубликована (в digest, заметках или файле checksums).
            string? expectedSha = release.ExpectedSha256?.Trim();
            if (string.IsNullOrWhiteSpace(expectedSha) && !string.IsNullOrWhiteSpace(release.ChecksumAssetUrl))
            {
                if (!IsTrustedGitHubHttpsUrl(release.ChecksumAssetUrl, Owner, Repo))
                {
                    TryDelete(tmpPath);
                    throw new InvalidOperationException("Недоверенный URL файла контрольных сумм.");
                }

                try
                {
                    using var csResp = await SendGetWithValidatedRedirectsAsync(
                        release.ChecksumAssetUrl,
                        HttpCompletionOption.ResponseContentRead,
                        u => IsTrustedGitHubHttpsUrl(u, Owner, Repo),
                        isApiRequest: false,
                        cancellationToken).ConfigureAwait(false);
                    csResp.EnsureSuccessStatusCode();
                    string checksumText = await csResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    expectedSha = TryExtractSha256FromNotes(checksumText, asset.Name);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    TryDelete(tmpPath);
                    throw new InvalidDataException($"Не удалось загрузить файл контрольных сумм SHA-256: {ex.Message}", ex);
                }

                if (string.IsNullOrWhiteSpace(expectedSha))
                {
                    TryDelete(tmpPath);
                    throw new InvalidDataException($"В файле контрольных сумм не найден корректный SHA-256 для '{asset.Name}'.");
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedSha))
            {
                if (!IsValidSha256Hex(expectedSha))
                {
                    TryDelete(tmpPath);
                    throw new InvalidDataException("Некорректный формат контрольной суммы SHA-256.");
                }

                string actualSha = await ComputeSha256Async(tmpPath, cancellationToken).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(
                        Encoding.ASCII.GetBytes(actualSha),
                        Encoding.ASCII.GetBytes(expectedSha.ToLowerInvariant())))
                {
                    TryDelete(tmpPath);
                    throw new InvalidDataException($"Ошибка проверки целостности SHA-256! Ожидалось: {expectedSha}, получено: {actualSha}.");
                }
            }

            // 3. Проверка соответствия размера, если размер известен
            if (asset.SizeBytes > 0 && new FileInfo(tmpPath).Length != asset.SizeBytes)
            {
                TryDelete(tmpPath);
                throw new InvalidDataException("Размер загруженного файла не совпадает с указанным в релизе GitHub.");
            }

            // Сохраняем текущий EXE для отката перед заменой
            UpdateCheckService.SaveCurrentExeForRollback(storageDirectory, currentVersion);
            File.Move(tmpPath, targetPath, overwrite: true);
            return targetPath;
        }
        catch
        {
            TryDelete(tmpPath);
            throw;
        }
    }

    public static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string? TryExtractSha256FromNotes(string? text, string? assetName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(assetName)) return null;

        string targetName = assetName.Trim();
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines)
        {
            if (!LineMatchesAssetName(line, targetName)) continue;
            var m = Sha256HexRegex().Match(line);
            if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
        }

        return null;
    }

    /// <summary>
    /// Формирует безопасный скрипт обновления, который ждёт закрытия PID, подменяет EXE (не затрагивая настройки/историю/профили) и перезапускает приложение.
    /// </summary>
    public static string PrepareSafeUpdateScript(
        string downloadedFilePath,
        string currentExePath,
        int currentPid,
        bool isPortableMode,
        string? scriptDirectory = null)
    {
        ValidateSafePathArgument(downloadedFilePath, nameof(downloadedFilePath));
        ValidateSafePathArgument(currentExePath, nameof(currentExePath));
        if (currentPid <= 0)
            throw new ArgumentOutOfRangeException(nameof(currentPid), "PID должен быть положительным числом.");

        string dir = string.IsNullOrWhiteSpace(scriptDirectory)
            ? Path.Combine(Path.GetTempPath(), "DeviceBatteryMonitor", "updates")
            : scriptDirectory;
        ValidateSafePathArgument(dir, nameof(scriptDirectory));

        string fullDir = Path.GetFullPath(dir);
        Directory.CreateDirectory(fullDir);
        string scriptPath = Path.Combine(fullDir, "apply_update.ps1");

        string restartArgs = isPortableMode ? "--portable" : string.Empty;
        string escSrc = EscapePowerShellSingleQuoted(Path.GetFullPath(downloadedFilePath));
        string escDst = EscapePowerShellSingleQuoted(Path.GetFullPath(currentExePath));
        string escArgs = EscapePowerShellSingleQuoted(restartArgs);

        // Скрипт не трогает %LocalAppData%\DeviceBatteryMonitor и папку Data\ — все настройки, профили и история сохраняются!
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$src = '{escSrc}'");
        sb.AppendLine($"$dst = '{escDst}'");
        sb.AppendLine($"$pidToWait = {currentPid}");
        sb.AppendLine($"$restartArgs = '{escArgs}'");
        sb.AppendLine("try { Wait-Process -Id $pidToWait -Timeout 20 -ErrorAction SilentlyContinue } catch {}");
        sb.AppendLine("Start-Sleep -Milliseconds 450");
        sb.AppendLine("$copied = $false");
        sb.AppendLine("for ($i = 0; $i -lt 10; $i++) {");
        sb.AppendLine("  try { Copy-Item -LiteralPath $src -Destination $dst -Force; $copied = $true; break } catch { Start-Sleep -Milliseconds 400 }");
        sb.AppendLine("}");
        sb.AppendLine("if (-not $copied) { throw 'Failed to replace application binary.' }");
        sb.AppendLine("if ($restartArgs) { Start-Process -FilePath $dst -ArgumentList $restartArgs } else { Start-Process -FilePath $dst }");
        sb.AppendLine("Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue");

        File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return scriptPath;
    }

    public static void LaunchPreparedUpdate(string downloadedFilePath, string currentExePath, bool isPortableMode)
    {
        ValidateSafePathArgument(downloadedFilePath, nameof(downloadedFilePath));
        ValidateSafePathArgument(currentExePath, nameof(currentExePath));

        string fullDownload = Path.GetFullPath(downloadedFilePath);
        if (!File.Exists(fullDownload))
            throw new FileNotFoundException("Файл обновления не найден.", fullDownload);

        bool isInstaller = fullDownload.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        bool isExe = fullDownload.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (!isInstaller && !isExe)
            throw new InvalidOperationException("Неподдерживаемый тип файла обновления: разрешены только .exe и .msi.");

        if (isInstaller)
        {
            Process.Start(new ProcessStartInfo(fullDownload) { UseShellExecute = true });
            return;
        }

        string script = PrepareSafeUpdateScript(fullDownload, currentExePath, Environment.ProcessId, isPortableMode);
        if (script.Contains('"') || ContainsControlChars(script))
            throw new InvalidOperationException("Небезопасный путь к скрипту обновления.");

        string sysPowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        string psExe = File.Exists(sysPowerShell) ? sysPowerShell : "powershell.exe";
        Process.Start(new ProcessStartInfo(psExe, $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    internal static string ResolveSafeDownloadPath(string directory, string? rawFileName, string fallbackFileName)
    {
        string fullDir = Path.GetFullPath(directory);
        if (string.IsNullOrWhiteSpace(rawFileName))
            throw new InvalidOperationException("Имя файла обновления не может быть пустым.");

        string candidate = rawFileName.Trim();
        if (!IsSafeFileName(candidate))
            throw new InvalidOperationException($"Небезопасное имя файла обновления: '{candidate}'.");

        string targetPath = Path.GetFullPath(Path.Combine(fullDir, candidate));
        EnsurePathInsideDirectory(targetPath, fullDir);
        return targetPath;
    }

    public static bool IsSafeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;
        if (fileName is "." or "..")
            return false;
        if (ContainsControlChars(fileName))
            return false;
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(':') || fileName.Contains('"'))
            return false;
        if (fileName.Contains("..", StringComparison.Ordinal))
            return false;
        if (fileName.EndsWith('.') || fileName.EndsWith(' '))
            return false;
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;

        int dotIndex = fileName.IndexOf('.');
        string stem = dotIndex >= 0 ? fileName[..dotIndex] : fileName;
        if (ReservedWindowsNames.Contains(stem))
            return false;

        return true;
    }

    internal static string EscapePowerShellSingleQuoted(string value) =>
        value
            .Replace("'", "''")
            .Replace("\u2018", "\u2018\u2018")
            .Replace("\u2019", "\u2019\u2019")
            .Replace("\u201A", "\u201A\u201A")
            .Replace("\u201B", "\u201B\u201B");

    private static string SanitizeVersionSegment(string? version)
    {
        if (string.IsNullOrWhiteSpace(version) || !SemVer.TryParse(version, out var parsed))
            throw new InvalidOperationException($"Некорректная версия релиза для пути загрузки: '{version}'.");

        string safe = parsed.ToString();
        if (!IsSafeFileName(safe))
            throw new InvalidOperationException($"Небезопасная версия релиза: '{version}'.");

        return safe;
    }

    private static void EnsurePathInsideDirectory(string fullPath, string fullBaseDirectory)
    {
        string normalizedBase = Path.TrimEndingDirectorySeparator(fullBaseDirectory) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Обнаружена попытка выхода пути за пределы разрешённого каталога (path traversal).");
    }

    private static void ValidateSafePathArgument(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Путь не может быть пустым.", paramName);
        if (ContainsControlChars(path) || path.Contains('"'))
            throw new ArgumentException("Путь содержит недопустимые управляющие символы или кавычки.", paramName);
        if (!Path.IsPathRooted(path))
            throw new ArgumentException("Путь должен быть абсолютным.", paramName);
    }

    private static bool ContainsControlChars(string value)
    {
        foreach (char c in value)
        {
            if (c < 0x20 || c == 0x7F)
                return true;
        }
        return false;
    }

    private static bool HasTraversalSegment(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (part == "..")
                return true;
        }
        return false;
    }

    private static bool IsValidSha256Hex(string value)
    {
        if (value.Length != 64)
            return false;
        foreach (char c in value)
        {
            if (!char.IsAsciiHexDigit(c))
                return false;
        }
        return true;
    }

    private static bool LineMatchesAssetName(string line, string assetName)
    {
        int idx = 0;
        while ((idx = line.IndexOf(assetName, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startOk = idx == 0 || char.IsWhiteSpace(line[idx - 1]) || line[idx - 1] is '*' or '/' or '\\' or '"' or '\'' or '`';
            int end = idx + assetName.Length;
            bool endOk = end == line.Length || char.IsWhiteSpace(line[end]) || line[end] is '"' or '\'' or '`' or ':' or ')' or ',';
            if (startOk && endOk)
                return true;
            idx = end;
        }
        return false;
    }

    private static string? SelectBestChecksumAssetUrl(List<(string Name, string Url)> checksumAssets, string? selectedAssetName)
    {
        if (checksumAssets.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(selectedAssetName))
        {
            var exact = checksumAssets.FirstOrDefault(c =>
                string.Equals(c.Name, selectedAssetName + ".sha256", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(c.Name, selectedAssetName + ".sha256.txt", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(exact.Url))
                return exact.Url;
        }

        var generic = checksumAssets.FirstOrDefault(c =>
            c.Name.Contains("checksums", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("sha256sums", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(generic.Url))
            return generic.Url;

        return checksumAssets.Count == 1 ? checksumAssets[0].Url : null;
    }

    private async Task<HttpResponseMessage> SendGetWithValidatedRedirectsAsync(
        string initialUrl,
        HttpCompletionOption completionOption,
        Func<string, bool> urlValidator,
        bool isApiRequest,
        CancellationToken cancellationToken)
    {
        string currentUrl = initialUrl;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!urlValidator(currentUrl))
                throw new InvalidOperationException("Запрос заблокирован: недоверенный HTTPS URL.");

            using var req = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "DeviceBatteryMonitor/2.0");
            if (isApiRequest)
                req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            var resp = await _http.SendAsync(req, completionOption, cancellationToken).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = resp.Headers.Location;
                resp.Dispose();
                if (location is null)
                    throw new InvalidOperationException("Сервер вернул редирект без заголовка Location.");

                var nextUri = location.IsAbsoluteUri ? location : new Uri(new Uri(currentUrl), location);
                currentUrl = nextUri.AbsoluteUri;
                continue;
            }

            return resp;
        }

        throw new InvalidOperationException("Превышено допустимое число перенаправлений при обращении к GitHub.");
    }

    private static OSPlatform DetectCurrentOs()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return OSPlatform.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return OSPlatform.Linux;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return OSPlatform.OSX;
        return OSPlatform.Windows;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
