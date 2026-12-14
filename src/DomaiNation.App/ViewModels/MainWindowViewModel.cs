using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Cloudflare;
using DomaiNation.Core.Services.Diagnostics;
using DomaiNation.Core.Services.Logging;
using DomaiNation.Core.Services.Security;
using DomaiNation.Core.Services.Storage;
using DomaiNation.Core.Services.Tunnel;
using DomaiNation.Core.Services.Update;

namespace DomaiNation.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly PortableStorageService _storage;
    private readonly ActivityLogService _logger;
    private readonly ITokenProtector _protector;
    private readonly ICloudflareApiClient _cf;
    private readonly DnsPropagationService _dnsDiag;
    private readonly LocalCloudflaredRunner _cloudflaredRunner;
    private readonly GitHubUpdateService _updater;

    private readonly Dictionary<string, List<DnsRecordInfo>> _dnsCacheByZone = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ActivityLogEntry> _allLogs = [];
    private CancellationTokenSource? _autoRefreshCts;
    private CancellationTokenSource? _pageLoadCts;
    private CancellationTokenSource? _tokenRevealCts;
    private int _activeBusyCount;
    private bool _isInitialized;
    private bool _suppressSelectionPersistence;
    private string? _lastActiveZoneId;
    private string? _redirectRulesLoadedZoneId;
    private bool _disposed;

    // Delegate opsional dari MainWindow untuk interaksi platform (Clipboard, File Save/Open, Close)
    public Func<string, Task>? CopyToClipboardAsync { get; set; }
    public Func<string, string, string, Task<string?>>? SaveTextFileDialogAsync { get; set; }
    public Func<string, Task<string?>>? OpenTextFileDialogAsync { get; set; }
    public Func<Task<string?>>? BrowseExeDialogAsync { get; set; }
    public Action? RequestApplicationShutdown { get; set; }
    public Action? ResetMainScroll { get; set; }

    public string AppVersion { get; }
    public string PortableDataDirectory => _storage.Paths.DataDirectory;

    // ==================== SHELL & NAVIGATION STATE ====================

    [ObservableProperty] private AppRoute _currentRoute = AppRoute.Overview;
    [ObservableProperty] private bool _sidebarCollapsed;
    [ObservableProperty] private bool _treeWorkspaceExpanded = true;
    [ObservableProperty] private bool _treeActiveDomainExpanded = true;
    [ObservableProperty] private bool _treeSystemExpanded = true;
    [ObservableProperty] private bool _inspectorVisible;
    [ObservableProperty] private bool _logDrawerVisible;
    [ObservableProperty] private bool _isMaximized;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyStatusText = string.Empty;
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _showProgressStrip;

    // Breadcrumb & Active Account Switcher
    [ObservableProperty] private string _breadcrumbGroup = string.Empty;
    [ObservableProperty] private string _breadcrumbDomain = string.Empty;
    [ObservableProperty] private string _breadcrumbCurrent = "Overview";

    public ObservableCollection<AccountFilterOption> AccountSwitcherItems { get; } = [];
    public ObservableCollection<AccountFilterOption> SelectableAccounts { get; } = [];
    [ObservableProperty] private AccountFilterOption? _selectedGlobalAccount;

    // Custom Searchable Domain Picker (gaya DomaiNation-Desktop)
    [ObservableProperty] private bool _isDomainPickerOpen;
    [ObservableProperty] private string _domainPickerQuery = string.Empty;
    public ObservableCollection<ZoneInfo> FilteredDomainPickerZones { get; } = [];

    // Active Domain (Zone)
    [ObservableProperty] private ZoneInfo? _activeZone;
    public bool HasActiveZone => ActiveZone is not null;

    // Command Palette (Ctrl+K)
    [ObservableProperty] private bool _isCommandPaletteOpen;
    [ObservableProperty] private string _commandPaletteQuery = string.Empty;
    public ObservableCollection<CommandPaletteItem> CommandPaletteItems { get; } = [];

    // Toasts (Top-Center Compact Stack)
    public ObservableCollection<ToastMessage> Toasts { get; } = [];

    // Inspector Panel Kontekstual
    [ObservableProperty] private string _inspectorTitle = "Inspector";
    [ObservableProperty] private string _inspectorSubtitle = "Select an item to inspect details";
    [ObservableProperty] private string _inspectorBadgeText = string.Empty;
    [ObservableProperty] private string _inspectorBadgeStatus = "neutral";
    public ObservableCollection<InspectorField> InspectorFields { get; } = [];

    // ==================== CORE DATA COLLECTIONS ====================

    public ObservableCollection<CloudflareAccountRecord> Accounts { get; } = [];
    public ObservableCollection<ZoneInfo> AllZones { get; } = [];
    public ObservableCollection<ZoneInfo> FilteredDomains { get; } = [];
    public ObservableCollection<ActivityLogEntry> RecentLogs { get; } = [];
    public ObservableCollection<ActivityLogEntry> LiveLogs { get; } = [];
    public ObservableCollection<ActivityLogEntry> FilteredLogs { get; } = [];

    // KPI Overview
    [ObservableProperty] private int _totalAccountsCount;
    [ObservableProperty] private int _activeAccountsCount;
    [ObservableProperty] private int _totalZonesCount;
    [ObservableProperty] private int _activeZonesCount;
    [ObservableProperty] private int _pendingZonesCount;
    [ObservableProperty] private int _devModeZonesCount;
    [ObservableProperty] private int _cachedDnsRecordsCount;
    [ObservableProperty] private int _activeTunnelsCount;

    // Domains Page Filters
    [ObservableProperty] private string _domainsSearchQuery = string.Empty;
    [ObservableProperty] private AccountFilterOption? _domainsAccountFilter;
    [ObservableProperty] private string _domainsStatusFilter = "ALL";
    public static string[] DomainStatusFilters => ["ALL", "active", "pending", "moved"];

    // Domain Summary Page
    [ObservableProperty] private ZoneSummaryInfo? _activeZoneSummary;

    // DNS Page
    public ObservableCollection<DnsRecordInfo> FilteredDnsRecords { get; } = [];
    private List<DnsRecordInfo> _currentZoneDnsRecords = [];
    [ObservableProperty] private string _dnsSearchQuery = string.Empty;
    [ObservableProperty] private string _dnsTypeFilter = "ALL";
    [ObservableProperty] private int _currentZoneDnsTotal;
    public static string[] DnsFilterTypes => ["ALL", "A", "AAAA", "CNAME", "TXT", "MX", "SRV", "NS", "CAA", "PTR", "HTTPS", "SVCB"];

    // SSL Page
    [ObservableProperty] private SslSettingsInfo? _activeSslSettings;
    public static string[] MinTlsVersions => ["1.0", "1.1", "1.2", "1.3"];

    // Caching Page
    [ObservableProperty] private CachingSettingsInfo? _activeCachingSettings;
    [ObservableProperty] private string _purgeCustomUrlsText = string.Empty;

    // Security Page
    [ObservableProperty] private SecuritySettingsInfo? _activeSecuritySettings;
    public ObservableCollection<IpAccessRuleInfo> IpAccessRules { get; } = [];
    public static string[] SecurityLevels => ["off", "essentially_off", "low", "medium", "high", "under_attack"];

    // Rules & Redirects + DNS Propagation Diagnostics Page
    public ObservableCollection<RedirectRuleInfo> RedirectRules { get; } = [];
    [ObservableProperty] private string _rulesActiveTab = "redirects"; // redirects | diagnostics
    [ObservableProperty] private string _diagHostname = string.Empty;
    [ObservableProperty] private string _diagRecordType = "A";
    [ObservableProperty] private bool _isDiagRunning;
    [ObservableProperty] private DnsPropagationResult? _diagResult;
    public static string[] DiagRecordTypes => ["A", "AAAA", "CNAME", "TXT", "MX", "NS", "CAA"];

    // Logs Page Filters
    [ObservableProperty] private string _logSearchQuery = string.Empty;
    [ObservableProperty] private string _logLevelFilter = "ALL";
    public static string[] LogLevelFilters => ["ALL", "INFO", "OK", "WARN", "ERROR", "CMD"];

    // Settings & Update
    [ObservableProperty] private AppSettings _settings = new();
    [ObservableProperty] private string _detectedCloudflaredPath = "Not detected";
    [ObservableProperty] private UpdateCheckResult? _latestUpdateResult;
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private string _updateBadgeText = string.Empty;

    // Connection Statusbar
    [ObservableProperty] private string _connectionStatusText = "No Account Connected";
    [ObservableProperty] private string _connectionDotColor = "#d29922";

    // Temporary token reveal map (AccountId -> Plaintext)
    [ObservableProperty] private string? _revealedAccountId;
    [ObservableProperty] private string? _revealedPlainToken;

    // ==================== CUSTOM MODALS ====================

    [ObservableProperty] private ConfirmModalState? _confirmModal;
    [ObservableProperty] private AccountFormModalState? _accountFormModal;
    [ObservableProperty] private AddDomainModalState? _addDomainModal;
    [ObservableProperty] private NameserversResultModalState? _nameserversModal;
    [ObservableProperty] private DnsRecordModalState? _dnsRecordModal;
    [ObservableProperty] private DnsImportModalState? _dnsImportModal;
    [ObservableProperty] private CreateTunnelModalState? _createTunnelModal;
    [ObservableProperty] private TunnelHostnameModalState? _tunnelHostnameModal;
    [ObservableProperty] private TunnelRouteModalState? _tunnelRouteModal;
    [ObservableProperty] private IpRuleModalState? _ipRuleModal;
    [ObservableProperty] private RedirectRuleModalState? _redirectRuleModal;
    [ObservableProperty] private UpdateModalState? _updateModal;

    public bool HasAnyModalOpen =>
        ConfirmModal is not null ||
        AccountFormModal is not null ||
        AddDomainModal is not null ||
        NameserversModal is not null ||
        DnsRecordModal is not null ||
        DnsImportModal is not null ||
        CreateTunnelModal is not null ||
        TunnelHostnameModal is not null ||
        TunnelRouteModal is not null ||
        IpRuleModal is not null ||
        RedirectRuleModal is not null ||
        UpdateModal is not null;

    // Static API Token Guide Data
    public List<TokenGuideStep> TokenGuideSteps { get; } =
    [
        new() { Number = 1, Title = "Open Cloudflare API Tokens", Description = "Sign in to Cloudflare Dashboard and navigate to My Profile -> API Tokens -> Create Token." },
        new() { Number = 2, Title = "Create Custom Token", Description = "Click 'Create Custom Token' and give it a clear name such as 'DomaiNation Portable Desktop'." },
        new() { Number = 3, Title = "Assign Recommended Permissions", Description = "Add Zone and Account permissions from the table below. Include Cloudflare Tunnel:Edit for Zero Trust Tunnels." },
        new() { Number = 4, Title = "Select Account & Zone Resources", Description = "Under Account Resources and Zone Resources, select 'Include -> All accounts' and 'Include -> All zones' (or scope to specific zones)." },
        new() { Number = 5, Title = "Copy & Add Token in DomaiNation", Description = "Generate the token, copy it once, and paste it in DomaiNation -> Cloudflare Accounts. It will be encrypted locally with Windows DPAPI." }
    ];

    public List<TokenPermissionRow> TokenGuidePermissions { get; } =
    [
        new() { Scope = "Account", Permission = "Account Settings", Access = "Read", Required = true, Purpose = "Auto-detect Account ID and account name during token verification." },
        new() { Scope = "Zone", Permission = "Zone", Access = "Edit", Required = true, Purpose = "List zones, add new domains, and trigger nameserver activation checks." },
        new() { Scope = "Zone", Permission = "DNS", Access = "Edit", Required = true, Purpose = "Full DNS records CRUD, proxy toggle, BIND/JSON export & import, and tunnel CNAME sync." },
        new() { Scope = "Zone", Permission = "Zone Settings", Access = "Edit", Required = true, Purpose = "Configure SSL/TLS mode, Always Use HTTPS, Automatic HTTPS Rewrites, Min TLS, Development Mode, and Security Level (Under Attack Mode)." },
        new() { Scope = "Zone", Permission = "Cache Purge", Access = "Purge", Required = true, Purpose = "Purge Everything and Purge by Custom URLs." },
        new() { Scope = "Zone", Permission = "SSL and Certificates", Access = "Read", Required = false, Purpose = "View Universal SSL status and Edge Certificate packs." },
        new() { Scope = "Zone", Permission = "Bot Management", Access = "Edit", Required = false, Purpose = "View and toggle Bot Fight Mode on the Security & WAF page." },
        new() { Scope = "Zone", Permission = "Firewall Services", Access = "Edit", Required = false, Purpose = "Manage IP Access Rules (Block, Allow, Managed Challenge, JS Challenge)." },
        new() { Scope = "Zone", Permission = "Single Redirect", Access = "Edit", Required = false, Purpose = "Manage Single Redirect Rules (www <-> root & URL forwarding). Also listed as Dynamic URL Redirects or Transform Rules on older templates." },
        new() { Scope = "Account", Permission = "Cloudflare Tunnel", Access = "Edit", Required = false, Purpose = "Create/delete Tunnels, manage Public Hostnames (Ingress), and retrieve cloudflared run tokens." },
        new() { Scope = "Account", Permission = "Cloudflare One Networks", Access = "Edit", Required = false, Purpose = "Manage Private Network CIDR routes (Teamnet) for Zero Trust Tunnels (or Zero Trust:Edit)." },
        new() { Scope = "Account", Permission = "Access: Apps and Policies", Access = "Read", Required = false, Purpose = "View Cloudflare Zero Trust Access Applications (or Zero Trust:Read)." }
    ];

    public MainWindowViewModel(
        PortableStorageService storage,
        ActivityLogService logger,
        ITokenProtector protector,
        ICloudflareApiClient cf,
        DnsPropagationService dnsDiag,
        LocalCloudflaredRunner cloudflaredRunner,
        GitHubUpdateService updater)
    {
        _storage = storage;
        _logger = logger;
        _protector = protector;
        _cf = cf;
        _dnsDiag = dnsDiag;
        _cloudflaredRunner = cloudflaredRunner;
        _updater = updater;

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        AppVersion = ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0";

        _logger.EntryAdded += OnLogEntryAdded;
        _logger.LogsCleared += OnLogsCleared;
        _cloudflaredRunner.StatusChanged += OnLocalTunnelStatusChanged;

        RebuildAccountFilterOptions();
    }

    // ==================== INITIALIZATION ====================

    public async Task InitializeAsync()
    {
        _logger.Info("App", $"Starting DomaiNation v{AppVersion} (Portable Mode · ./data)");

        _suppressSelectionPersistence = true;
        try
        {
            Settings = await _storage.LoadSettingsAsync();
            ApplyApiTimeoutSetting();
            RefreshDetectedCloudflared();

            var accStore = await _storage.LoadAccountsAsync();
            Accounts.Clear();
            foreach (var a in accStore.Accounts)
            {
                a.IsActive = string.Equals(a.Id, accStore.ActiveAccountId, StringComparison.OrdinalIgnoreCase);
                Accounts.Add(a);
            }

            var validAccountIds = new HashSet<string>(Accounts.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
            var zoneCache = await _storage.LoadZonesCacheAsync();
            AllZones.Clear();
            var skippedOrphanZones = 0;
            foreach (var z in zoneCache.Zones)
            {
                if (validAccountIds.Contains(z.AccountRecordId))
                {
                    AllZones.Add(z);
                }
                else
                {
                    skippedOrphanZones++;
                }
            }

            if (skippedOrphanZones > 0)
            {
                _logger.Warn("App", $"Skipped {skippedOrphanZones} cached domain(s) whose Cloudflare account is no longer configured.");
            }

            RebuildAccountFilterOptions(accStore.ActiveAccountId);
            RefreshAllDerivedLists();
            UpdateKpiStats();
            UpdateConnectionBanner();

            if (!string.IsNullOrWhiteSpace(Settings.LastSelectedZoneId))
            {
                var last = AllZones.FirstOrDefault(z => z.ZoneId == Settings.LastSelectedZoneId);
                if (last is not null)
                {
                    ActiveZone = last;
                    DiagHostname = last.Name;
                }
            }

            UpdateBreadcrumb();
        }
        finally
        {
            _suppressSelectionPersistence = false;
        }

        _isInitialized = true;
        StartAutoRefreshLoop();

        if (Settings.AutoSyncOnStartup && Accounts.Count > 0)
        {
            _ = SyncAllZonesAsync();
        }

        if (Settings.CheckUpdatesOnStartup)
        {
            _ = CheckForUpdatesAsync(silent: true);
        }
    }

    // ==================== MODAL CHANGE NOTIFICATIONS ====================

    private void NotifyModalVisibility() => OnPropertyChanged(nameof(HasAnyModalOpen));

    partial void OnConfirmModalChanged(ConfirmModalState? value) => NotifyModalVisibility();
    partial void OnAccountFormModalChanged(AccountFormModalState? value) => NotifyModalVisibility();
    partial void OnAddDomainModalChanged(AddDomainModalState? value) => NotifyModalVisibility();
    partial void OnNameserversModalChanged(NameserversResultModalState? value) => NotifyModalVisibility();
    partial void OnDnsRecordModalChanged(DnsRecordModalState? value) => NotifyModalVisibility();
    partial void OnDnsImportModalChanged(DnsImportModalState? value) => NotifyModalVisibility();
    partial void OnCreateTunnelModalChanged(CreateTunnelModalState? value) => NotifyModalVisibility();
    partial void OnTunnelHostnameModalChanged(TunnelHostnameModalState? value) => NotifyModalVisibility();
    partial void OnTunnelRouteModalChanged(TunnelRouteModalState? value) => NotifyModalVisibility();
    partial void OnIpRuleModalChanged(IpRuleModalState? value) => NotifyModalVisibility();
    partial void OnRedirectRuleModalChanged(RedirectRuleModalState? value) => NotifyModalVisibility();
    partial void OnUpdateModalChanged(UpdateModalState? value) => NotifyModalVisibility();

    [RelayCommand]
    public void CloseAllModals()
    {
        ConfirmModal = null;
        AccountFormModal = null;
        AddDomainModal = null;
        NameserversModal = null;
        DnsRecordModal = null;
        DnsImportModal = null;
        CreateTunnelModal = null;
        TunnelHostnameModal = null;
        TunnelRouteModal = null;
        IpRuleModal = null;
        RedirectRuleModal = null;
        UpdateModal = null;
        IsCommandPaletteOpen = false;
        IsDomainPickerOpen = false;
    }

    // ==================== SHELL & NAVIGATION COMMANDS ====================

    partial void OnActiveZoneChanged(ZoneInfo? value)
    {
        var nextId = value?.ZoneId;
        if (!string.Equals(_lastActiveZoneId, nextId, StringComparison.OrdinalIgnoreCase))
        {
            _lastActiveZoneId = nextId;
            ResetPerZoneState();
        }

        OnPropertyChanged(nameof(HasActiveZone));
        UpdateBreadcrumb();
        if (value is not null)
        {
            DiagHostname = value.Name;
            Settings.LastSelectedZoneId = value.ZoneId;
            if (_isInitialized && !_suppressSelectionPersistence)
            {
                _ = _storage.SaveSettingsAsync(Settings);
            }
            InspectZone(value);
        }
        else
        {
            Settings.LastSelectedZoneId = null;
            if (_isInitialized && !_suppressSelectionPersistence)
            {
                _ = _storage.SaveSettingsAsync(Settings);
            }
        }
    }

    private void ResetPerZoneState()
    {
        ActiveZoneSummary = null;
        _currentZoneDnsRecords = [];
        FilteredDnsRecords.Clear();
        CurrentZoneDnsTotal = 0;
        ActiveSslSettings = null;
        ActiveCachingSettings = null;
        ActiveSecuritySettings = null;
        IpAccessRules.Clear();
        RedirectRules.Clear();
        _redirectRulesLoadedZoneId = null;
        DiagResult = null;
    }

    partial void OnSelectedGlobalAccountChanged(AccountFilterOption? value)
    {
        if (value is null) return;
        foreach (var a in Accounts)
        {
            a.IsActive = value.Id != "ALL" && string.Equals(a.Id, value.Id, StringComparison.OrdinalIgnoreCase);
        }

        if (_isInitialized && !_suppressSelectionPersistence)
        {
            _ = PersistAccountsAsync(value.Id == "ALL" ? null : value.Id);
        }

        UpdateConnectionBanner();
        RefreshFilteredDomains();
        RefreshFilteredDomainPicker();
    }

    partial void OnDomainsSearchQueryChanged(string value) => RefreshFilteredDomains();
    partial void OnDomainsAccountFilterChanged(AccountFilterOption? value) => RefreshFilteredDomains();
    partial void OnDomainsStatusFilterChanged(string value) => RefreshFilteredDomains();
    partial void OnDomainPickerQueryChanged(string value) => RefreshFilteredDomainPicker();
    partial void OnDnsSearchQueryChanged(string value) => RefreshFilteredDns();
    partial void OnDnsTypeFilterChanged(string value) => RefreshFilteredDns();
    partial void OnLogSearchQueryChanged(string value) => RefreshFilteredLogs();
    partial void OnLogLevelFilterChanged(string value) => RefreshFilteredLogs();
    partial void OnCommandPaletteQueryChanged(string value) => RefreshCommandPaletteItems();

    [RelayCommand]
    private void ToggleSidebar() => SidebarCollapsed = !SidebarCollapsed;

    [RelayCommand]
    private void ToggleInspector() => InspectorVisible = !InspectorVisible;

    [RelayCommand]
    private void ToggleLogDrawer() => LogDrawerVisible = !LogDrawerVisible;

    [RelayCommand]
    private void ToggleTreeGroup(string group)
    {
        switch (group)
        {
            case "workspace": TreeWorkspaceExpanded = !TreeWorkspaceExpanded; break;
            case "activeDomain": TreeActiveDomainExpanded = !TreeActiveDomainExpanded; break;
            case "system": TreeSystemExpanded = !TreeSystemExpanded; break;
        }
    }

    [RelayCommand]
    private void ToggleDomainPicker()
    {
        IsDomainPickerOpen = !IsDomainPickerOpen;
        if (IsDomainPickerOpen)
        {
            DomainPickerQuery = string.Empty;
            RefreshFilteredDomainPicker();
        }
    }

    [RelayCommand]
    private void ClearDomainPickerQuery() => DomainPickerQuery = string.Empty;

    [RelayCommand]
    private void ClearActiveZone()
    {
        IsDomainPickerOpen = false;
        ActiveZone = null;
        ActiveZoneSummary = null;
        if (IsDomainRoute(CurrentRoute))
        {
            CurrentRoute = AppRoute.Domains;
        }
        UpdateBreadcrumb();
    }

    [RelayCommand]
    public async Task SelectZoneFromPickerAsync(ZoneInfo? zone)
    {
        if (zone is null) return;
        IsDomainPickerOpen = false;
        ActiveZone = zone;
        var target = IsDomainRoute(CurrentRoute) ? CurrentRoute : AppRoute.DomainSummary;
        await NavigateToAsync(target);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task NavigateRouteNameAsync(string routeName)
    {
        if (Enum.TryParse<AppRoute>(routeName, ignoreCase: true, out var route))
        {
            return NavigateToAsync(route);
        }

        return Task.CompletedTask;
    }

    public async Task NavigateToAsync(AppRoute route, ZoneInfo? zone = null)
    {
        CloseAllModals();

        if (zone is not null)
        {
            ActiveZone = zone;
        }

        if (IsDomainRoute(route) && ActiveZone is null)
        {
            if (AllZones.Count > 0)
            {
                ActiveZone = AllZones[0];
            }
            else
            {
                ShowToast("Select or sync a domain first to open domain pages.", "warning");
                route = AppRoute.Domains;
            }
        }

        CurrentRoute = route;
        UpdateBreadcrumb();
        ResetMainScroll?.Invoke();

        // Batalkan request pemuatan halaman sebelumnya agar tidak bentrok/memunculkan error palsu
        _pageLoadCts?.Cancel();
        _pageLoadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _pageLoadCts = cts;
        var ct = cts.Token;

        await Task.Yield();
        if (ct.IsCancellationRequested) return;

        switch (route)
        {
            case AppRoute.DomainSummary:
                await LoadActiveZoneSummaryAsync(ct);
                break;
            case AppRoute.DomainDns:
                await LoadActiveZoneDnsAsync(ct);
                break;
            case AppRoute.DomainSsl:
                await LoadActiveZoneSslAsync(ct);
                break;
            case AppRoute.DomainCaching:
                await LoadActiveZoneCachingAsync(ct);
                break;
            case AppRoute.DomainSecurity:
                await LoadActiveZoneSecurityAsync(ct);
                break;
            case AppRoute.DomainRedirects:
                await LoadActiveZoneRedirectsAsync(ct);
                break;
            case AppRoute.ZeroTrust:
                await LoadTunnelsAsync(ct);
                break;
            case AppRoute.Settings:
                RefreshDetectedCloudflared();
                break;
        }
    }

    private static bool IsDomainRoute(AppRoute route) => route is
        AppRoute.DomainSummary or
        AppRoute.DomainDns or
        AppRoute.DomainSsl or
        AppRoute.DomainCaching or
        AppRoute.DomainSecurity or
        AppRoute.DomainRedirects;

    private void UpdateBreadcrumb()
    {
        var label = CurrentRoute switch
        {
            AppRoute.Overview => "Overview",
            AppRoute.Domains => "All Domains",
            AppRoute.ZeroTrust => "Zero Trust & Tunnels",
            AppRoute.DomainSummary => "Summary",
            AppRoute.DomainDns => "DNS Records",
            AppRoute.DomainSsl => "SSL / TLS",
            AppRoute.DomainCaching => "Caching & Purge",
            AppRoute.DomainSecurity => "Security & WAF",
            AppRoute.DomainRedirects => "Rules & Diagnostics",
            AppRoute.Accounts => "Cloudflare Accounts",
            AppRoute.ApiTokenGuide => "API Token Guide",
            AppRoute.Logs => "Live Logs & Audit",
            AppRoute.Settings => "Settings & About",
            _ => "Overview"
        };

        if (IsDomainRoute(CurrentRoute) && ActiveZone is not null)
        {
            BreadcrumbGroup = "Active Domain";
            BreadcrumbDomain = ActiveZone.Name;
            BreadcrumbCurrent = label;
        }
        else
        {
            BreadcrumbGroup = string.Empty;
            BreadcrumbDomain = string.Empty;
            BreadcrumbCurrent = label;
        }
    }

    // ==================== TOASTS & CLIPBOARD ====================

    public void ShowToast(string message, string kind = "info")
    {
        Dispatcher.UIThread.Post(() =>
        {
            var toast = new ToastMessage { Message = message, Kind = kind };
            Toasts.Insert(0, toast);
            while (Toasts.Count > 4)
            {
                Toasts.RemoveAt(Toasts.Count - 1);
            }

            _ = AutoDismissToastAsync(toast);
        });
    }

    private async Task AutoDismissToastAsync(ToastMessage toast)
    {
        await Task.Delay(3800);
        Dispatcher.UIThread.Post(() => Toasts.Remove(toast));
    }

    [RelayCommand]
    private void DismissToast(ToastMessage? toast)
    {
        if (toast is not null) Toasts.Remove(toast);
    }

    [RelayCommand]
    public async Task CopyTextAsync(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(text);
        }
        var sanitized = SecretMasker.SanitizeLogText(text);
        var preview = sanitized.Length > 48 ? sanitized[..48] + "..." : sanitized;
        ShowToast($"Copied to clipboard: {preview}", "success");
    }

    [RelayCommand]
    public Task CopySecretTextAsync(string? text)
        => CopySensitiveTextAsync(text, "API token");

    public async Task CopySensitiveTextAsync(string? text, string label = "Secret")
    {
        if (string.IsNullOrEmpty(text)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(text);
        }
        ShowToast($"Copied {label} to clipboard.", "success");
    }

    [RelayCommand]
    private void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to open URL: {ex.Message}", "error");
        }
    }

    // ==================== HELPER: ACCOUNT & TOKEN RESOLUTION ====================

    private (CloudflareAccountRecord Account, string Token) ResolveAccountAndToken(string accountRecordId)
    {
        var acc = Accounts.FirstOrDefault(a => string.Equals(a.Id, accountRecordId, StringComparison.OrdinalIgnoreCase));
        if (acc is null)
        {
            throw new InvalidOperationException(Accounts.Count == 0
                ? "No Cloudflare account is configured. Add an API token in Cloudflare Accounts first."
                : "Associated Cloudflare account was not found. Please re-sync domains or check Cloudflare Accounts.");
        }

        var token = _protector.Unprotect(acc.EncryptedTokenBase64);
        return (acc, token);
    }

    private (CloudflareAccountRecord Account, string Token) ResolveActiveZoneToken()
    {
        if (ActiveZone is null)
        {
            throw new InvalidOperationException("No active domain selected.");
        }

        return ResolveAccountAndToken(ActiveZone.AccountRecordId);
    }

    private async Task PersistAccountsAsync(string? activeAccountId = null)
    {
        // Cegah penulisan sebelum inisialisasi selesai agar data/accounts.json tidak tertimpa daftar kosong
        if (!_isInitialized) return;

        var activeId = activeAccountId ?? Accounts.FirstOrDefault(a => a.IsActive)?.Id;
        await _storage.SaveAccountsAsync(new AccountsStoreFile
        {
            ActiveAccountId = activeId,
            Accounts = Accounts.ToList()
        });
    }

    private async Task PersistZonesCacheAsync()
    {
        await _storage.SaveZonesCacheAsync(new ZonesCacheFile
        {
            LastSyncedAt = DateTimeOffset.UtcNow,
            Zones = AllZones.ToList()
        });
    }

    private void RebuildAccountFilterOptions(string? activeAccountId = null)
    {
        var prevGlobalId = activeAccountId ?? SelectedGlobalAccount?.Id ?? "ALL";
        var prevDomFilterId = DomainsAccountFilter?.Id ?? "ALL";
        var prevZtFilterId = ZeroTrustAccountFilter?.Id ?? "ALL";

        var prevSuppress = _suppressSelectionPersistence;
        _suppressSelectionPersistence = true;
        try
        {
            AccountSwitcherItems.Clear();
            SelectableAccounts.Clear();
            AccountSwitcherItems.Add(new AccountFilterOption { Id = "ALL", Label = "All Accounts", BadgeColor = "#4c8bf5" });
            foreach (var acc in Accounts)
            {
                var opt = new AccountFilterOption
                {
                    Id = acc.Id,
                    Label = $"{acc.Label} ({acc.ZoneCount})",
                    BadgeColor = acc.BadgeColor
                };
                AccountSwitcherItems.Add(opt);
                SelectableAccounts.Add(new AccountFilterOption
                {
                    Id = acc.Id,
                    Label = acc.Label,
                    BadgeColor = acc.BadgeColor
                });
            }

            SelectedGlobalAccount = AccountSwitcherItems.FirstOrDefault(x => x.Id == prevGlobalId) ?? AccountSwitcherItems[0];
            DomainsAccountFilter = AccountSwitcherItems.FirstOrDefault(x => x.Id == prevDomFilterId) ?? AccountSwitcherItems[0];
            ZeroTrustAccountFilter = AccountSwitcherItems.FirstOrDefault(x => x.Id == prevZtFilterId) ?? AccountSwitcherItems[0];
        }
        finally
        {
            _suppressSelectionPersistence = prevSuppress;
        }
    }

    private void RefreshAllDerivedLists()
    {
        RefreshFilteredDomains();
        RefreshFilteredDomainPicker();
        RefreshFilteredDns();
        RefreshFilteredLogs();
    }

    private void UpdateKpiStats()
    {
        TotalAccountsCount = Accounts.Count;
        ActiveAccountsCount = Accounts.Count(a => string.Equals(a.Status, "active", StringComparison.OrdinalIgnoreCase));
        TotalZonesCount = AllZones.Count;
        ActiveZonesCount = AllZones.Count(z => string.Equals(z.Status, "active", StringComparison.OrdinalIgnoreCase));
        PendingZonesCount = AllZones.Count(z => string.Equals(z.Status, "pending", StringComparison.OrdinalIgnoreCase));
        DevModeZonesCount = AllZones.Count(z => z.IsDevelopmentMode);
        CachedDnsRecordsCount = _dnsCacheByZone.Values.Sum(list => list.Count);
        ActiveTunnelsCount = Tunnels.Count(t => string.Equals(t.Status, "healthy", StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateConnectionBanner()
    {
        if (Accounts.Count == 0)
        {
            ConnectionStatusText = "No Cloudflare Token";
            ConnectionDotColor = "#d29922";
            return;
        }

        var active = Accounts.FirstOrDefault(a => a.IsActive);
        if (active is not null)
        {
            ConnectionStatusText = $"Connected · {active.Label}";
            ConnectionDotColor = string.Equals(active.Status, "active", StringComparison.OrdinalIgnoreCase) ? "#3fb950" : "#f85149";
        }
        else
        {
            var healthy = Accounts.Count(a => string.Equals(a.Status, "active", StringComparison.OrdinalIgnoreCase));
            ConnectionStatusText = $"Connected · {Accounts.Count} Account(s) ({healthy} Active)";
            ConnectionDotColor = healthy > 0 ? "#3fb950" : "#d29922";
        }
    }

    // ==================== ACCOUNTS MANAGEMENT ====================

    [RelayCommand]
    private void OpenAddAccountModal()
    {
        var preset = AccountFormModalState.PresetColors[Accounts.Count % AccountFormModalState.PresetColors.Length];
        AccountFormModal = new AccountFormModalState
        {
            IsEdit = false,
            BadgeColor = preset,
            VerifyAndSync = true
        };
    }

    [RelayCommand]
    private void OpenEditAccountModal(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        AccountFormModal = new AccountFormModalState
        {
            IsEdit = true,
            AccountId = account.Id,
            Label = account.Label,
            BadgeColor = account.BadgeColor,
            ApiToken = string.Empty,
            VerifyAndSync = false
        };
    }

    [RelayCommand]
    private void PickAccountColor(string? hex)
    {
        if (AccountFormModal is not null && !string.IsNullOrWhiteSpace(hex))
        {
            AccountFormModal.BadgeColor = hex;
        }
    }

    [RelayCommand]
    private async Task SaveAccountModalAsync()
    {
        if (AccountFormModal is null) return;
        var label = AccountFormModal.Label.Trim();
        var rawToken = DpapiTokenProtector.NormalizeRawToken(AccountFormModal.ApiToken);

        if (string.IsNullOrWhiteSpace(label))
        {
            ShowToast("Account label is required.", "warning");
            return;
        }

        if (!AccountFormModal.IsEdit && string.IsNullOrWhiteSpace(rawToken))
        {
            ShowToast("Cloudflare API Token is required.", "warning");
            return;
        }

        AccountFormModal.IsBusy = true;
        try
        {
            CloudflareAccountRecord target;

            if (AccountFormModal.IsEdit)
            {
                target = Accounts.FirstOrDefault(a => a.Id == AccountFormModal.AccountId)
                    ?? throw new InvalidOperationException("Account no longer exists.");

                // Verifikasi & enkripsi token baru terlebih dahulu sebelum memutasi objek target in-memory
                TokenVerifyResult? verify = null;
                string? newEncryptedToken = null;
                string? newTokenHint = null;
                if (!string.IsNullOrWhiteSpace(rawToken))
                {
                    verify = await _cf.VerifyTokenAsync(rawToken);
                    newEncryptedToken = _protector.Protect(rawToken);
                    newTokenHint = SecretMasker.MaskToken(rawToken);
                }

                target.Label = label;
                target.BadgeColor = AccountFormModal.BadgeColor;

                if (verify is not null && newEncryptedToken is not null && newTokenHint is not null)
                {
                    target.EncryptedTokenBase64 = newEncryptedToken;
                    target.TokenHint = newTokenHint;
                    target.Status = verify.IsValid ? "active" : verify.Status;
                    target.TokenExpiresOn = verify.ExpiresOn;
                    target.DetectedAccounts = verify.Accounts;
                    if (verify.Accounts.Count > 0)
                    {
                        target.CfAccountId = verify.Accounts[0].Id;
                        target.CfAccountName = verify.Accounts[0].Name;
                    }
                }

                // Perbarui label & warna badge di cache zones
                foreach (var z in AllZones.Where(z => z.AccountRecordId == target.Id))
                {
                    z.AccountLabel = target.Label;
                    z.AccountBadgeColor = target.BadgeColor;
                }

                await PersistAccountsAsync();
                await PersistZonesCacheAsync();
                RefreshAccountsCollection();
                ShowToast($"Updated account '{target.Label}'.", "success");
            }
            else
            {
                target = new CloudflareAccountRecord
                {
                    Label = label,
                    BadgeColor = AccountFormModal.BadgeColor,
                    EncryptedTokenBase64 = _protector.Protect(rawToken),
                    TokenHint = SecretMasker.MaskToken(rawToken),
                    Status = "unknown",
                    IsActive = Accounts.Count == 0
                };

                if (AccountFormModal.VerifyAndSync)
                {
                    var verify = await _cf.VerifyTokenAsync(rawToken);
                    target.Status = verify.IsValid ? "active" : verify.Status;
                    target.TokenExpiresOn = verify.ExpiresOn;
                    target.DetectedAccounts = verify.Accounts;
                    if (verify.Accounts.Count > 0)
                    {
                        target.CfAccountId = verify.Accounts[0].Id;
                        target.CfAccountName = verify.Accounts[0].Name;
                    }

                    Accounts.Add(target);

                    try
                    {
                        var zones = await _cf.ListZonesAsync(rawToken, target);
                        target.ZoneCount = zones.Count;
                        target.LastSyncedAt = DateTimeOffset.UtcNow;
                        if (string.IsNullOrWhiteSpace(target.CfAccountId) && zones.Count > 0)
                        {
                            target.CfAccountId = zones[0].CfAccountId;
                            target.CfAccountName = zones[0].CfAccountName;
                        }

                        ReplaceZonesForAccount(target.Id, zones);
                        await PersistAccountsAsync();
                        await PersistZonesCacheAsync();
                        ShowToast($"Added '{target.Label}' and synced {zones.Count} domain(s).", "success");
                    }
                    catch (Exception syncEx)
                    {
                        // Tetap simpan akun yang token-nya valid walaupun token tidak punya izin Zone:Read
                        await PersistAccountsAsync();
                        _logger.Warn("Accounts", $"Account '{target.Label}' saved, but initial zone sync failed: {syncEx.Message}");
                        ShowToast($"Added '{target.Label}' (token verified, zone sync skipped: {syncEx.Message})", "warning");
                    }
                }
                else
                {
                    Accounts.Add(target);
                    await PersistAccountsAsync();
                    ShowToast($"Added account '{target.Label}' (encrypted with DPAPI).", "success");
                }
            }

            AccountFormModal = null;
            RebuildAccountFilterOptions();
            RefreshAllDerivedLists();
            UpdateKpiStats();
            UpdateConnectionBanner();
            InspectAccount(target);
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (AccountFormModal is not null) AccountFormModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task VerifyAccountAsync(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        await RunBusyAsync($"Verifying token for '{account.Label}'...", async () =>
        {
            var token = _protector.Unprotect(account.EncryptedTokenBase64);
            var res = await _cf.VerifyTokenAsync(token);
            account.Status = res.IsValid ? "active" : res.Status;
            account.TokenExpiresOn = res.ExpiresOn;
            account.DetectedAccounts = res.Accounts;
            if (res.Accounts.Count > 0 && string.IsNullOrWhiteSpace(account.CfAccountId))
            {
                account.CfAccountId = res.Accounts[0].Id;
                account.CfAccountName = res.Accounts[0].Name;
            }

            await PersistAccountsAsync();
            RefreshAccountsCollection();
            UpdateKpiStats();
            UpdateConnectionBanner();
            InspectAccount(account);
            ShowToast(res.Message, res.IsValid ? "success" : "warning");
        });
    }

    [RelayCommand]
    private async Task SyncAccountZonesAsync(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        await RunBusyAsync($"Syncing zones for '{account.Label}'...", async () =>
        {
            var token = _protector.Unprotect(account.EncryptedTokenBase64);
            var verify = await _cf.VerifyTokenAsync(token);
            account.Status = verify.IsValid ? "active" : verify.Status;
            account.DetectedAccounts = verify.Accounts;
            if (verify.Accounts.Count > 0 && string.IsNullOrWhiteSpace(account.CfAccountId))
            {
                account.CfAccountId = verify.Accounts[0].Id;
                account.CfAccountName = verify.Accounts[0].Name;
            }

            var zones = await _cf.ListZonesAsync(token, account);
            account.ZoneCount = zones.Count;
            account.LastSyncedAt = DateTimeOffset.UtcNow;
            if (string.IsNullOrWhiteSpace(account.CfAccountId) && zones.Count > 0)
            {
                account.CfAccountId = zones[0].CfAccountId;
                account.CfAccountName = zones[0].CfAccountName;
            }

            ReplaceZonesForAccount(account.Id, zones);
            await PersistAccountsAsync();
            await PersistZonesCacheAsync();
            RefreshAccountsCollection();
            RebuildAccountFilterOptions();
            RefreshAllDerivedLists();
            UpdateKpiStats();
            UpdateConnectionBanner();
            ShowToast($"Synced {zones.Count} domain(s) from '{account.Label}'.", "success");
        });
    }

    [RelayCommand]
    private void SetActiveAccount(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        var opt = AccountSwitcherItems.FirstOrDefault(x => x.Id == account.Id);
        if (opt is not null)
        {
            SelectedGlobalAccount = opt;
            ShowToast($"Active account switched to '{account.Label}'.", "info");
            InspectAccount(account);
        }
    }

    [RelayCommand]
    private void ToggleRevealToken(CloudflareAccountRecord? account)
    {
        if (account is null) return;

        var prevCts = Interlocked.Exchange(ref _tokenRevealCts, null);
        if (prevCts is not null)
        {
            try { prevCts.Cancel(); } catch { }
            prevCts.Dispose();
        }

        if (RevealedAccountId == account.Id)
        {
            RevealedAccountId = null;
            RevealedPlainToken = null;
            return;
        }

        try
        {
            RevealedAccountId = account.Id;
            RevealedPlainToken = _protector.Unprotect(account.EncryptedTokenBase64);
            ShowToast("Token temporarily revealed (auto-hides in 15s).", "warning");

            var cts = new CancellationTokenSource();
            _tokenRevealCts = cts;
            var snapshotId = account.Id;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(15000, cts.Token).ConfigureAwait(false);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (RevealedAccountId == snapshotId)
                        {
                            RevealedAccountId = null;
                            RevealedPlainToken = null;
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    // Dibatalkan saat user menyembunyikan token lebih awal atau mengganti akun
                }
            });
        }
        catch (Exception ex)
        {
            RevealedAccountId = null;
            RevealedPlainToken = null;
            ShowToast($"Failed to decrypt token: {ex.Message}", "error");
        }
    }

    [RelayCommand]
    private async Task CopyAccountTokenAsync(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        try
        {
            var plain = _protector.Unprotect(account.EncryptedTokenBase64);
            if (CopyToClipboardAsync is not null)
            {
                await CopyToClipboardAsync(plain);
            }
            ShowToast($"Copied decrypted API token for '{account.Label}' to clipboard.", "success");
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to decrypt token: {ex.Message}", "error");
        }
    }

    [RelayCommand]
    private void RequestDeleteAccount(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Remove Cloudflare Account",
            Message = "This removes the locally encrypted API token and cached zones for this account. Your Cloudflare resources will not be modified.",
            Highlight = $"{account.Label} ({account.TokenHint})",
            ConfirmLabel = "Remove Account",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                Accounts.Remove(account);
                var toRemove = AllZones.Where(z => z.AccountRecordId == account.Id).ToList();
                foreach (var z in toRemove) AllZones.Remove(z);
                if (ActiveZone?.AccountRecordId == account.Id) ActiveZone = null;

                await PersistAccountsAsync();
                await PersistZonesCacheAsync();
                RebuildAccountFilterOptions();
                RefreshAllDerivedLists();
                UpdateKpiStats();
                UpdateConnectionBanner();
                ShowToast($"Removed account '{account.Label}'.", "success");
            }
        };
    }

    private void RefreshAccountsCollection()
    {
        var copy = Accounts.ToList();
        Accounts.Clear();
        foreach (var item in copy) Accounts.Add(item);
    }

    // ==================== ZONES / DOMAINS OPERATIONS ====================

    private void ReplaceZonesForAccount(string accountRecordId, List<ZoneInfo> freshZones)
    {
        var existing = AllZones.Where(z => z.AccountRecordId == accountRecordId).ToList();
        foreach (var z in existing) AllZones.Remove(z);
        foreach (var z in freshZones.OrderBy(z => z.Name, StringComparer.OrdinalIgnoreCase))
        {
            AllZones.Add(z);
        }

        // Re-sort AllZones alphabetically
        var sorted = AllZones.OrderBy(z => z.Name, StringComparer.OrdinalIgnoreCase).ToList();
        AllZones.Clear();
        foreach (var z in sorted) AllZones.Add(z);

        if (ActiveZone is not null)
        {
            ActiveZone = AllZones.FirstOrDefault(z => z.ZoneId == ActiveZone.ZoneId) ?? ActiveZone;
        }
    }

    [RelayCommand]
    public async Task SyncAllZonesAsync()
    {
        if (Accounts.Count == 0)
        {
            ShowToast("Add at least one Cloudflare API Token first.", "warning");
            await NavigateToAsync(AppRoute.Accounts);
            return;
        }

        await RunBusyAsync("Syncing all Cloudflare accounts & zones...", async () =>
        {
            ShowProgressStrip = true;
            ProgressValue = 10;
            var syncedAccounts = 0;
            var errors = new List<string>();

            for (var i = 0; i < Accounts.Count; i++)
            {
                var acc = Accounts[i];
                BusyStatusText = $"Syncing '{acc.Label}' ({i + 1}/{Accounts.Count})...";
                ProgressValue = 15 + (80.0 * i / Math.Max(1, Accounts.Count));

                try
                {
                    var token = _protector.Unprotect(acc.EncryptedTokenBase64);
                    var verify = await _cf.VerifyTokenAsync(token);
                    acc.Status = verify.IsValid ? "active" : verify.Status;
                    acc.DetectedAccounts = verify.Accounts;
                    if (verify.Accounts.Count > 0 && string.IsNullOrWhiteSpace(acc.CfAccountId))
                    {
                        acc.CfAccountId = verify.Accounts[0].Id;
                        acc.CfAccountName = verify.Accounts[0].Name;
                    }

                    var zones = await _cf.ListZonesAsync(token, acc);
                    acc.ZoneCount = zones.Count;
                    acc.LastSyncedAt = DateTimeOffset.UtcNow;
                    if (string.IsNullOrWhiteSpace(acc.CfAccountId) && zones.Count > 0)
                    {
                        acc.CfAccountId = zones[0].CfAccountId;
                        acc.CfAccountName = zones[0].CfAccountName;
                    }

                    ReplaceZonesForAccount(acc.Id, zones);
                    syncedAccounts++;
                }
                catch (Exception ex)
                {
                    acc.Status = "invalid";
                    errors.Add($"{acc.Label}: {ex.Message}");
                    _logger.Error("Sync", $"Failed syncing '{acc.Label}': {ex.Message}");
                }
            }

            ProgressValue = 100;
            await PersistAccountsAsync();
            await PersistZonesCacheAsync();
            RefreshAccountsCollection();
            RebuildAccountFilterOptions();
            RefreshAllDerivedLists();
            UpdateKpiStats();
            UpdateConnectionBanner();

            if (errors.Count > 0)
            {
                ShowToast($"Synced {AllZones.Count} zone(s) from {syncedAccounts}/{Accounts.Count} account(s) with {errors.Count} error(s).", "warning");
            }
            else
            {
                ShowToast($"Synced {AllZones.Count} domain(s) across {syncedAccounts} account(s).", "success");
            }
        });
    }

    private void RefreshFilteredDomains()
    {
        var q = DomainsSearchQuery.Trim();
        var accFilter = DomainsAccountFilter?.Id ?? "ALL";
        var globalAcc = SelectedGlobalAccount?.Id ?? "ALL";
        var effectiveAcc = accFilter != "ALL" ? accFilter : globalAcc;
        var stFilter = DomainsStatusFilter;

        FilteredDomains.Clear();
        foreach (var z in AllZones)
        {
            if (effectiveAcc != "ALL" && !string.Equals(z.AccountRecordId, effectiveAcc, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(stFilter, "ALL", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(z.Status, stFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(q) &&
                !z.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !z.AccountLabel.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !z.ZoneId.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredDomains.Add(z);
        }
    }

    private void RefreshFilteredDomainPicker()
    {
        var q = DomainPickerQuery.Trim();
        var globalAcc = SelectedGlobalAccount?.Id ?? "ALL";

        FilteredDomainPickerZones.Clear();
        foreach (var z in AllZones)
        {
            if (globalAcc != "ALL" && !string.Equals(z.AccountRecordId, globalAcc, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrEmpty(q) &&
                !z.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !z.AccountLabel.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !z.Status.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredDomainPickerZones.Add(z);
        }
    }

    [RelayCommand]
    private void OpenAddDomainModal()
    {
        if (SelectableAccounts.Count == 0)
        {
            ShowToast("Add a Cloudflare account token first.", "warning");
            return;
        }

        AddDomainModal = new AddDomainModalState
        {
            SelectedAccount = SelectableAccounts[0],
            DomainName = string.Empty
        };
    }

    [RelayCommand]
    private async Task SubmitAddDomainModalAsync()
    {
        if (AddDomainModal is null) return;
        var domain = AddDomainModal.DomainName.Trim().ToLowerInvariant();
        var accOpt = AddDomainModal.SelectedAccount;

        if (string.IsNullOrWhiteSpace(domain) || accOpt is null || accOpt.Id == "ALL")
        {
            ShowToast("Select a Cloudflare account and enter a valid domain name.", "warning");
            return;
        }

        AddDomainModal.IsBusy = true;
        try
        {
            var (account, token) = ResolveAccountAndToken(accOpt.Id);
            var created = await _cf.CreateZoneAsync(token, domain, account.CfAccountId, account);
            AllZones.Add(created);
            account.ZoneCount = AllZones.Count(z => z.AccountRecordId == account.Id);
            await PersistAccountsAsync();
            await PersistZonesCacheAsync();
            RebuildAccountFilterOptions();
            RefreshAllDerivedLists();
            UpdateKpiStats();

            AddDomainModal = null;
            NameserversModal = new NameserversResultModalState { Zone = created };
            ShowToast($"Domain '{created.Name}' added to Cloudflare.", "success");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (AddDomainModal is not null) AddDomainModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CheckNameserversFromModalAsync()
    {
        if (NameserversModal is null) return;
        NameserversModal.IsChecking = true;
        try
        {
            var (account, token) = ResolveAccountAndToken(NameserversModal.Zone.AccountRecordId);
            await _cf.CheckZoneActivationAsync(token, NameserversModal.Zone.ZoneId);
            var fresh = await _cf.GetZoneAsync(token, NameserversModal.Zone.ZoneId, account);
            NameserversModal.Zone = fresh;
            ShowToast("Nameserver activation check triggered.", "success");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (NameserversModal is not null) NameserversModal.IsChecking = false;
        }
    }

    [RelayCommand]
    private async Task OpenZoneSummaryAsync(ZoneInfo? zone)
    {
        if (zone is null) return;
        await NavigateToAsync(AppRoute.DomainSummary, zone);
    }

    [RelayCommand]
    private async Task OpenZoneDnsAsync(ZoneInfo? zone)
    {
        if (zone is null) return;
        NameserversModal = null;
        await NavigateToAsync(AppRoute.DomainDns, zone);
    }

    // ==================== DOMAIN SUMMARY ====================

    [RelayCommand]
    private async Task LoadActiveZoneSummaryAsync(CancellationToken ct = default)
    {
        if (ActiveZone is null) return;
        var zoneSnapshot = ActiveZone;
        await RunBusyAsync($"Loading summary for {zoneSnapshot.Name}...", async () =>
        {
            var (account, token) = ResolveAccountAndToken(zoneSnapshot.AccountRecordId);
            var summary = await _cf.GetZoneSummaryAsync(token, zoneSnapshot, account, ct);
            if (ct.IsCancellationRequested || ActiveZone?.ZoneId != zoneSnapshot.ZoneId) return;

            ActiveZoneSummary = summary;
            zoneSnapshot.Status = summary.Zone.Status;
            zoneSnapshot.SslMode = summary.SslMode;
            zoneSnapshot.DevelopmentModeSeconds = summary.DevelopmentMode ? Math.Max(60, summary.DevelopmentModeRemainingSeconds) : 0;
            await PersistZonesCacheAsync();
            UpdateKpiStats();
            InspectZone(summary.Zone);
        }, ct);
    }

    [RelayCommand]
    private async Task TriggerZoneActivationCheckAsync()
    {
        if (ActiveZone is null) return;
        await RunBusyAsync("Checking nameservers...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            await _cf.CheckZoneActivationAsync(token, ActiveZone.ZoneId);
            ShowToast("Nameserver check queued on Cloudflare.", "success");
            await LoadActiveZoneSummaryAsync();
        });
    }

    // ==================== DNS RECORDS CRUD, EXPORT & IMPORT ====================

    [RelayCommand]
    public async Task LoadActiveZoneDnsAsync(CancellationToken ct = default)
    {
        if (ActiveZone is null) return;
        var zoneSnapshot = ActiveZone;
        await RunBusyAsync($"Loading DNS records for {zoneSnapshot.Name}...", async () =>
        {
            var (_, token) = ResolveAccountAndToken(zoneSnapshot.AccountRecordId);
            var records = await _cf.ListDnsRecordsAsync(token, zoneSnapshot.ZoneId, ct: ct);
            if (ct.IsCancellationRequested || ActiveZone?.ZoneId != zoneSnapshot.ZoneId) return;

            _currentZoneDnsRecords = records;
            _dnsCacheByZone[zoneSnapshot.ZoneId] = records;
            CurrentZoneDnsTotal = records.Count;
            RefreshFilteredDns();
            UpdateKpiStats();
        }, ct);
    }

    [RelayCommand]
    private void SetDnsTypeFilter(string? type)
    {
        if (!string.IsNullOrWhiteSpace(type))
        {
            DnsTypeFilter = type;
        }
    }

    private void RefreshFilteredDns()
    {
        var q = DnsSearchQuery.Trim();
        FilteredDnsRecords.Clear();

        foreach (var rec in _currentZoneDnsRecords)
        {
            if (!string.Equals(DnsTypeFilter, "ALL", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(rec.Type, DnsTypeFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(q) &&
                !rec.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !rec.Content.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !rec.Comment.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !rec.Type.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredDnsRecords.Add(rec);
        }
    }

    [RelayCommand]
    private void OpenAddDnsRecordModal()
    {
        if (ActiveZone is null) return;
        DnsRecordModal = new DnsRecordModalState
        {
            IsEdit = false,
            Type = "A",
            Name = "@",
            Ttl = 1,
            Proxied = true,
            Priority = 10
        };
    }

    [RelayCommand]
    private void OpenEditDnsRecordModal(DnsRecordInfo? record)
    {
        if (record is null) return;
        InspectDnsRecord(record);
        DnsRecordModal = new DnsRecordModalState
        {
            IsEdit = true,
            RecordId = record.Id,
            Type = record.Type,
            Name = record.Name,
            Content = record.Content,
            Ttl = record.Ttl <= 1 ? 1 : record.Ttl,
            Priority = record.Priority ?? 10,
            Proxied = record.Proxied,
            Comment = record.Comment
        };
    }

    [RelayCommand]
    private async Task SaveDnsRecordModalAsync()
    {
        if (DnsRecordModal is null || ActiveZone is null) return;

        var name = DnsRecordModal.Name.Trim();
        var content = DnsRecordModal.Content.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(content))
        {
            ShowToast("Record Name and Content are required.", "warning");
            return;
        }

        DnsRecordModal.IsBusy = true;
        try
        {
            var (_, token) = ResolveActiveZoneToken();
            var req = new DnsRecordUpsertRequest
            {
                Type = DnsRecordModal.Type,
                Name = name,
                Content = content,
                Ttl = DnsRecordModal.Ttl,
                Proxied = DnsRecordModal.ShowProxyToggle ? DnsRecordModal.Proxied : false,
                Priority = DnsRecordModal.ShowPriority ? DnsRecordModal.Priority : null,
                Comment = DnsRecordModal.Comment.Trim()
            };

            if (DnsRecordModal.IsEdit && !string.IsNullOrWhiteSpace(DnsRecordModal.RecordId))
            {
                await _cf.UpdateDnsRecordAsync(token, ActiveZone.ZoneId, DnsRecordModal.RecordId, req);
                ShowToast($"Updated DNS record {req.Type} {req.Name}.", "success");
            }
            else
            {
                await _cf.CreateDnsRecordAsync(token, ActiveZone.ZoneId, req);
                ShowToast($"Created DNS record {req.Type} {req.Name}.", "success");
            }

            DnsRecordModal = null;
            await LoadActiveZoneDnsAsync();
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (DnsRecordModal is not null) DnsRecordModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleDnsRecordProxyAsync(DnsRecordInfo? record)
    {
        if (record is null || ActiveZone is null || !record.Proxiable) return;
        await RunBusyAsync($"Updating proxy status for {record.Name}...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            var next = !record.Proxied;
            await _cf.SetDnsRecordProxiedAsync(token, ActiveZone.ZoneId, record.Id, next);
            ShowToast($"{record.Name} is now {(next ? "Proxied (Orange Cloud)" : "DNS Only (Grey Cloud)")}.", "success");
            await LoadActiveZoneDnsAsync();
        });
    }

    [RelayCommand]
    private void RequestDeleteDnsRecord(DnsRecordInfo? record)
    {
        if (record is null || ActiveZone is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Delete DNS Record",
            Message = "This DNS record will be permanently removed from Cloudflare.",
            Highlight = $"{record.Type}  {record.Name}  ->  {record.Content}",
            ConfirmLabel = "Delete Record",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                var (_, token) = ResolveActiveZoneToken();
                await _cf.DeleteDnsRecordAsync(token, ActiveZone.ZoneId, record.Id);
                ShowToast($"Deleted DNS record {record.Name}.", "success");
                await LoadActiveZoneDnsAsync();
            }
        };
    }

    [RelayCommand]
    private async Task ExportDnsBindAsync()
    {
        if (ActiveZone is null) return;
        await RunBusyAsync("Exporting BIND zone file...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            string bindText;
            try
            {
                bindText = await _cf.ExportDnsBindAsync(token, ActiveZone.ZoneId);
            }
            catch
            {
                bindText = DnsBindParser.ExportToBind(ActiveZone.Name, _currentZoneDnsRecords);
            }

            await SaveExportTextAsync($"{ActiveZone.Name}-dns-bind.txt", "BIND Zone File (*.txt)", bindText);
        });
    }

    [RelayCommand]
    private async Task ExportDnsJsonAsync()
    {
        if (ActiveZone is null) return;
        var json = DnsBindParser.ExportToJson(ActiveZone.Name, ActiveZone.ZoneId, _currentZoneDnsRecords);
        await SaveExportTextAsync($"{ActiveZone.Name}-dns.json", "JSON File (*.json)", json);
    }

    private async Task SaveExportTextAsync(string defaultFileName, string filterLabel, string content)
    {
        string? savedPath;
        if (SaveTextFileDialogAsync is not null)
        {
            savedPath = await SaveTextFileDialogAsync(defaultFileName, filterLabel, content);
            // Jika user menekan Cancel pada dialog simpan, jangan menulis file fallback diam-diam
            if (string.IsNullOrWhiteSpace(savedPath))
            {
                return;
            }
        }
        else
        {
            var fallback = Path.Combine(_storage.Paths.ExportsDirectory, defaultFileName);
            await File.WriteAllTextAsync(fallback, content);
            savedPath = fallback;
        }

        _logger.Ok("Export", $"Saved export file: {savedPath}");
        ShowToast($"Exported to {Path.GetFileName(savedPath)}", "success");
    }

    [RelayCommand]
    private void OpenDnsImportModal()
    {
        if (ActiveZone is null) return;
        DnsImportModal = new DnsImportModalState { Format = "BIND", Proxied = false };
    }

    [RelayCommand]
    private async Task LoadDnsImportFileAsync()
    {
        if (DnsImportModal is null || OpenTextFileDialogAsync is null) return;
        var content = await OpenTextFileDialogAsync("Select BIND (.txt/.zone) or JSON DNS file");
        if (!string.IsNullOrWhiteSpace(content))
        {
            DnsImportModal.RawContent = content;
            if (content.TrimStart().StartsWith('{') || content.TrimStart().StartsWith('['))
            {
                DnsImportModal.Format = "JSON";
            }
        }
    }

    [RelayCommand]
    private async Task SubmitDnsImportModalAsync()
    {
        if (DnsImportModal is null || ActiveZone is null) return;
        var raw = DnsImportModal.RawContent.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            ShowToast("Paste or load BIND / JSON DNS content first.", "warning");
            return;
        }

        DnsImportModal.IsBusy = true;
        try
        {
            var (_, token) = ResolveActiveZoneToken();
            if (string.Equals(DnsImportModal.Format, "BIND", StringComparison.OrdinalIgnoreCase))
            {
                var res = await _cf.ImportDnsBindAsync(token, ActiveZone.ZoneId, raw, DnsImportModal.Proxied);
                ShowToast($"Imported BIND DNS: {res.RecordsAdded} added ({res.TotalRecordsParsed} parsed).", "success");
            }
            else
            {
                var items = DnsBindParser.ParseJsonRecords(raw);
                var ok = 0;
                foreach (var item in items)
                {
                    if (DnsImportModal.Proxied && DnsRecordUpsertRequest.IsProxiableType(item.Type))
                    {
                        item.Proxied = true;
                    }
                    await _cf.CreateDnsRecordAsync(token, ActiveZone.ZoneId, item);
                    ok++;
                }
                ShowToast($"Imported {ok} DNS record(s) from JSON.", "success");
            }

            DnsImportModal = null;
            await LoadActiveZoneDnsAsync();
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (DnsImportModal is not null) DnsImportModal.IsBusy = false;
        }
    }

    // ==================== SSL / TLS ====================

    [RelayCommand]
    private async Task LoadActiveZoneSslAsync(CancellationToken ct = default)
    {
        if (ActiveZone is null) return;
        var zoneSnapshot = ActiveZone;
        await RunBusyAsync($"Loading SSL/TLS settings for {zoneSnapshot.Name}...", async () =>
        {
            var (_, token) = ResolveAccountAndToken(zoneSnapshot.AccountRecordId);
            var ssl = await _cf.GetSslSettingsAsync(token, zoneSnapshot.ZoneId, ct);
            if (ct.IsCancellationRequested || ActiveZone?.ZoneId != zoneSnapshot.ZoneId) return;
            ActiveSslSettings = ssl;
        }, ct);
    }

    [RelayCommand]
    private async Task SetSslModeAsync(string? mode)
    {
        if (ActiveZone is null || string.IsNullOrWhiteSpace(mode)) return;
        await RunBusyAsync($"Updating SSL mode to {mode}...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            await _cf.UpdateSslModeAsync(token, ActiveZone.ZoneId, mode);
            ActiveZone.SslMode = mode;
            await PersistZonesCacheAsync();
            ShowToast($"SSL/TLS mode updated to '{mode}'.", "success");
            await LoadActiveZoneSslAsync();
        });
    }

    [RelayCommand]
    private async Task ToggleAlwaysUseHttpsAsync(bool? isChecked)
    {
        if (ActiveZone is null || ActiveSslSettings is null) return;
        var next = isChecked ?? !ActiveSslSettings.AlwaysUseHttps;
        var sslSnapshot = ActiveSslSettings;

        await RunBusyAsync("Updating Always Use HTTPS...", async () =>
        {
            try
            {
                var (_, token) = ResolveActiveZoneToken();
                await _cf.UpdateAlwaysUseHttpsAsync(token, ActiveZone.ZoneId, next);
                ShowToast($"Always Use HTTPS {(next ? "enabled" : "disabled")}.", "success");
                await LoadActiveZoneSslAsync();
            }
            catch
            {
                // Rollback visual ToggleSwitch agar tetap sinkron dengan state server
                sslSnapshot.AlwaysUseHttps = !next;
                if (ReferenceEquals(ActiveSslSettings, sslSnapshot))
                {
                    ActiveSslSettings = null;
                    ActiveSslSettings = sslSnapshot;
                }
                throw;
            }
        });
    }

    [RelayCommand]
    private async Task ToggleAutoHttpsRewritesAsync(bool? isChecked)
    {
        if (ActiveZone is null || ActiveSslSettings is null) return;
        var next = isChecked ?? !ActiveSslSettings.AutomaticHttpsRewrites;
        var sslSnapshot = ActiveSslSettings;

        await RunBusyAsync("Updating Automatic HTTPS Rewrites...", async () =>
        {
            try
            {
                var (_, token) = ResolveActiveZoneToken();
                await _cf.UpdateAutomaticHttpsRewritesAsync(token, ActiveZone.ZoneId, next);
                ShowToast($"Automatic HTTPS Rewrites {(next ? "enabled" : "disabled")}.", "success");
                await LoadActiveZoneSslAsync();
            }
            catch
            {
                // Rollback visual ToggleSwitch agar tetap sinkron dengan state server
                sslSnapshot.AutomaticHttpsRewrites = !next;
                if (ReferenceEquals(ActiveSslSettings, sslSnapshot))
                {
                    ActiveSslSettings = null;
                    ActiveSslSettings = sslSnapshot;
                }
                throw;
            }
        });
    }

    [RelayCommand]
    private async Task UpdateMinTlsAsync(string? version)
    {
        if (ActiveZone is null || string.IsNullOrWhiteSpace(version)) return;
        await RunBusyAsync($"Updating Min TLS to {version}...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            await _cf.UpdateMinTlsVersionAsync(token, ActiveZone.ZoneId, version);
            ShowToast($"Minimum TLS version set to TLS {version}.", "success");
            await LoadActiveZoneSslAsync();
        });
    }

    // ==================== CACHING & PURGE ====================

    [RelayCommand]
    private async Task LoadActiveZoneCachingAsync(CancellationToken ct = default)
    {
        if (ActiveZone is null) return;
        var zoneSnapshot = ActiveZone;
        await RunBusyAsync($"Loading caching settings for {zoneSnapshot.Name}...", async () =>
        {
            var (_, token) = ResolveAccountAndToken(zoneSnapshot.AccountRecordId);
            var cache = await _cf.GetCachingSettingsAsync(token, zoneSnapshot.ZoneId, ct);
            if (ct.IsCancellationRequested || ActiveZone?.ZoneId != zoneSnapshot.ZoneId) return;
            ActiveCachingSettings = cache;
        }, ct);
    }

    [RelayCommand]
    private async Task SetDevelopmentModeAsync(bool enabled)
    {
        if (ActiveZone is null) return;
        await RunBusyAsync($"Setting Development Mode {(enabled ? "ON" : "OFF")}...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            await _cf.SetDevelopmentModeAsync(token, ActiveZone.ZoneId, enabled);
            ActiveZone.DevelopmentModeSeconds = enabled ? 10800 : 0;
            await PersistZonesCacheAsync();
            UpdateKpiStats();
            ShowToast($"Development Mode {(enabled ? "enabled (3 hours)" : "disabled")}.", "success");
            if (CurrentRoute == AppRoute.DomainSummary) await LoadActiveZoneSummaryAsync();
            else await LoadActiveZoneCachingAsync();
        });
    }

    [RelayCommand]
    private void RequestPurgeEverything()
    {
        if (ActiveZone is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Purge Everything",
            Message = "This will immediately clear all cached files on Cloudflare edge servers for this domain and may temporarily increase origin server load.",
            Highlight = ActiveZone.Name,
            ConfirmLabel = "Purge Everything",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                var (_, token) = ResolveActiveZoneToken();
                await _cf.PurgeEverythingAsync(token, ActiveZone.ZoneId);
                ShowToast($"Purged all cache for {ActiveZone.Name}.", "success");
            }
        };
    }

    [RelayCommand]
    private async Task PurgeCustomUrlsAsync()
    {
        if (ActiveZone is null) return;
        var urls = PurgeCustomUrlsText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (urls.Count == 0)
        {
            ShowToast("Enter at least one full URL (https://...) per line.", "warning");
            return;
        }

        var invalidUrls = urls
            .Where(u => !Uri.TryCreate(u, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            .ToList();
        if (invalidUrls.Count > 0)
        {
            ShowToast($"Invalid URL format detected (must start with http:// or https://): {invalidUrls[0]}", "warning");
            return;
        }

        await RunBusyAsync($"Purging {urls.Count} URL(s)...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            // Cloudflare membatasi maksimal 30 URL per panggilan purge_cache
            const int batchSize = 30;
            var chunks = urls.Chunk(batchSize).ToList();
            for (var i = 0; i < chunks.Count; i++)
            {
                if (chunks.Count > 1)
                {
                    BusyStatusText = $"Purging URLs batch {i + 1}/{chunks.Count}...";
                }
                await _cf.PurgeUrlsAsync(token, ActiveZone.ZoneId, chunks[i]);
            }

            PurgeCustomUrlsText = string.Empty;
            ShowToast($"Successfully purged {urls.Count} URL(s).", "success");
        });
    }

    // ==================== SECURITY & WAF ====================

    [RelayCommand]
    private async Task LoadActiveZoneSecurityAsync(CancellationToken ct = default)
    {
        if (ActiveZone is null) return;
        var zoneSnapshot = ActiveZone;
        await RunBusyAsync($"Loading security settings for {zoneSnapshot.Name}...", async () =>
        {
            var (_, token) = ResolveAccountAndToken(zoneSnapshot.AccountRecordId);
            var sec = await _cf.GetSecuritySettingsAsync(token, zoneSnapshot.ZoneId, ct);
            if (ct.IsCancellationRequested || ActiveZone?.ZoneId != zoneSnapshot.ZoneId) return;

            ActiveSecuritySettings = sec;
            IpAccessRules.Clear();
            foreach (var r in sec.IpRules) IpAccessRules.Add(r);
        }, ct);
    }

    [RelayCommand]
    private async Task ToggleUnderAttackModeAsync(bool enabled)
    {
        if (ActiveZone is null) return;
        var level = enabled ? "under_attack" : "medium";
        await UpdateSecurityLevelAsync(level);
    }

    [RelayCommand]
    private async Task UpdateSecurityLevelAsync(string? level)
    {
        if (ActiveZone is null || string.IsNullOrWhiteSpace(level)) return;
        await RunBusyAsync($"Updating Security Level to '{level}'...", async () =>
        {
            var (_, token) = ResolveActiveZoneToken();
            await _cf.UpdateSecurityLevelAsync(token, ActiveZone.ZoneId, level);
            ShowToast($"Security level updated to '{level}'.", "success");
            if (CurrentRoute == AppRoute.DomainSummary) await LoadActiveZoneSummaryAsync();
            else await LoadActiveZoneSecurityAsync();
        });
    }

    [RelayCommand]
    private async Task ToggleBotFightModeAsync(bool? isChecked)
    {
        if (ActiveZone is null || ActiveSecuritySettings is null) return;
        var enabled = isChecked ?? !ActiveSecuritySettings.BotFightMode;
        var secSnapshot = ActiveSecuritySettings;

        await RunBusyAsync("Updating Bot Fight Mode...", async () =>
        {
            try
            {
                var (_, token) = ResolveActiveZoneToken();
                await _cf.UpdateBotFightModeAsync(token, ActiveZone.ZoneId, enabled);
                ShowToast($"Bot Fight Mode {(enabled ? "enabled" : "disabled")}.", "success");
                await LoadActiveZoneSecurityAsync();
            }
            catch
            {
                // Rollback visual ToggleSwitch agar tetap sinkron dengan state server
                secSnapshot.BotFightMode = !enabled;
                if (ReferenceEquals(ActiveSecuritySettings, secSnapshot))
                {
                    ActiveSecuritySettings = null;
                    ActiveSecuritySettings = secSnapshot;
                }
                throw;
            }
        });
    }

    [RelayCommand]
    private void OpenAddIpRuleModal()
    {
        if (ActiveZone is null) return;
        IpRuleModal = new IpRuleModalState();
    }

    [RelayCommand]
    private async Task SaveIpRuleModalAsync()
    {
        if (IpRuleModal is null || ActiveZone is null) return;
        if (string.IsNullOrWhiteSpace(IpRuleModal.Value))
        {
            ShowToast("Target value (IP, CIDR, Country, or ASN) is required.", "warning");
            return;
        }

        IpRuleModal.IsBusy = true;
        try
        {
            var (_, token) = ResolveActiveZoneToken();
            await _cf.CreateIpAccessRuleAsync(token, ActiveZone.ZoneId, new IpAccessRuleCreateRequest
            {
                Mode = IpRuleModal.Mode,
                Target = IpRuleModal.Target,
                Value = IpRuleModal.Value.Trim(),
                Notes = IpRuleModal.Notes.Trim()
            });
            IpRuleModal = null;
            ShowToast("IP Access Rule added.", "success");
            await LoadActiveZoneSecurityAsync();
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (IpRuleModal is not null) IpRuleModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private void RequestDeleteIpRule(IpAccessRuleInfo? rule)
    {
        if (rule is null || ActiveZone is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Delete IP Access Rule",
            Message = "Remove this firewall IP access rule from Cloudflare?",
            Highlight = $"{rule.Mode.ToUpperInvariant()} — {rule.Target}: {rule.Value}",
            ConfirmLabel = "Delete Rule",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                var (_, token) = ResolveActiveZoneToken();
                await _cf.DeleteIpAccessRuleAsync(token, ActiveZone.ZoneId, rule.Id);
                ShowToast("IP Access Rule deleted.", "success");
                await LoadActiveZoneSecurityAsync();
            }
        };
    }

    // ==================== REDIRECT RULES & DNS DIAGNOSTICS ====================

    [RelayCommand]
    private void SetRulesTab(string? tab)
    {
        if (!string.IsNullOrWhiteSpace(tab)) RulesActiveTab = tab;
    }

    [RelayCommand]
    private async Task LoadActiveZoneRedirectsAsync(CancellationToken ct = default)
    {
        if (ActiveZone is null) return;
        var zoneSnapshot = ActiveZone;
        _redirectRulesLoadedZoneId = null;

        await RunBusyAsync($"Loading redirect rules for {zoneSnapshot.Name}...", async () =>
        {
            var (_, token) = ResolveAccountAndToken(zoneSnapshot.AccountRecordId);
            var rules = await _cf.ListRedirectRulesAsync(token, zoneSnapshot.ZoneId, ct);
            if (ct.IsCancellationRequested || ActiveZone?.ZoneId != zoneSnapshot.ZoneId) return;

            RedirectRules.Clear();
            foreach (var r in rules) RedirectRules.Add(r);
            _redirectRulesLoadedZoneId = zoneSnapshot.ZoneId;
        }, ct);
    }

    private bool EnsureRedirectRulesLoadedForActiveZone()
    {
        if (ActiveZone is null) return false;
        if (string.Equals(_redirectRulesLoadedZoneId, ActiveZone.ZoneId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        ShowToast("Redirect rules could not be loaded for this domain. Refresh and verify token permissions before saving to avoid overwriting existing rules.", "warning");
        return false;
    }

    [RelayCommand]
    private void OpenAddRedirectRuleModal()
    {
        if (ActiveZone is null) return;
        RedirectRuleModal = new RedirectRuleModalState
        {
            IsEdit = false,
            Description = $"Redirect rule for {ActiveZone.Name}",
            Expression = $"(http.host eq \"{ActiveZone.Name}\")",
            TargetUrl = $"https://{ActiveZone.Name}/",
            TargetUrlType = "static",
            StatusCode = 301,
            PreserveQueryString = true,
            Enabled = true
        };
    }

    [RelayCommand]
    private void OpenPresetWwwToRootModal()
    {
        if (ActiveZone is null) return;
        RedirectRuleModal = new RedirectRuleModalState
        {
            IsEdit = false,
            Description = $"Redirect www.{ActiveZone.Name} -> {ActiveZone.Name}",
            Expression = $"(http.host eq \"www.{ActiveZone.Name}\")",
            TargetUrlType = "dynamic",
            TargetUrl = $"concat(\"https://{ActiveZone.Name}\", http.request.uri.path)",
            StatusCode = 301,
            PreserveQueryString = true,
            Enabled = true
        };
    }

    [RelayCommand]
    private void OpenPresetRootToWwwModal()
    {
        if (ActiveZone is null) return;
        RedirectRuleModal = new RedirectRuleModalState
        {
            IsEdit = false,
            Description = $"Redirect {ActiveZone.Name} -> www.{ActiveZone.Name}",
            Expression = $"(http.host eq \"{ActiveZone.Name}\")",
            TargetUrlType = "dynamic",
            TargetUrl = $"concat(\"https://www.{ActiveZone.Name}\", http.request.uri.path)",
            StatusCode = 301,
            PreserveQueryString = true,
            Enabled = true
        };
    }

    [RelayCommand]
    private void OpenEditRedirectRuleModal(RedirectRuleInfo? rule)
    {
        if (rule is null) return;
        RedirectRuleModal = new RedirectRuleModalState
        {
            IsEdit = true,
            RuleId = rule.Id,
            Description = rule.Description,
            Expression = rule.Expression,
            TargetUrlType = rule.TargetUrlType,
            TargetUrl = rule.TargetUrl,
            StatusCode = rule.StatusCode,
            PreserveQueryString = rule.PreserveQueryString,
            Enabled = rule.Enabled
        };
    }

    [RelayCommand]
    private async Task SaveRedirectRuleModalAsync()
    {
        if (RedirectRuleModal is null || ActiveZone is null) return;
        if (!EnsureRedirectRulesLoadedForActiveZone()) return;

        if (string.IsNullOrWhiteSpace(RedirectRuleModal.Description) ||
            string.IsNullOrWhiteSpace(RedirectRuleModal.Expression) ||
            string.IsNullOrWhiteSpace(RedirectRuleModal.TargetUrl))
        {
            ShowToast("Description, Expression, and Target URL are required.", "warning");
            return;
        }

        RedirectRuleModal.IsBusy = true;
        try
        {
            var (_, token) = ResolveActiveZoneToken();
            var list = RedirectRules.ToList();

            var nextRule = new RedirectRuleInfo
            {
                Id = RedirectRuleModal.IsEdit && !string.IsNullOrWhiteSpace(RedirectRuleModal.RuleId)
                    ? RedirectRuleModal.RuleId
                    : $"new-{Guid.NewGuid():N}",
                Description = RedirectRuleModal.Description.Trim(),
                Expression = RedirectRuleModal.Expression.Trim(),
                TargetUrlType = RedirectRuleModal.TargetUrlType,
                TargetUrl = RedirectRuleModal.TargetUrl.Trim(),
                StatusCode = RedirectRuleModal.StatusCode,
                PreserveQueryString = RedirectRuleModal.PreserveQueryString,
                Enabled = RedirectRuleModal.Enabled
            };

            if (RedirectRuleModal.IsEdit)
            {
                var idx = list.FindIndex(r => r.Id == nextRule.Id);
                if (idx >= 0) list[idx] = nextRule;
                else list.Add(nextRule);
            }
            else
            {
                list.Add(nextRule);
            }

            var saved = await _cf.SaveRedirectRulesAsync(token, ActiveZone.ZoneId, list);
            RedirectRules.Clear();
            foreach (var r in saved) RedirectRules.Add(r);
            _redirectRulesLoadedZoneId = ActiveZone.ZoneId;
            RedirectRuleModal = null;
            ShowToast("Single Redirect Rules saved.", "success");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (RedirectRuleModal is not null) RedirectRuleModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleRedirectRuleEnabledAsync(RedirectRuleInfo? rule)
    {
        if (rule is null || ActiveZone is null) return;
        if (!EnsureRedirectRulesLoadedForActiveZone())
        {
            // Kembalikan visual switch jika belum tervalidasi
            rule.Enabled = !rule.Enabled;
            RefreshRedirectRulesCollection();
            return;
        }

        await RunBusyAsync("Updating redirect rule state...", async () =>
        {
            try
            {
                var (_, token) = ResolveActiveZoneToken();
                var list = RedirectRules.ToList();
                var saved = await _cf.SaveRedirectRulesAsync(token, ActiveZone.ZoneId, list);
                RedirectRules.Clear();
                foreach (var r in saved) RedirectRules.Add(r);
                _redirectRulesLoadedZoneId = ActiveZone.ZoneId;
                ShowToast("Redirect rule updated.", "success");
            }
            catch
            {
                // Rollback visual ToggleSwitch agar sesuai state server
                rule.Enabled = !rule.Enabled;
                RefreshRedirectRulesCollection();
                throw;
            }
        });
    }

    private void RefreshRedirectRulesCollection()
    {
        var copy = RedirectRules.ToList();
        RedirectRules.Clear();
        foreach (var item in copy) RedirectRules.Add(item);
    }

    [RelayCommand]
    private void RequestDeleteRedirectRule(RedirectRuleInfo? rule)
    {
        if (rule is null || ActiveZone is null) return;
        if (!EnsureRedirectRulesLoadedForActiveZone()) return;

        ConfirmModal = new ConfirmModalState
        {
            Title = "Delete Redirect Rule",
            Message = "Remove this Single Redirect Rule from Cloudflare?",
            Highlight = rule.Description,
            ConfirmLabel = "Delete Rule",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                var (_, token) = ResolveActiveZoneToken();
                var remaining = RedirectRules.Where(r => r.Id != rule.Id).ToList();
                var saved = await _cf.SaveRedirectRulesAsync(token, ActiveZone.ZoneId, remaining);
                RedirectRules.Clear();
                foreach (var r in saved) RedirectRules.Add(r);
                _redirectRulesLoadedZoneId = ActiveZone.ZoneId;
                ShowToast("Redirect rule deleted.", "success");
            }
        };
    }

    [RelayCommand]
    private async Task RunDnsPropagationCheckAsync()
    {
        var host = string.IsNullOrWhiteSpace(DiagHostname) ? ActiveZone?.Name : DiagHostname;
        if (string.IsNullOrWhiteSpace(host))
        {
            ShowToast("Enter a domain or hostname to check DNS propagation.", "warning");
            return;
        }

        IsDiagRunning = true;
        try
        {
            DiagResult = await _dnsDiag.CheckAsync(host, DiagRecordType);
            ShowToast($"DNS propagation check complete for {host} ({DiagRecordType}).", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            IsDiagRunning = false;
        }
    }

    // ==================== CONFIRM MODAL EXECUTION ====================

    [RelayCommand]
    private async Task ExecuteConfirmModalAsync()
    {
        if (ConfirmModal is null) return;
        var modal = ConfirmModal;
        modal.IsBusy = true;
        try
        {
            if (modal.OnConfirmAsync is not null)
            {
                await modal.OnConfirmAsync();
            }
            ConfirmModal = null;
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            modal.IsBusy = false;
        }
    }

    // ==================== BUSY WRAPPER & LIFECYCLE ====================

    private void ApplyApiTimeoutSetting()
    {
        var seconds = Math.Clamp(Settings.ApiTimeoutSeconds, 5, 120);
        Settings.ApiTimeoutSeconds = seconds;
        _cf.RequestTimeout = TimeSpan.FromSeconds(seconds);
    }

    private async Task RunBusyAsync(string statusText, Func<Task> action, CancellationToken ct = default)
    {
        _activeBusyCount++;
        IsBusy = true;
        BusyStatusText = statusText;
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Pembatalan halus saat berpindah halaman — jangan tampilkan error
        }
        catch (Exception ex)
        {
            _logger.Error("Action", ex.Message);
            ShowToast(ex.Message, "error");
        }
        finally
        {
            _activeBusyCount = Math.Max(0, _activeBusyCount - 1);
            if (_activeBusyCount == 0)
            {
                IsBusy = false;
                BusyStatusText = string.Empty;
                ShowProgressStrip = false;
                ProgressValue = 0;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _logger.EntryAdded -= OnLogEntryAdded;
        _logger.LogsCleared -= OnLogsCleared;
        _cloudflaredRunner.StatusChanged -= OnLocalTunnelStatusChanged;

        CancelAndDispose(ref _autoRefreshCts);
        CancelAndDispose(ref _pageLoadCts);
        CancelAndDispose(ref _tokenRevealCts);
    }

    private static void CancelAndDispose(ref CancellationTokenSource? field)
    {
        var cts = Interlocked.Exchange(ref field, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }
}
