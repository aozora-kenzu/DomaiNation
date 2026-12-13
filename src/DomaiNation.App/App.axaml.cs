using System.Net;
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
    private HttpClient? _sharedHttpClient;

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

            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(15)
            };

            _sharedHttpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            _sharedHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("DomaiNation/1.0.0 (+https://github.com/aozora-kenzu/DomaiNation)");

            var cfClient = new CloudflareApiClient(_sharedHttpClient, logger);
            var dnsDiag = new DnsPropagationService(_sharedHttpClient, logger);
            _cloudflaredRunner = new LocalCloudflaredRunner(paths, logger);
            var updater = new GitHubUpdateService(_sharedHttpClient, paths, logger);

            var vm = new MainWindowViewModel(storage, logger, protector, cfClient, dnsDiag, _cloudflaredRunner, updater);
            var window = new MainWindow(vm, storage);

            desktop.MainWindow = window;
            desktop.ShutdownRequested += (_, _) =>
            {
                _cloudflaredRunner?.Dispose();
                _sharedHttpClient?.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
