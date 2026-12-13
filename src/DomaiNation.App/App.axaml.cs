using System.Net;
using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DomaiNation.App.ViewModels;
using DomaiNation.App.Views;
using DomaiNation.Core.Services.Cloudflare;
using DomaiNation.Core.Services.Diagnostics;
using DomaiNation.Core.Services.Logging;
using DomaiNation.Core.Services.Security;
using DomaiNation.Core.Services.Storage;
using DomaiNation.Core.Services.Tunnel;
using DomaiNation.Core.Services.Update;

namespace DomaiNation.App;

public sealed class App : Application
{
    private LocalCloudflaredRunner? _cloudflaredRunner;
    private HttpClient? _apiHttpClient;
    private HttpClient? _updaterHttpClient;
    private MainWindowViewModel? _mainViewModel;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new PortablePaths();
            paths.EnsureDirectories();

            var storage = new PortableStorageService(paths);
            var logger = new ActivityLogService(paths);
            var protector = new DpapiTokenProtector();

            var ver = Assembly.GetExecutingAssembly().GetName().Version;
            var appVer = ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0";
            var userAgent = $"DomaiNation/{appVer} (+https://github.com/aozora-kenzu/DomaiNation)";

            var apiHandler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(15)
            };

            // Gunakan Timeout tak terbatas di level HttpClient agar timeout per-request mengikuti AppSettings.ApiTimeoutSeconds
            _apiHttpClient = new HttpClient(apiHandler)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            _apiHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

            // HttpClient khusus updater dengan timeout panjang (10 menit) agar unduhan binary portable tidak gagal timeout
            var updaterHandler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(20)
            };
            _updaterHttpClient = new HttpClient(updaterHandler)
            {
                Timeout = TimeSpan.FromMinutes(10)
            };
            _updaterHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);

            var apiBaseOverride = Environment.GetEnvironmentVariable("DOMAINATION_CF_API_BASE");
            var cfClient = new CloudflareApiClient(_apiHttpClient, logger, apiBaseOverride);
            var dnsDiag = new DnsPropagationService(_apiHttpClient, logger);
            _cloudflaredRunner = new LocalCloudflaredRunner(paths, logger);
            var updater = new GitHubUpdateService(_updaterHttpClient, paths, logger);

            _mainViewModel = new MainWindowViewModel(storage, logger, protector, cfClient, dnsDiag, _cloudflaredRunner, updater);
            var window = new MainWindow(_mainViewModel, storage);

            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) =>
            {
                _mainViewModel?.Dispose();
                _cloudflaredRunner?.Dispose();
                _apiHttpClient?.Dispose();
                _updaterHttpClient?.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
