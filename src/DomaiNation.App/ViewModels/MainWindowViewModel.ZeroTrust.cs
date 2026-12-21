using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Tunnel;

namespace DomaiNation.App.ViewModels;

/// <summary>
/// Bagian kedua MainWindowViewModel: Zero Trust Tunnels, Local cloudflared Runner,
/// Inspector Panel, Command Palette (Ctrl+K), Live Logs, Settings, dan SHA-256 Self-Updater.
/// </summary>
public sealed partial class MainWindowViewModel
{
    // ==================== ZERO TRUST & TUNNELS STATE ====================

    public ObservableCollection<CloudflareTunnelInfo> Tunnels { get; } = [];
    public ObservableCollection<CloudflareTunnelInfo> FilteredTunnels { get; } = [];
    public ObservableCollection<TunnelIngressRuleInfo> ActiveTunnelIngress { get; } = [];
    public ObservableCollection<TunnelRouteInfo> ActiveTunnelRoutes { get; } = [];
    public ObservableCollection<ZeroTrustAccessAppInfo> AccessApplications { get; } = [];
    public ObservableCollection<string> ZeroTrustErrors { get; } = [];

    [ObservableProperty] private string _zeroTrustSearchQuery = string.Empty;
    [ObservableProperty] private AccountFilterOption? _zeroTrustAccountFilter;
    [ObservableProperty] private CloudflareTunnelInfo? _selectedTunnel;
    [ObservableProperty] private TunnelConfigInfo? _selectedTunnelConfig;
    [ObservableProperty] private string _zeroTrustViewTab = "tunnels"; // tunnels | access
    [ObservableProperty] private string _tunnelDetailTab = "hostnames"; // hostnames | routes | install
    [ObservableProperty] private string _installOsTab = "windows"; // windows | docker | linux | macos
    [ObservableProperty] private string _selectedTunnelToken = string.Empty;
    [ObservableProperty] private bool _isTunnelTokenRevealed;
    [ObservableProperty] private string _installCommandPreview = string.Empty;
    [ObservableProperty] private LocalTunnelProcessStatus _localTunnelStatus = new();

    public bool HasSelectedTunnel => SelectedTunnel is not null;

    partial void OnSelectedTunnelChanged(CloudflareTunnelInfo? value)
    {
        OnPropertyChanged(nameof(HasSelectedTunnel));
        if (value is not null)
        {
            InspectTunnel(value);
        }
    }

    partial void OnZeroTrustSearchQueryChanged(string value) => RefreshFilteredTunnels();
    partial void OnZeroTrustAccountFilterChanged(AccountFilterOption? value) => RefreshFilteredTunnels();
    partial void OnInstallOsTabChanged(string value) => RebuildInstallCommandPreview();
    partial void OnSelectedTunnelTokenChanged(string value) => RebuildInstallCommandPreview();
    partial void OnIsTunnelTokenRevealedChanged(bool value) => RebuildInstallCommandPreview();

    [RelayCommand]
    private void SetZeroTrustViewTab(string? tab)
    {
        if (!string.IsNullOrWhiteSpace(tab)) ZeroTrustViewTab = tab;
    }

    [RelayCommand]
    private void SetTunnelDetailTab(string? tab)
    {
        if (!string.IsNullOrWhiteSpace(tab)) TunnelDetailTab = tab;
    }

    [RelayCommand]
    private void SetInstallOsTab(string? os)
    {
        if (!string.IsNullOrWhiteSpace(os)) InstallOsTab = os;
    }

