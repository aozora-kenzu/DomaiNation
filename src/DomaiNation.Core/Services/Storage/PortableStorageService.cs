using System.Text.Json;
using DomaiNation.Core.Models;

namespace DomaiNation.Core.Services.Storage;

/// <summary>
/// Layanan penyimpanan JSON atomik pada folder portabel ./data/.
/// </summary>
public sealed class PortableStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public PortablePaths Paths { get; }

    public PortableStorageService(PortablePaths? paths = null)
    {
        Paths = paths ?? new PortablePaths();
        Paths.EnsureDirectories();
    }

    public Task<AccountsStoreFile> LoadAccountsAsync(CancellationToken ct = default)
        => LoadJsonAsync(Paths.AccountsFilePath, () => new AccountsStoreFile(), ct);

    public Task SaveAccountsAsync(AccountsStoreFile store, CancellationToken ct = default)
        => SaveJsonAsync(Paths.AccountsFilePath, store, ct);

    public Task<ZonesCacheFile> LoadZonesCacheAsync(CancellationToken ct = default)
        => LoadJsonAsync(Paths.ZonesCacheFilePath, () => new ZonesCacheFile(), ct);

    public Task SaveZonesCacheAsync(ZonesCacheFile cache, CancellationToken ct = default)
        => SaveJsonAsync(Paths.ZonesCacheFilePath, cache, ct);

    public Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default)
        => LoadJsonAsync(Paths.SettingsFilePath, () => new AppSettings(), ct);

    public Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
        => SaveJsonAsync(Paths.SettingsFilePath, settings, ct);

    public Task<WindowStateData> LoadWindowStateAsync(CancellationToken ct = default)
        => LoadJsonAsync(Paths.WindowStateFilePath, () => new WindowStateData(), ct);

    public Task SaveWindowStateAsync(WindowStateData state, CancellationToken ct = default)
        => SaveJsonAsync(Paths.WindowStateFilePath, state, ct);

    public WindowStateData LoadWindowStateSync()
    {
        _ioLock.Wait();
        try
        {
            if (!File.Exists(Paths.WindowStateFilePath))
            {
                return new WindowStateData();
            }

            var json = File.ReadAllText(Paths.WindowStateFilePath);
            return JsonSerializer.Deserialize<WindowStateData>(json, JsonOptions) ?? new WindowStateData();
        }
        catch
        {
            return new WindowStateData();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void SaveWindowStateSync(WindowStateData state)
    {
        _ioLock.Wait();
        try
        {
            Paths.EnsureDirectories();
            var json = JsonSerializer.Serialize(state, JsonOptions);
            var tmp = Paths.WindowStateFilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, Paths.WindowStateFilePath, overwrite: true);
        }
        catch
        {
            // Hindari menggagalkan penutupan aplikasi jika file state sedang terkunci
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<T> LoadJsonAsync<T>(string filePath, Func<T> factory, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(filePath))
            {
                return factory();
            }

            await using var fs = File.OpenRead(filePath);
            var data = await JsonSerializer.DeserializeAsync<T>(fs, JsonOptions, ct).ConfigureAwait(false);
            return data ?? factory();
        }
        catch
        {
            return factory();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task SaveJsonAsync<T>(string filePath, T payload, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Paths.EnsureDirectories();
            var tmpPath = filePath + ".tmp";
            var json = JsonSerializer.Serialize(payload, JsonOptions);
            await File.WriteAllTextAsync(tmpPath, json, ct).ConfigureAwait(false);
            File.Move(tmpPath, filePath, overwrite: true);
        }
        finally
        {
            _ioLock.Release();
        }
    }
}
