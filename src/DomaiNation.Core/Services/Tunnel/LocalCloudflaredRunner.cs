using System.Diagnostics;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Logging;
using DomaiNation.Core.Services.Storage;

namespace DomaiNation.Core.Services.Tunnel;

/// <summary>
/// Pengelola proses cloudflared.exe lokal dengan auto-detect (./data/bin atau PATH)
/// dan streaming output secara real-time ke ActivityLogService.
/// </summary>
public sealed class LocalCloudflaredRunner : IDisposable
{
    private readonly PortablePaths _paths;
    private readonly ActivityLogService _logger;
    private readonly object _sync = new();

    private Process? _process;
    private string? _activeTunnelId;
    private string? _activeTunnelName;
    private string? _activeSecretToken;
    private string? _activeExecutablePath;
    private DateTimeOffset? _startedAt;

    public event EventHandler<LocalTunnelProcessStatus>? StatusChanged;

    public LocalCloudflaredRunner(PortablePaths paths, ActivityLogService logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public LocalTunnelProcessStatus GetStatus()
    {
        lock (_sync)
        {
            var running = false;
            int? pid = null;

            if (_process is not null)
            {
                try
                {
                    if (!_process.HasExited)
                    {
                        running = true;
                        pid = _process.Id;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
                {
                    running = false;
                }
            }

            return new LocalTunnelProcessStatus
            {
                IsRunning = running,
                TunnelId = running ? _activeTunnelId : null,
                TunnelName = running ? _activeTunnelName : null,
                ProcessId = pid,
                ExecutablePath = _activeExecutablePath,
                StartedAt = running ? _startedAt : null
            };
        }
    }

    /// <summary>
    /// Mencari lokasi cloudflared.exe pada custom path, folder portabel ./data/bin, PATH sistem, atau Program Files.
    /// </summary>
    public string? DetectCloudflaredPath(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        if (File.Exists(_paths.PortableCloudflaredPath))
        {
            return _paths.PortableCloudflaredPath;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var segment in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(segment.Trim(), "cloudflared.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Abaikan entry PATH yang tidak valid
            }
        }

        var pfCandidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "cloudflared", "cloudflared.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "cloudflared", "cloudflared.exe")
        };

        return pfCandidates.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Membangun ProcessStartInfo untuk cloudflared dengan token dikirim via environment variable
    /// TUNNEL_TOKEN agar tidak terekspos di daftar command-line Windows (WMI/Task Manager).
    /// </summary>
    internal static ProcessStartInfo BuildStartInfo(string exePath, string tunnelToken)
    {
        var cleanToken = tunnelToken.Trim();
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        psi.ArgumentList.Add("tunnel");
        psi.ArgumentList.Add("--no-autoupdate");
        psi.ArgumentList.Add("run");
        psi.Environment["TUNNEL_TOKEN"] = cleanToken;

        return psi;
    }

    public void StartTunnel(string tunnelId, string tunnelName, string tunnelToken, string? configuredPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tunnelToken);

        var exePath = DetectCloudflaredPath(configuredPath);
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new FileNotFoundException(
                "cloudflared.exe was not found. Place cloudflared.exe in ./data/bin/ or configure its path in Settings.");
        }

        StopTunnel();

        var cleanToken = tunnelToken.Trim();
        var tunnelNameSnapshot = tunnelName;
        var psi = BuildStartInfo(exePath, cleanToken);

        var proc = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };

        proc.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                _logger.Cmd("cloudflared", e.Data, cleanToken);
            }
        };

        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                var lvl = e.Data.Contains("ERR", StringComparison.OrdinalIgnoreCase)
                    ? ActivityLogLevel.Error
                    : ActivityLogLevel.Cmd;
                _logger.Write(lvl, "cloudflared", e.Data, cleanToken);
            }
        };

        proc.Exited += (_, _) =>
        {
            bool wasActive;
            lock (_sync)
            {
                wasActive = ReferenceEquals(_process, proc);
                if (wasActive)
                {
                    _process = null;
                    _activeTunnelId = null;
                    _activeTunnelName = null;
                    _activeSecretToken = null;
                    _startedAt = null;
                }
            }

            if (!wasActive)
            {
                // Proses sudah dihentikan secara sengaja melalui StopTunnel()
                return;
            }

            var exitCodeText = "unknown";
            try
            {
                exitCodeText = proc.ExitCode.ToString();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
                // Abaikan jika handle proses sudah di-dispose
            }

            _logger.Warn("cloudflared", $"Local cloudflared process for '{tunnelNameSnapshot}' exited (code {exitCodeText}).", cleanToken);
            RaiseStatusChanged();

            try
            {
                proc.Dispose();
            }
            catch
            {
                // Abaikan error cleanup dispose
            }
        };

        try
        {
            if (!proc.Start())
            {
                proc.Dispose();
                throw new InvalidOperationException("Failed to start cloudflared process.");
            }
        }
        catch
        {
            proc.Dispose();
            throw;
        }

        lock (_sync)
        {
            _activeTunnelId = tunnelId;
            _activeTunnelName = tunnelNameSnapshot;
            _activeSecretToken = cleanToken;
            _activeExecutablePath = exePath;
            _startedAt = DateTimeOffset.Now;
            _process = proc;
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        _logger.Ok("cloudflared", $"Started local tunnel '{tunnelNameSnapshot}' (PID {proc.Id}) via {Path.GetFileName(exePath)}.", cleanToken);
        RaiseStatusChanged();
    }

    public void StopTunnel()
    {
        Process? procToStop;
        string? name;

        lock (_sync)
        {
            procToStop = _process;
            name = _activeTunnelName;
            _process = null;
            _activeTunnelId = null;
            _activeTunnelName = null;
            _activeSecretToken = null;
            _startedAt = null;
        }

        if (procToStop is not null)
        {
            try
            {
                procToStop.EnableRaisingEvents = false;
                if (!procToStop.HasExited)
                {
                    procToStop.Kill(entireProcessTree: true);
                    procToStop.WaitForExit(3000);
                    _logger.Info("cloudflared", $"Stopped local cloudflared tunnel '{name}'.");
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
                // Proses sudah selesai atau di-dispose
            }
            catch (Exception ex)
            {
                _logger.Warn("cloudflared", $"Could not cleanly stop cloudflared: {ex.Message}");
            }
            finally
            {
                procToStop.Dispose();
            }

            RaiseStatusChanged();
        }
    }

    private void RaiseStatusChanged()
    {
        StatusChanged?.Invoke(this, GetStatus());
    }

    public void Dispose()
    {
        StopTunnel();
    }
}