    [RelayCommand]
    public async Task LoadTunnelsAsync(CancellationToken ct = default)
    {
        if (Accounts.Count == 0)
        {
            Tunnels.Clear();
            FilteredTunnels.Clear();
            AccessApplications.Clear();
            return;
        }

        await RunBusyAsync("Loading Cloudflare Zero Trust Tunnels...", async () =>
        {
            var loadedTunnels = new List<CloudflareTunnelInfo>();
            var loadedApps = new List<ZeroTrustAccessAppInfo>();
            var errors = new List<string>();
            var accountsModified = false;

            foreach (var acc in Accounts.ToList())
            {
                if (ct.IsCancellationRequested) return;

                string token;
                try
                {
                    token = _protector.Unprotect(acc.EncryptedTokenBase64);
                }
                catch (Exception ex)
                {
                    errors.Add($"{acc.Label}: {ex.Message}");
                    continue;
                }

                // Kumpulkan semua Cloudflare Account ID milik token ini (termasuk auto-detect bila belum tersimpan)
                var cfAccIds = new List<string>();
                if (!string.IsNullOrWhiteSpace(acc.CfAccountId)) cfAccIds.Add(acc.CfAccountId);
                foreach (var det in acc.DetectedAccounts)
                {
                    if (!string.IsNullOrWhiteSpace(det.Id) && !cfAccIds.Contains(det.Id, StringComparer.OrdinalIgnoreCase))
                    {
                        cfAccIds.Add(det.Id);
                    }
                }
                foreach (var z in AllZones.Where(z => z.AccountRecordId == acc.Id && !string.IsNullOrWhiteSpace(z.CfAccountId)))
                {
                    if (!cfAccIds.Contains(z.CfAccountId!, StringComparer.OrdinalIgnoreCase))
                    {
                        cfAccIds.Add(z.CfAccountId!);
                    }
                }

                // Auto-detect lewat API bila CfAccountId belum terisi
                if (cfAccIds.Count == 0)
                {
                    try
                    {
                        var verify = await _cf.VerifyTokenAsync(token, ct);
                        foreach (var det in verify.Accounts)
                        {
                            if (!string.IsNullOrWhiteSpace(det.Id) && !cfAccIds.Contains(det.Id, StringComparer.OrdinalIgnoreCase))
                            {
                                cfAccIds.Add(det.Id);
                            }
                        }

                        if (verify.Accounts.Count > 0)
                        {
                            acc.DetectedAccounts = verify.Accounts;
                            acc.CfAccountId = verify.Accounts[0].Id;
                            acc.CfAccountName = verify.Accounts[0].Name;
                            accountsModified = true;
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        return;
                    }
                    catch
                    {
                        // Lanjutkan ke fallback list zones
                    }
                }

                if (cfAccIds.Count == 0)
                {
                    try
                    {
                        var zones = await _cf.ListZonesAsync(token, acc, ct);
                        var firstAcc = zones.FirstOrDefault(z => !string.IsNullOrWhiteSpace(z.CfAccountId));
                        if (firstAcc is not null)
                        {
                            cfAccIds.Add(firstAcc.CfAccountId!);
                            acc.CfAccountId = firstAcc.CfAccountId;
                            acc.CfAccountName = firstAcc.CfAccountName;
                            accountsModified = true;
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        return;
                    }
                    catch
                    {
                        // Akan dicatat pada pesan peringatan di bawah
                    }
                }

                if (cfAccIds.Count == 0)
                {
                    errors.Add($"{acc.Label}: Missing Cloudflare Account ID (add Account Settings:Read permission and verify token).");
                    continue;
                }

                foreach (var cfAccId in cfAccIds)
                {
                    try
                    {
                        var tunnels = await _cf.ListTunnelsAsync(token, cfAccId, acc, ct);
                        foreach (var t in tunnels)
                        {
                            if (loadedTunnels.All(x => !string.Equals(x.Id, t.Id, StringComparison.OrdinalIgnoreCase)))
                            {
                                loadedTunnels.Add(t);
                            }
                        }

                        var apps = await _cf.ListAccessApplicationsAsync(token, cfAccId, acc, ct);
                        foreach (var app in apps)
                        {
                            if (loadedApps.All(x => !string.Equals(x.Id, app.Id, StringComparison.OrdinalIgnoreCase)))
                            {
                                loadedApps.Add(app);
                            }
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{acc.Label}: {ex.Message}");
                    }
                }
            }

            if (ct.IsCancellationRequested) return;

            if (accountsModified)
            {
                await PersistAccountsAsync();
            }

            Tunnels.Clear();
            foreach (var t in loadedTunnels) Tunnels.Add(t);

            AccessApplications.Clear();
            foreach (var app in loadedApps) AccessApplications.Add(app);

            ZeroTrustErrors.Clear();
            foreach (var err in errors) ZeroTrustErrors.Add(err);

            RefreshFilteredTunnels();
            UpdateKpiStats();
            LocalTunnelStatus = _cloudflaredRunner.GetStatus();
        }, ct);
    }

    private void RefreshFilteredTunnels()
    {
        var q = ZeroTrustSearchQuery.Trim();
        var accFilter = ZeroTrustAccountFilter?.Id ?? "ALL";
        FilteredTunnels.Clear();

        foreach (var t in Tunnels)
        {
            if (accFilter != "ALL" && !string.Equals(t.AccountRecordId, accFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(q) &&
                !t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !t.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !t.AccountLabel.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !t.Status.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredTunnels.Add(t);
        }
    }

    [RelayCommand]
    private async Task OpenTunnelDetailAsync(CloudflareTunnelInfo? tunnel)
    {
        if (tunnel is null) return;
        ResetSelectedTunnelDetails();
        SelectedTunnel = tunnel;
        TunnelDetailTab = "hostnames";

        await RefreshSelectedTunnelDetailAsync();
    }

    [RelayCommand]
    private async Task OpenTunnelInstallTabAsync(CloudflareTunnelInfo? tunnel)
    {
        if (tunnel is null) return;
        ResetSelectedTunnelDetails();
        SelectedTunnel = tunnel;
        TunnelDetailTab = "install";
        await RefreshSelectedTunnelDetailAsync();
    }

    private void ResetSelectedTunnelDetails()
    {
        SelectedTunnelConfig = null;
        SelectedTunnelToken = string.Empty;
        IsTunnelTokenRevealed = false;
        ActiveTunnelIngress.Clear();
        ActiveTunnelRoutes.Clear();
    }

    [RelayCommand]
    private void CloseTunnelDetail()
    {
        SelectedTunnel = null;
        ResetSelectedTunnelDetails();
    }

    [RelayCommand]
    private async Task RefreshSelectedTunnelDetailAsync()
    {
        if (SelectedTunnel is null) return;
        var tunnelSnapshot = SelectedTunnel;
        await RunBusyAsync($"Loading configuration for tunnel '{tunnelSnapshot.Name}'...", async () =>
        {
            var (_, token) = ResolveAccountAndToken(tunnelSnapshot.AccountRecordId);
            var cfg = await _cf.GetTunnelConfigAsync(token, tunnelSnapshot.CfAccountId, tunnelSnapshot.Id);
            if (SelectedTunnel?.Id != tunnelSnapshot.Id) return;

            SelectedTunnelConfig = cfg;

            ActiveTunnelIngress.Clear();
            foreach (var r in cfg.Ingress) ActiveTunnelIngress.Add(r);

            try
            {
                var routes = await _cf.ListTunnelRoutesAsync(token, tunnelSnapshot.CfAccountId, tunnelSnapshot.Id);
                if (SelectedTunnel?.Id != tunnelSnapshot.Id) return;
                ActiveTunnelRoutes.Clear();
                foreach (var rt in routes) ActiveTunnelRoutes.Add(rt);
            }
            catch
            {
                ActiveTunnelRoutes.Clear();
            }

            try
            {
                var tunnelToken = await _cf.GetTunnelTokenAsync(token, tunnelSnapshot.CfAccountId, tunnelSnapshot.Id);
                if (SelectedTunnel?.Id != tunnelSnapshot.Id) return;
                SelectedTunnelToken = tunnelToken;
            }
            catch
            {
                SelectedTunnelToken = string.Empty;
            }

            RebuildInstallCommandPreview();
            LocalTunnelStatus = _cloudflaredRunner.GetStatus();
        });
    }

    private void RebuildInstallCommandPreview()
    {
        var tok = string.IsNullOrWhiteSpace(SelectedTunnelToken)
            ? "<TUNNEL_TOKEN>"
            : (IsTunnelTokenRevealed ? SelectedTunnelToken : Core.Services.Security.SecretMasker.MaskToken(SelectedTunnelToken));

        InstallCommandPreview = InstallOsTab switch
        {
            "docker" => $"docker run -d --name cloudflared-tunnel --restart unless-stopped cloudflare/cloudflared:latest tunnel --no-autoupdate run --token {tok}",
            "linux" => $"curl -fsSL https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-linux-amd64.deb -o cloudflared.deb && sudo dpkg -i cloudflared.deb\nsudo cloudflared service install {tok}",
            "macos" => $"brew install cloudflared\nsudo cloudflared service install {tok}",
            _ => $"winget install --id Cloudflare.cloudflared\ncloudflared.exe tunnel --no-autoupdate run --token {tok}"
        };
    }

    [RelayCommand]
    private void ToggleRevealTunnelToken() => IsTunnelTokenRevealed = !IsTunnelTokenRevealed;

    [RelayCommand]
    private async Task CopyTunnelTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedTunnelToken))
        {
            ShowToast("Tunnel token is not available.", "warning");
            return;
        }
        await CopySensitiveTextAsync(SelectedTunnelToken, "Tunnel token");
    }

    [RelayCommand]
    private async Task CopyInstallCommandAsync()
    {
        var rawTok = string.IsNullOrWhiteSpace(SelectedTunnelToken) ? "<TUNNEL_TOKEN>" : SelectedTunnelToken;
        var cmd = InstallOsTab switch
        {
            "docker" => $"docker run -d --name cloudflared-tunnel --restart unless-stopped cloudflare/cloudflared:latest tunnel --no-autoupdate run --token {rawTok}",
            "linux" => $"sudo cloudflared service install {rawTok}",
            "macos" => $"sudo cloudflared service install {rawTok}",
            _ => $"cloudflared.exe tunnel --no-autoupdate run --token {rawTok}"
        };
        await CopySensitiveTextAsync(cmd, "Install command");
    }

    [RelayCommand]
    private void OpenCreateTunnelModal()
    {
        if (SelectableAccounts.Count == 0)
        {
            ShowToast("Add a Cloudflare account first.", "warning");
            return;
        }

        CreateTunnelModal = new CreateTunnelModalState
        {
            SelectedAccount = SelectableAccounts[0]
        };
    }

    [RelayCommand]
    private async Task SubmitCreateTunnelModalAsync()
    {
        if (CreateTunnelModal is null) return;
        var name = CreateTunnelModal.TunnelName.Trim();
        var accOpt = CreateTunnelModal.SelectedAccount;

        if (string.IsNullOrWhiteSpace(name) || accOpt is null || accOpt.Id == "ALL")
        {
            ShowToast("Select an account and enter a tunnel name.", "warning");
            return;
        }

        CreateTunnelModal.IsBusy = true;
        try
        {
            var (account, token) = ResolveAccountAndToken(accOpt.Id);
            var cfAccId = account.CfAccountId ?? AllZones.FirstOrDefault(z => z.AccountRecordId == account.Id)?.CfAccountId
                ?? throw new InvalidOperationException("Account ID not detected. Verify token with Account Settings:Read permission.");

            var created = await _cf.CreateTunnelAsync(token, cfAccId, name, account);
            CreateTunnelModal = null;
            ShowToast($"Created tunnel '{created.Name}'.", "success");
            await LoadTunnelsAsync();
            await OpenTunnelDetailAsync(created);
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (CreateTunnelModal is not null) CreateTunnelModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private void RequestDeleteTunnel(CloudflareTunnelInfo? tunnel)
    {
        if (tunnel is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Delete Cloudflare Tunnel",
            Message = "This will clean active connectors and permanently delete the Cloudflare Tunnel.",
            Highlight = $"{tunnel.Name} ({tunnel.Id})",
            ConfirmLabel = "Delete Tunnel",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                if (LocalTunnelStatus.IsRunning && LocalTunnelStatus.TunnelId == tunnel.Id)
                {
                    _cloudflaredRunner.StopTunnel();
                }

                var (_, token) = ResolveAccountAndToken(tunnel.AccountRecordId);
                await _cf.DeleteTunnelAsync(token, tunnel.CfAccountId, tunnel.Id, forceCleanConnections: true);
                if (SelectedTunnel?.Id == tunnel.Id) CloseTunnelDetail();
                ShowToast($"Deleted tunnel '{tunnel.Name}'.", "success");
                await LoadTunnelsAsync();
            }
        };
    }

    // Public Hostname (Ingress) CRUD + Auto DNS CNAME Proxied
    [RelayCommand]
    private void OpenAddTunnelHostnameModal()
    {
        if (SelectedTunnel is null) return;
        var defaultHost = ActiveZone is not null ? $"app.{ActiveZone.Name}" : string.Empty;
        TunnelHostnameModal = new TunnelHostnameModalState
        {
            IsEdit = false,
            Hostname = defaultHost,
            Protocol = "http://",
            ServiceTarget = "localhost:8080",
            AutoSyncDnsCname = true
        };
    }

    [RelayCommand]
    private void OpenEditTunnelHostnameModal(TunnelIngressRuleInfo? rule)
    {
        if (rule is null || SelectedTunnel is null) return;
        var idx = ActiveTunnelIngress.IndexOf(rule);
        var (proto, target) = SplitServiceUrl(rule.Service);

        TunnelHostnameModal = new TunnelHostnameModalState
        {
            IsEdit = true,
            EditIndex = idx,
            OriginalOriginRequest = rule.OriginRequest?.Clone(),
            Hostname = rule.Hostname,
            Path = rule.Path ?? string.Empty,
            Protocol = proto,
            ServiceTarget = target,
            NoTlsVerify = rule.OriginRequest?.NoTlsVerify ?? false,
            AutoSyncDnsCname = true
        };
    }

    private static (string Proto, string Target) SplitServiceUrl(string service)
    {
        foreach (var proto in TunnelHostnameModalState.Protocols)
        {
            if (service.StartsWith(proto, StringComparison.OrdinalIgnoreCase))
            {
                return (proto, service[proto.Length..]);
            }
        }
        return ("http://", service);
    }

    [RelayCommand]
    private async Task SaveTunnelHostnameModalAsync()
    {
        if (TunnelHostnameModal is null || SelectedTunnel is null) return;
        var host = TunnelHostnameModal.Hostname.Trim().ToLowerInvariant();
        var target = TunnelHostnameModal.ServiceTarget.Trim();

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(target))
        {
            ShowToast("Public Hostname and Service Target are required.", "warning");
            return;
        }

        TunnelHostnameModal.IsBusy = true;
        try
        {
            var (_, token) = ResolveAccountAndToken(SelectedTunnel.AccountRecordId);
            var fullService = target.Contains("://", StringComparison.Ordinal) ? target : $"{TunnelHostnameModal.Protocol}{target}";

            var list = ActiveTunnelIngress.ToList();
            string? previousHost = null;
            TunnelOriginRequestInfo? existingOrigin = TunnelHostnameModal.OriginalOriginRequest?.Clone();
            if (TunnelHostnameModal.IsEdit && TunnelHostnameModal.EditIndex >= 0 && TunnelHostnameModal.EditIndex < list.Count)
            {
                previousHost = list[TunnelHostnameModal.EditIndex].Hostname;
                existingOrigin ??= list[TunnelHostnameModal.EditIndex].OriginRequest?.Clone();
            }

            TunnelOriginRequestInfo? mergedOrigin;
            if (existingOrigin is not null)
            {
                existingOrigin.NoTlsVerify = TunnelHostnameModal.NoTlsVerify;
                mergedOrigin = existingOrigin.HasAnySetting ? existingOrigin : null;
            }
            else
            {
                mergedOrigin = TunnelHostnameModal.NoTlsVerify ? new TunnelOriginRequestInfo { NoTlsVerify = true } : null;
            }

            var rule = new TunnelIngressRuleInfo
            {
                Hostname = host,
                Path = string.IsNullOrWhiteSpace(TunnelHostnameModal.Path) ? null : TunnelHostnameModal.Path.Trim(),
                Service = fullService,
                OriginRequest = mergedOrigin
            };

            if (TunnelHostnameModal.IsEdit && TunnelHostnameModal.EditIndex >= 0 && TunnelHostnameModal.EditIndex < list.Count)
            {
                list[TunnelHostnameModal.EditIndex] = rule;
            }
            else
            {
                list.Add(rule);
            }

            var fallback = SelectedTunnelConfig?.FallbackService ?? "http_status:404";
            await _cf.PutTunnelConfigAsync(token, SelectedTunnel.CfAccountId, SelectedTunnel.Id, list, fallback);

            // Auto-create / update / cleanup DNS CNAME -> <tunnel-id>.cfargotunnel.com (Proxied)
            var syncRes = new TunnelDnsSyncResult();
            if (TunnelHostnameModal.AutoSyncDnsCname)
            {
                var remainingUsesPrev = !string.IsNullOrWhiteSpace(previousHost) &&
                    list.Any(r => r.Hostname.Equals(previousHost, StringComparison.OrdinalIgnoreCase));

                syncRes = await TunnelDnsSyncService.SyncHostnameCnameAsync(
                    _cf,
                    token,
                    AllZones.ToList(),
                    SelectedTunnel,
                    host,
                    previousHost,
                    remainingUsesPrev,
                    _logger);
            }

            var activeTunnel = SelectedTunnel;
            TunnelHostnameModal = null;
            ShowToast(
                $"Saved Public Hostname {host}{syncRes.SummaryNote}.",
                syncRes.HasPartialFailure ? "warning" : "success");
            await RefreshSelectedTunnelDetailAsync();

            if (syncRes.HasConflictingCname && activeTunnel is not null)
            {
                var conflictingTarget = syncRes.ConflictingRecordTarget ?? "another target";
                var tunnelTarget = $"{activeTunnel.Id}.cfargotunnel.com";
                ConfirmModal = new ConfirmModalState
                {
                    Title = "Take Over Existing CNAME?",
                    Message = $"An existing CNAME record for '{host}' already points to '{conflictingTarget}'. Overwrite it to route traffic to this Cloudflare Tunnel instead?",
                    Highlight = $"{host} -> {tunnelTarget}",
                    ConfirmLabel = "Overwrite CNAME",
                    IsDanger = true,
                    OnConfirmAsync = async () =>
                    {
                        var (_, confirmToken) = ResolveAccountAndToken(activeTunnel.AccountRecordId);
                        var takeoverRes = await TunnelDnsSyncService.SyncHostnameCnameAsync(
                            _cf,
                            confirmToken,
                            AllZones.ToList(),
                            activeTunnel,
                            host,
                            logger: _logger,
                            allowOverwriteConflictingCname: true);

                        ShowToast(
                            takeoverRes.HasPartialFailure
                                ? $"Failed to overwrite CNAME for {host}: {takeoverRes.WarningMessage}"
                                : $"Updated DNS CNAME {host} -> {tunnelTarget}.",
                            takeoverRes.HasPartialFailure ? "warning" : "success");
                    }
                };
            }
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (TunnelHostnameModal is not null) TunnelHostnameModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private void RequestDeleteTunnelHostname(TunnelIngressRuleInfo? rule)
    {
        if (rule is null || SelectedTunnel is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Remove Public Hostname",
            Message = "Remove this ingress rule from the Cloudflare Tunnel configuration?",
            Highlight = $"{rule.Hostname} -> {rule.Service}",
            ConfirmLabel = "Remove Hostname",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                var (_, token) = ResolveAccountAndToken(SelectedTunnel.AccountRecordId);
                var remaining = ActiveTunnelIngress.Where(r => r != rule).ToList();
                var fallback = SelectedTunnelConfig?.FallbackService ?? "http_status:404";
                await _cf.PutTunnelConfigAsync(token, SelectedTunnel.CfAccountId, SelectedTunnel.Id, remaining, fallback);

                var stillUsed = remaining.Any(r => r.Hostname.Equals(rule.Hostname, StringComparison.OrdinalIgnoreCase));
                var cleanup = await TunnelDnsSyncService.CleanupDeletedHostnameCnameAsync(
                    _cf,
                    token,
                    AllZones.ToList(),
                    SelectedTunnel,
                    rule.Hostname,
                    stillUsed,
                    _logger);

                ShowToast(
                    $"Removed Public Hostname {rule.Hostname}{cleanup.SummaryNote}.",
                    cleanup.HasPartialFailure ? "warning" : "success");
                await RefreshSelectedTunnelDetailAsync();
            }
        };
    }

    // Private CIDR Routes CRUD
    [RelayCommand]
    private void OpenAddTunnelRouteModal()
    {
        if (SelectedTunnel is null) return;
        TunnelRouteModal = new TunnelRouteModalState();
    }

    [RelayCommand]
    private async Task SaveTunnelRouteModalAsync()
    {
        if (TunnelRouteModal is null || SelectedTunnel is null) return;
        if (string.IsNullOrWhiteSpace(TunnelRouteModal.NetworkCidr))
        {
            ShowToast("CIDR network (e.g. 10.0.0.0/24) is required.", "warning");
            return;
        }

        TunnelRouteModal.IsBusy = true;
        try
        {
            var (_, token) = ResolveAccountAndToken(SelectedTunnel.AccountRecordId);
            await _cf.CreateTunnelRouteAsync(token, SelectedTunnel.CfAccountId, TunnelRouteModal.NetworkCidr, SelectedTunnel.Id, TunnelRouteModal.Comment);
            TunnelRouteModal = null;
            ShowToast("Private CIDR route added.", "success");
            await RefreshSelectedTunnelDetailAsync();
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "error");
        }
        finally
        {
            if (TunnelRouteModal is not null) TunnelRouteModal.IsBusy = false;
        }
    }

    [RelayCommand]
    private void RequestDeleteTunnelRoute(TunnelRouteInfo? route)
    {
        if (route is null || SelectedTunnel is null) return;
        ConfirmModal = new ConfirmModalState
        {
            Title = "Delete Private CIDR Route",
            Message = "Remove this private network CIDR route from the tunnel?",
            Highlight = route.Network,
            ConfirmLabel = "Delete Route",
            IsDanger = true,
            OnConfirmAsync = async () =>
            {
                var (_, token) = ResolveAccountAndToken(SelectedTunnel.AccountRecordId);
                await _cf.DeleteTunnelRouteAsync(token, SelectedTunnel.CfAccountId, route.Id);
                ShowToast($"Removed CIDR route {route.Network}.", "success");
                await RefreshSelectedTunnelDetailAsync();
            }
        };
    }

    // Local cloudflared.exe Runner
    [RelayCommand]
    private async Task StartLocalCloudflaredAsync(CloudflareTunnelInfo? tunnel)
    {
        var target = tunnel ?? SelectedTunnel;
        if (target is null) return;

        await RunBusyAsync($"Starting local cloudflared for '{target.Name}'...", async () =>
        {
            var tokenStr = SelectedTunnel?.Id == target.Id && !string.IsNullOrWhiteSpace(SelectedTunnelToken)
                ? SelectedTunnelToken
                : await _cf.GetTunnelTokenAsync(ResolveAccountAndToken(target.AccountRecordId).Token, target.CfAccountId, target.Id);

            _cloudflaredRunner.StartTunnel(target.Id, target.Name, tokenStr, Settings.CloudflaredPath);
            LogDrawerVisible = true;
            ShowToast($"Local cloudflared started for '{target.Name}'. Check Live Logs.", "success");
        });
    }

    [RelayCommand]
    private void StopLocalCloudflared()
    {
        _cloudflaredRunner.StopTunnel();
        ShowToast("Local cloudflared process stopped.", "info");
    }

    private void OnLocalTunnelStatusChanged(object? sender, LocalTunnelProcessStatus status)
    {
        Dispatcher.UIThread.Post(() => LocalTunnelStatus = status);
    }

    // ==================== INSPECTOR PANEL ====================

    public void InspectZone(ZoneInfo zone)
    {
        InspectorTitle = zone.Name;
        InspectorSubtitle = $"Cloudflare Zone · {zone.AccountLabel}";
        InspectorBadgeText = zone.Status.ToUpperInvariant();
        InspectorBadgeStatus = zone.Status;

        InspectorFields.Clear();
        InspectorFields.Add(new InspectorField { Label = "ZONE ID", Value = zone.ZoneId, CanCopy = true });
        InspectorFields.Add(new InspectorField { Label = "ACCOUNT", Value = zone.AccountLabel });
        InspectorFields.Add(new InspectorField { Label = "PLAN", Value = zone.PlanName });
        InspectorFields.Add(new InspectorField { Label = "SSL MODE", Value = zone.SslMode.ToUpperInvariant() });
        InspectorFields.Add(new InspectorField { Label = "DEV MODE", Value = zone.IsDevelopmentMode ? "Active" : "Off" });
        for (var i = 0; i < zone.NameServers.Count; i++)
        {
            InspectorFields.Add(new InspectorField { Label = $"NAMESERVER {i + 1}", Value = zone.NameServers[i], CanCopy = true });
        }
    }

    [RelayCommand]
    public void InspectDnsRecord(DnsRecordInfo? record)
    {
        if (record is null) return;
        InspectorVisible = true;
        InspectorTitle = record.Name;
        InspectorSubtitle = $"DNS Record ({record.Type})";
        InspectorBadgeText = record.Proxied ? "PROXIED" : "DNS ONLY";
        InspectorBadgeStatus = record.Proxied ? "warning" : "neutral";

        InspectorFields.Clear();
        InspectorFields.Add(new InspectorField { Label = "RECORD ID", Value = record.Id, CanCopy = true });
        InspectorFields.Add(new InspectorField { Label = "TYPE", Value = record.Type });
        InspectorFields.Add(new InspectorField { Label = "NAME", Value = record.Name, CanCopy = true });
        InspectorFields.Add(new InspectorField { Label = "CONTENT", Value = record.Content, CanCopy = true });
        InspectorFields.Add(new InspectorField { Label = "TTL", Value = record.TtlDisplay });
        if (record.Priority.HasValue)
        {
            InspectorFields.Add(new InspectorField { Label = "PRIORITY", Value = record.Priority.Value.ToString() });
        }
        if (!string.IsNullOrWhiteSpace(record.Comment))
        {
            InspectorFields.Add(new InspectorField { Label = "COMMENT", Value = record.Comment });
        }
    }

    public void InspectTunnel(CloudflareTunnelInfo tunnel)
    {
        InspectorTitle = tunnel.Name;
        InspectorSubtitle = $"Cloudflare Tunnel · {tunnel.AccountLabel}";
        InspectorBadgeText = tunnel.Status.ToUpperInvariant();
        InspectorBadgeStatus = tunnel.Status;

        InspectorFields.Clear();
        InspectorFields.Add(new InspectorField { Label = "TUNNEL ID", Value = tunnel.Id, CanCopy = true });
        InspectorFields.Add(new InspectorField { Label = "CNAME TARGET", Value = $"{tunnel.Id}.cfargotunnel.com", CanCopy = true });
        InspectorFields.Add(new InspectorField { Label = "CONNECTORS", Value = tunnel.ConnectorsSummary });
        InspectorFields.Add(new InspectorField { Label = "CONFIG MODE", Value = tunnel.RemoteConfig ? "Cloudflare Remote" : "Local Config" });
        InspectorFields.Add(new InspectorField { Label = "ACCOUNT ID", Value = tunnel.CfAccountId, CanCopy = true });
    }

    [RelayCommand]
    public void InspectAccount(CloudflareAccountRecord? account)
    {
        if (account is null) return;
        InspectorTitle = account.Label;
        InspectorSubtitle = "Cloudflare API Token Account";
        InspectorBadgeText = account.Status.ToUpperInvariant();
        InspectorBadgeStatus = account.Status;

        InspectorFields.Clear();
        InspectorFields.Add(new InspectorField { Label = "TOKEN MASKED", Value = account.TokenHint });
        InspectorFields.Add(new InspectorField { Label = "CF ACCOUNT ID", Value = account.DisplayAccountId, CanCopy = !string.IsNullOrWhiteSpace(account.CfAccountId) });
        InspectorFields.Add(new InspectorField { Label = "CF ACCOUNT NAME", Value = account.CfAccountName ?? "-" });
        InspectorFields.Add(new InspectorField { Label = "ZONES CACHED", Value = account.ZoneCount.ToString() });
        InspectorFields.Add(new InspectorField { Label = "STORAGE", Value = "Windows DPAPI (./data/accounts.json)" });
    }

    // ==================== COMMAND PALETTE (CTRL+K) ====================

    [RelayCommand]
    public void ToggleCommandPalette()
    {
        IsCommandPaletteOpen = !IsCommandPaletteOpen;
        if (IsCommandPaletteOpen)
        {
            CommandPaletteQuery = string.Empty;
            RefreshCommandPaletteItems();
        }
    }

    private void RefreshCommandPaletteItems()
    {
        var all = new List<CommandPaletteItem>();

        // 1. Zones
        foreach (var z in AllZones)
        {
            var zoneRef = z;
            all.Add(new CommandPaletteItem
            {
                Group = "DOMAINS",
                Label = z.Name,
                Meta = $"{z.AccountLabel} · {z.Status}",
                BadgeColor = z.AccountBadgeColor,
                ShowBadgeDot = true,
                Execute = () => _ = NavigateToAsync(AppRoute.DomainDns, zoneRef)
            });
        }

        // 2. Cached DNS Records
        foreach (var kv in _dnsCacheByZone)
        {
            var zone = AllZones.FirstOrDefault(z => z.ZoneId == kv.Key);
            if (zone is null) continue;
            foreach (var rec in kv.Value.Take(50))
            {
                var zRef = zone;
                all.Add(new CommandPaletteItem
                {
                    Group = "DNS CACHE",
                    Label = $"{rec.Type} {rec.Name} -> {rec.Content}",
                    Meta = zone.Name,
                    Execute = () => _ = NavigateToAsync(AppRoute.DomainDns, zRef)
                });
            }
        }

        // 3. Navigation Pages
        var pages = new (AppRoute Route, string Label, bool NeedsZone)[]
        {
            (AppRoute.Overview, "Workspace Overview", false),
            (AppRoute.Domains, "All Domains", false),
            (AppRoute.ZeroTrust, "Zero Trust & Cloudflare Tunnels", false),
            (AppRoute.DomainSummary, "Active Domain · Summary", true),
            (AppRoute.DomainDns, "Active Domain · DNS Records", true),
            (AppRoute.DomainSsl, "Active Domain · SSL / TLS", true),
            (AppRoute.DomainCaching, "Active Domain · Caching & Purge", true),
            (AppRoute.DomainSecurity, "Active Domain · Security & WAF", true),
            (AppRoute.DomainRedirects, "Active Domain · Rules & DNS Propagation", true),
            (AppRoute.Accounts, "Cloudflare Accounts (API Tokens)", false),
            (AppRoute.ApiTokenGuide, "API Token Setup Guide", false),
            (AppRoute.Logs, "Live Logs & Audit Trail", false),
            (AppRoute.Settings, "Portable Settings & About", false)
        };

        foreach (var p in pages)
        {
            if (p.NeedsZone && ActiveZone is null) continue;
            var r = p.Route;
            all.Add(new CommandPaletteItem
            {
                Group = "NAVIGATION",
                Label = p.Label,
                Meta = p.NeedsZone ? ActiveZone!.Name : "Page",
                Execute = () => _ = NavigateToAsync(r)
            });
        }

        var q = CommandPaletteQuery.Trim();
        var matched = string.IsNullOrEmpty(q)
            ? all.Take(25)
            : all.Where(i => i.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                             i.Meta.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                             i.Group.Contains(q, StringComparison.OrdinalIgnoreCase))
                 .Take(25);

        CommandPaletteItems.Clear();
        foreach (var item in matched) CommandPaletteItems.Add(item);
    }

    [RelayCommand]
    private void ExecutePaletteItem(CommandPaletteItem? item)
    {
        if (item is null) return;
        IsCommandPaletteOpen = false;
        item.Execute();
    }

    // ==================== LIVE LOGS & AUDIT ====================

    private void OnLogEntryAdded(object? sender, ActivityLogEntry entry)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _allLogs.Insert(0, entry);
            if (_allLogs.Count > 1000) _allLogs.RemoveAt(_allLogs.Count - 1);

            LiveLogs.Add(entry);
            if (LiveLogs.Count > 300) LiveLogs.RemoveAt(0);

            RecentLogs.Insert(0, entry);
            if (RecentLogs.Count > 8) RecentLogs.RemoveAt(RecentLogs.Count - 1);

            if (MatchesLogFilter(entry))
            {
                FilteredLogs.Insert(0, entry);
                if (FilteredLogs.Count > 500) FilteredLogs.RemoveAt(FilteredLogs.Count - 1);
            }
        });
    }

    private void OnLogsCleared(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _allLogs.Clear();
            LiveLogs.Clear();
            RecentLogs.Clear();
            FilteredLogs.Clear();
        });
    }

    private bool MatchesLogFilter(ActivityLogEntry entry)
    {
        if (!string.Equals(LogLevelFilter, "ALL", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(entry.LevelTag, LogLevelFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var q = LogSearchQuery.Trim();
        if (!string.IsNullOrEmpty(q) &&
            !entry.Message.Contains(q, StringComparison.OrdinalIgnoreCase) &&
            !entry.Source.Contains(q, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private void RefreshFilteredLogs()
    {
        FilteredLogs.Clear();
        foreach (var entry in _allLogs)
        {
            if (MatchesLogFilter(entry))
            {
                FilteredLogs.Add(entry);
                if (FilteredLogs.Count >= 500) break;
            }
        }
    }

    [RelayCommand]
    private void SetLogLevelFilter(string? level)
    {
        if (!string.IsNullOrWhiteSpace(level)) LogLevelFilter = level;
    }

    [RelayCommand]
    private void ClearLogs()
    {
        _logger.Clear();
        ShowToast("Cleared in-memory live logs.", "info");
    }

    [RelayCommand]
    private async Task ExportLogsAsync()
    {
        var text = string.Join(Environment.NewLine, _allLogs.Select(e => e.FormattedLine));
        await SaveExportTextAsync($"domaination-logs-{DateTime.Now:yyyyMMdd-HHmmss}.log", "Log File (*.log)", text);
    }

    // ==================== API TOKEN GUIDE ====================

    [RelayCommand]
    private async Task CopyTokenPermissionsChecklistAsync()
    {
        var lines = TokenGuidePermissions.Select(p =>
            $"- [{p.RequirementLabel}] {p.Scope} -> {p.Permission}: {p.Access} ({p.Purpose})");
        await CopyTextAsync(string.Join(Environment.NewLine, lines));
    }

    // ==================== SETTINGS & SELF-UPDATER ====================

    private void RefreshDetectedCloudflared()
    {
        var found = _cloudflaredRunner.DetectCloudflaredPath(Settings.CloudflaredPath);
        DetectedCloudflaredPath = string.IsNullOrWhiteSpace(found) ? "Not detected (place in ./data/bin/cloudflared.exe)" : found;
    }

    [RelayCommand]
    private async Task BrowseCloudflaredPathAsync()
    {
        if (BrowseExeDialogAsync is null) return;
        var selected = await BrowseExeDialogAsync();
        if (!string.IsNullOrWhiteSpace(selected))
        {
            Settings.CloudflaredPath = selected;
            OnPropertyChanged(nameof(Settings));
            RefreshDetectedCloudflared();
            await SaveSettingsAsync();
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (Settings.AutoRefreshIntervalSeconds < 0)
        {
            Settings.AutoRefreshIntervalSeconds = 0;
        }

        ApplyApiTimeoutSetting();
        await _storage.SaveSettingsAsync(Settings);
        RefreshDetectedCloudflared();
        StartAutoRefreshLoop();
        ShowToast("Portable settings saved to ./data/settings.json.", "success");
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        try
        {
            _storage.Paths.EnsureDirectories();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _storage.Paths.DataDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to open data folder: {ex.Message}", "error");
        }
    }

    private void StartAutoRefreshLoop()
    {
        var previous = Interlocked.Exchange(ref _autoRefreshCts, null);
        if (previous is not null)
        {
            try { previous.Cancel(); } catch { }
            previous.Dispose();
        }

        if (_disposed || Settings.AutoRefreshIntervalSeconds < 30) return;

        var cts = new CancellationTokenSource();
        _autoRefreshCts = cts;
        var interval = TimeSpan.FromSeconds(Settings.AutoRefreshIntervalSeconds);

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (_disposed) break;
                    if (Accounts.Count > 0 && !IsBusy)
                    {
                        await Dispatcher.UIThread.InvokeAsync(SyncAllZonesAsync);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal cancellation
            }
        });
    }

    [RelayCommand]
    public async Task CheckForUpdatesAsync(bool silent = false)
    {
        if (!silent)
        {
            ShowToast("Checking GitHub Releases for updates...", "info");
        }

        var res = await _updater.CheckForUpdateAsync(AppVersion);
        LatestUpdateResult = res;
        HasUpdateAvailable = res.IsUpdateAvailable;
        UpdateBadgeText = res.IsUpdateAvailable ? $"Update v{res.LatestVersion}" : string.Empty;

        if (!silent)
        {
            if (!string.IsNullOrWhiteSpace(res.ErrorMessage))
            {
                ShowToast($"Update check failed: {res.ErrorMessage}", "warning");
            }
            else if (res.IsUpdateAvailable)
            {
                OpenUpdateModal();
            }
            else
            {
                ShowToast($"DomaiNation v{AppVersion} is up to date.", "success");
            }
        }
    }

    [RelayCommand]
    private void OpenUpdateModal()
    {
        if (LatestUpdateResult is null) return;
        UpdateModal = new UpdateModalState
        {
            Release = LatestUpdateResult,
            ProgressStage = $"v{LatestUpdateResult.CurrentVersion} -> v{LatestUpdateResult.LatestVersion} ready for SHA-256 verified download."
        };
    }

    [RelayCommand]
    private async Task DownloadAndVerifyUpdateAsync()
    {
        if (UpdateModal is null) return;
        UpdateModal.IsDownloading = true;
        UpdateModal.ErrorMessage = null;

        var progress = new Progress<UpdateProgressInfo>(info =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (UpdateModal is not null)
                {
                    UpdateModal.ProgressPercent = info.Percent;
                    UpdateModal.ProgressStage = info.Stage;
                }
            });
        });

        try
        {
            var staged = await _updater.DownloadAndVerifyUpdateAsync(UpdateModal.Release, progress);
            UpdateModal.StagedExePath = staged;
            ShowToast("Update downloaded and SHA-256 verified.", "success");
        }
        catch (Exception ex)
        {
            UpdateModal.ErrorMessage = ex.Message;
            ShowToast($"Update failed: {ex.Message}", "error");
        }
        finally
        {
            if (UpdateModal is not null) UpdateModal.IsDownloading = false;
        }
    }

    [RelayCommand]
    private void ApplyUpdateAndRestart()
    {
        if (UpdateModal is null || string.IsNullOrWhiteSpace(UpdateModal.StagedExePath)) return;
        try
        {
            _cloudflaredRunner.StopTunnel();
            _updater.LaunchSelfReplaceAndRestart(UpdateModal.StagedExePath);
            RequestApplicationShutdown?.Invoke();
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to restart for update: {ex.Message}", "error");
        }
    }
}
