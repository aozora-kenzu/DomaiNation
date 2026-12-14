using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Storage;
using Xunit;

namespace DomaiNation.Core.Tests;

public sealed class PortableStorageTests : IDisposable
{
    private readonly string _tempRoot;

    public PortableStorageTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "DomaiNation.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void PortablePaths_UsesLocalDataFolderUnderBaseDirectory()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();

        Assert.Equal(Path.Combine(_tempRoot, "data"), paths.DataDirectory);
        Assert.True(Directory.Exists(paths.DataDirectory));
        Assert.True(Directory.Exists(paths.LogsDirectory));
        Assert.True(Directory.Exists(paths.BinDirectory));
        Assert.True(Directory.Exists(paths.UpdatesDirectory));
    }

    [Fact]
    public async Task SaveAndLoadAccounts_PersistsEncryptedRecordsAtomically()
    {
        var storage = new PortableStorageService(new PortablePaths(_tempRoot));
        var store = new AccountsStoreFile
        {
            ActiveAccountId = "acc-1",
            Accounts =
            [
                new CloudflareAccountRecord
                {
                    Id = "acc-1",
                    Label = "Production",
                    BadgeColor = "#4c8bf5",
                    EncryptedTokenBase64 = "ZW5jcnlwdGVk",
                    TokenHint = "cf_••••••••••••a1b2",
                    Status = "active",
                    ZoneCount = 4
                }
            ]
        };

        await storage.SaveAccountsAsync(store);
        var loaded = await storage.LoadAccountsAsync();

        Assert.Equal("acc-1", loaded.ActiveAccountId);
        Assert.Single(loaded.Accounts);
        Assert.Equal("Production", loaded.Accounts[0].Label);
        Assert.Equal(4, loaded.Accounts[0].ZoneCount);
    }

    [Fact]
    public void SaveAndLoadWindowStateSync_PreservesMaximizedFlagAndLayoutFlags()
    {
        var storage = new PortableStorageService(new PortablePaths(_tempRoot));
        var state = new WindowStateData
        {
            Width = 1440,
            Height = 900,
            X = 120,
            Y = 80,
            IsMaximized = true,
            SidebarCollapsed = true,
            InspectorVisible = true,
            LogDrawerVisible = true,
            TreeWorkspaceExpanded = true,
            TreeActiveDomainExpanded = false,
            TreeSystemExpanded = true
        };

        storage.SaveWindowStateSync(state);
        var loaded = storage.LoadWindowStateSync();

        Assert.True(loaded.IsMaximized);
        Assert.True(loaded.SidebarCollapsed);
        Assert.True(loaded.InspectorVisible);
        Assert.True(loaded.LogDrawerVisible);
        Assert.False(loaded.TreeActiveDomainExpanded);
        Assert.Equal(1440, loaded.Width);
        Assert.Equal(120, loaded.X);
    }

    [Fact]
    public async Task SaveSettingsAsync_PersistsClearedLastSelectedZoneId()
    {
        var storage = new PortableStorageService(new PortablePaths(_tempRoot));
        await storage.SaveSettingsAsync(new AppSettings { LastSelectedZoneId = "zone-123" });

        var updated = await storage.LoadSettingsAsync();
        Assert.Equal("zone-123", updated.LastSelectedZoneId);

        updated.LastSelectedZoneId = null;
        await storage.SaveSettingsAsync(updated);

        var reloaded = await storage.LoadSettingsAsync();
        Assert.Null(reloaded.LastSelectedZoneId);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Abaikan error cleanup di temp
        }
    }
}
