using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Security;
using DomaiNation.Core.Services.Storage;

namespace DomaiNation.Core.Services.Logging;

/// <summary>
/// Pencatat log aktivitas lokal & output cloudflared yang aman dari kebocoran token.
/// </summary>
public sealed class ActivityLogService
{
    private const int MaxEntries = 1000;
    private const long MaxLogFileBytes = 5 * 1024 * 1024; // Rotasi otomatis saat log > 5 MB
    private readonly object _sync = new();
    private readonly List<ActivityLogEntry> _entries = [];
    private readonly PortablePaths _paths;

    public event EventHandler<ActivityLogEntry>? EntryAdded;
    public event EventHandler? LogsCleared;

    public ActivityLogService(PortablePaths paths)
    {
        _paths = paths;
        _paths.EnsureDirectories();
    }

    public IReadOnlyList<ActivityLogEntry> GetSnapshot()
    {
        lock (_sync)
        {
            return _entries.ToList();
        }
    }

    public void Info(string source, string message, string? knownSecret = null)
        => Write(ActivityLogLevel.Info, source, message, knownSecret);

    public void Ok(string source, string message, string? knownSecret = null)
        => Write(ActivityLogLevel.Ok, source, message, knownSecret);

    public void Warn(string source, string message, string? knownSecret = null)
        => Write(ActivityLogLevel.Warn, source, message, knownSecret);

    public void Error(string source, string message, string? knownSecret = null)
        => Write(ActivityLogLevel.Error, source, message, knownSecret);

    public void Cmd(string source, string message, string? knownSecret = null)
        => Write(ActivityLogLevel.Cmd, source, message, knownSecret);

    public void Write(ActivityLogLevel level, string source, string message, string? knownSecret = null)
    {
        var safeMessage = SecretMasker.SanitizeLogText(message, knownSecret);
        var entry = new ActivityLogEntry
        {
            Timestamp = DateTimeOffset.Now,
            Level = level,
            Source = string.IsNullOrWhiteSpace(source) ? "App" : source,
            Message = safeMessage
        };

        lock (_sync)
        {
            _entries.Add(entry);
            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveAt(0);
            }

            try
            {
                RotateLogFileIfNeeded();
                File.AppendAllText(_paths.MainLogFilePath, $"{entry.Timestamp:yyyy-MM-dd HH:mm:ss} [{entry.LevelTag,-5}] [{entry.Source}] {entry.Message}{Environment.NewLine}");
            }
            catch
            {
                // Abaikan error I/O minor saat menulis file log
            }
        }

        EntryAdded?.Invoke(this, entry);
    }

    private void RotateLogFileIfNeeded()
    {
        if (!File.Exists(_paths.MainLogFilePath))
        {
            return;
        }

        var info = new FileInfo(_paths.MainLogFilePath);
        if (info.Length >= MaxLogFileBytes)
        {
            var backupPath = _paths.MainLogFilePath + ".1";
            File.Move(_paths.MainLogFilePath, backupPath, overwrite: true);
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }

        LogsCleared?.Invoke(this, EventArgs.Empty);
    }
}
