using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Logging;
using DomaiNation.Core.Services.Storage;

namespace DomaiNation.Core.Services.Update;

/// <summary>
/// Layanan pemeriksa rilis GitHub (aozora-kenzu/DomaiNation) dengan verifikasi checksum SHA-256
/// dan penerapan pembaruan otomatis portabel.
/// </summary>
public sealed class GitHubUpdateService
{
    public const string RepoOwner = "aozora-kenzu";
    public const string RepoName = "DomaiNation";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private readonly HttpClient _http;
    private readonly PortablePaths _paths;
    private readonly ActivityLogService? _logger;
    private readonly string _userAgentVersion;

    public GitHubUpdateService(HttpClient httpClient, PortablePaths paths, ActivityLogService? logger = null)
    {
        _http = httpClient;
        _paths = paths;
        _logger = logger;

        var ver = Assembly.GetEntryAssembly()?.GetName().Version
                  ?? Assembly.GetExecutingAssembly().GetName().Version;
        _userAgentVersion = ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0";
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(string currentVersion, CancellationToken ct = default)
    {
        var result = new UpdateCheckResult
        {
            CurrentVersion = NormalizeVersion(currentVersion),
            LatestVersion = NormalizeVersion(currentVersion)
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("DomaiNation", result.CurrentVersion));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                result.ErrorMessage = $"GitHub API returned HTTP {(int)resp.StatusCode}.";
                return result;
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            var latestVer = NormalizeVersion(tag);
            result.ReleaseTag = tag;
            result.LatestVersion = latestVer;
            result.ReleaseUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() : null;
            result.ReleaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;
            result.IsUpdateAvailable = IsNewerVersion(latestVer, result.CurrentVersion);

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                string? exeUrl = null, exeName = null, exeShaUrl = null;
                string? zipUrl = null, zipName = null, zipShaUrl = null;

                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                    var dl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (string.IsNullOrWhiteSpace(dl)) continue;

                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exeUrl = dl;
                        exeName = name;
                    }
                    else if (name.EndsWith(".exe.sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        exeShaUrl = dl;
                    }
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        zipUrl = dl;
                        zipName = name;
                    }
                    else if (name.EndsWith(".zip.sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        zipShaUrl = dl;
                    }
                }

                // Prioritaskan pasangan .exe + .exe.sha256, lalu .zip + .zip.sha256 agar tidak memilih aset tanpa checksum
                if (!string.IsNullOrWhiteSpace(exeUrl) && !string.IsNullOrWhiteSpace(exeShaUrl))
                {
                    result.AssetDownloadUrl = exeUrl;
                    result.AssetFileName = exeName;
                    result.Sha256DownloadUrl = exeShaUrl;
                }
                else if (!string.IsNullOrWhiteSpace(zipUrl) && !string.IsNullOrWhiteSpace(zipShaUrl))
                {
                    result.AssetDownloadUrl = zipUrl;
                    result.AssetFileName = zipName;
                    result.Sha256DownloadUrl = zipShaUrl;
                }
                else if (!string.IsNullOrWhiteSpace(exeUrl))
                {
                    result.AssetDownloadUrl = exeUrl;
                    result.AssetFileName = exeName;
                    result.Sha256DownloadUrl = exeShaUrl;
                }
                else if (!string.IsNullOrWhiteSpace(zipUrl))
                {
                    result.AssetDownloadUrl = zipUrl;
                    result.AssetFileName = zipName;
                    result.Sha256DownloadUrl = zipShaUrl;
                }
            }

            _logger?.Info("Updater", result.IsUpdateAvailable
                ? $"Update available: v{result.CurrentVersion} -> v{result.LatestVersion}."
                : $"Application is up to date (v{result.CurrentVersion}).");
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex.Message;
            _logger?.Warn("Updater", $"Update check failed: {ex.Message}");
        }

        return result;
    }

    public async Task<string> DownloadAndVerifyUpdateAsync(
        UpdateCheckResult release,
        IProgress<UpdateProgressInfo>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.AssetDownloadUrl) || string.IsNullOrWhiteSpace(release.AssetFileName))
        {
            throw new InvalidOperationException("No downloadable portable asset was found in this GitHub release.");
        }

        if (string.IsNullOrWhiteSpace(release.Sha256DownloadUrl))
        {
            throw new InvalidOperationException("SHA-256 checksum asset is missing from this release; refusing unverified update.");
        }

        // Sanitasi nama file aset dan versi untuk mencegah path traversal
        var safeFileName = Path.GetFileName(release.AssetFileName);
        if (string.IsNullOrWhiteSpace(safeFileName) ||
            safeFileName != release.AssetFileName ||
            safeFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException($"Invalid release asset filename: '{release.AssetFileName}'.");
        }

        var safeVersion = NormalizeVersion(release.LatestVersion);
        _paths.EnsureDirectories();
        var stagingDir = Path.Combine(_paths.UpdatesDirectory, $"v{safeVersion}");
        Directory.CreateDirectory(stagingDir);

        var targetAssetPath = Path.Combine(stagingDir, safeFileName);
        var partAssetPath = targetAssetPath + ".part";

        progress?.Report(new UpdateProgressInfo { Stage = "Fetching SHA-256 checksum...", Percent = 5 });
        var expectedHashText = await DownloadStringAsync(release.Sha256DownloadUrl, ct).ConfigureAwait(false);
        var expectedHash = ParseSha256Hash(expectedHashText);
        if (string.IsNullOrWhiteSpace(expectedHash))
        {
            throw new InvalidOperationException("Downloaded .sha256 file did not contain a valid SHA-256 hash.");
        }

        progress?.Report(new UpdateProgressInfo { Stage = $"Downloading {safeFileName}...", Percent = 15 });
        try
        {
            await DownloadFileAsync(release.AssetDownloadUrl, partAssetPath, progress, ct).ConfigureAwait(false);
            File.Move(partAssetPath, targetAssetPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(partAssetPath)) File.Delete(partAssetPath); } catch { }
            throw;
        }

        progress?.Report(new UpdateProgressInfo { Stage = "Verifying SHA-256 integrity...", Percent = 92 });
        var actualHash = await ComputeFileSha256Async(targetAssetPath, ct).ConfigureAwait(false);
        if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(targetAssetPath); } catch { }
            throw new InvalidOperationException(
                $"SHA-256 verification failed! Expected {expectedHash[..12]}..., got {actualHash[..12]}....");
        }

        string stagedExePath = targetAssetPath;
        if (targetAssetPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new UpdateProgressInfo { Stage = "Extracting portable package...", Percent = 96 });
            var extractDir = Path.Combine(stagingDir, "extracted");
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
            ZipFile.ExtractToDirectory(targetAssetPath, extractDir);

            stagedExePath = Directory.GetFiles(extractDir, "DomaiNation.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new FileNotFoundException("DomaiNation.exe was not found inside the downloaded archive.");
        }

        _logger?.Ok("Updater", $"Verified SHA-256 ({actualHash[..16]}...) for {safeFileName}.");
        progress?.Report(new UpdateProgressInfo { Stage = "Update verified and ready to apply.", Percent = 100 });
        return stagedExePath;
    }

    /// <summary>
    /// Menjadwalkan penggantian binary DomaiNation.exe setelah proses saat ini keluar, lalu me-restart aplikasi.
    /// </summary>
    public void LaunchSelfReplaceAndRestart(string stagedExePath)
    {
        var currentExe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Unable to determine current executable path.");

        var exeName = Path.GetFileName(currentExe);
        if (string.Equals(exeName, "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Self-update cannot replace dotnet.exe while running in development host mode. Run the published DomaiNation.exe binary instead.");
        }

        var currentPid = Environment.ProcessId;
        var scriptPath = Path.Combine(_paths.UpdatesDirectory, "apply-update.ps1");

        var sb = new StringBuilder();
        sb.AppendLine("param([int]$OldPid, [string]$SourceExe, [string]$TargetExe)");
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine("for ($i = 0; $i -lt 60; $i++) {");
        sb.AppendLine("    if (-not (Get-Process -Id $OldPid -ErrorAction SilentlyContinue)) { break }");
        sb.AppendLine("    Start-Sleep -Milliseconds 250");
        sb.AppendLine("}");
        sb.AppendLine("Start-Sleep -Milliseconds 300");
        sb.AppendLine("$copied = $false");
        sb.AppendLine("for ($attempt = 0; $attempt -lt 15; $attempt++) {");
        sb.AppendLine("    try {");
        sb.AppendLine("        Copy-Item -Force -Path $SourceExe -Destination $TargetExe");
        sb.AppendLine("        $copied = $true");
        sb.AppendLine("        break");
        sb.AppendLine("    } catch {");
        sb.AppendLine("        Start-Sleep -Milliseconds 300");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine("if ($copied) {");
        sb.AppendLine("    Start-Process -FilePath $TargetExe");
        sb.AppendLine("}");

        File.WriteAllText(scriptPath, sb.ToString(), Encoding.ASCII);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        psi.ArgumentList.Add("-OldPid");
        psi.ArgumentList.Add(currentPid.ToString());
        psi.ArgumentList.Add("-SourceExe");
        psi.ArgumentList.Add(stagedExePath);
        psi.ArgumentList.Add("-TargetExe");
        psi.ArgumentList.Add(currentExe);

        Process.Start(psi);
    }

    public static string NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        var clean = raw.Trim().TrimStart('v', 'V');
        var dashIdx = clean.IndexOf('-');
        if (dashIdx > 0) clean = clean[..dashIdx];
        var plusIdx = clean.IndexOf('+');
        if (plusIdx > 0) clean = clean[..plusIdx];
        return clean;
    }

    public static bool IsNewerVersion(string candidate, string current)
    {
        if (Version.TryParse(NormalizeVersion(candidate), out var cVer) &&
            Version.TryParse(NormalizeVersion(current), out var curVer))
        {
            return cVer > curVer;
        }

        return false;
    }

    public static string? ParseSha256Hash(string? shaFileContent)
    {
        if (string.IsNullOrWhiteSpace(shaFileContent)) return null;
        var firstToken = shaFileContent
            .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();

        if (firstToken is null || firstToken.Length != 64) return null;
        return firstToken.All(Uri.IsHexDigit) ? firstToken.ToLowerInvariant() : null;
    }

    public static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken ct = default)
    {
        await using var fs = File.OpenRead(filePath);
        var hashBytes = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hashBytes);
    }

    private async Task<string> DownloadStringAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("DomaiNation", _userAgentVersion));
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private async Task DownloadFileAsync(string url, string destinationPath, IProgress<UpdateProgressInfo>? progress, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("DomaiNation", _userAgentVersion));
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fs = File.Create(destinationPath);

        var buffer = new byte[81920];
        long downloaded = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            downloaded += read;
            if (totalBytes > 0)
            {
                var pct = 15.0 + (75.0 * downloaded / totalBytes);
                progress?.Report(new UpdateProgressInfo { Stage = "Downloading update...", Percent = pct });
            }
        }
    }
}
