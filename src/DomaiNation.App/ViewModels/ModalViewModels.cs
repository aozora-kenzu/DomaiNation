using CommunityToolkit.Mvvm.ComponentModel;
using DomaiNation.Core.Models;

namespace DomaiNation.App.ViewModels;

public sealed partial class ConfirmModalState : ObservableObject
{
    [ObservableProperty] private string _title = "Confirm Action";
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private string _highlight = string.Empty;
    [ObservableProperty] private string _confirmLabel = "Confirm";
    [ObservableProperty] private bool _isDanger = true;
    [ObservableProperty] private bool _isBusy;

    public Func<Task>? OnConfirmAsync { get; init; }
}

public sealed partial class AccountFormModalState : ObservableObject
{
    public bool IsEdit { get; init; }
    public string? AccountId { get; init; }
    public string Title => IsEdit ? "Edit Cloudflare Account" : "Add Cloudflare Account";

    [ObservableProperty] private string _label = string.Empty;
    [ObservableProperty] private string _badgeColor = "#4c8bf5";
    [ObservableProperty] private string _apiToken = string.Empty;
    [ObservableProperty] private bool _verifyAndSync = true;
    [ObservableProperty] private bool _isBusy;

    public static string[] PresetColors =>
    [
        "#4c8bf5", "#3fb950", "#f38020", "#a371f7", "#e3b341", "#f85149", "#39c5cf"
    ];
}

public sealed partial class AddDomainModalState : ObservableObject
{
    [ObservableProperty] private AccountFilterOption? _selectedAccount;
    [ObservableProperty] private string _domainName = string.Empty;
    [ObservableProperty] private bool _isBusy;
}

public sealed partial class NameserversResultModalState : ObservableObject
{
    [ObservableProperty] private ZoneInfo _zone = new();
    [ObservableProperty] private bool _isChecking;
}

public sealed partial class DnsRecordModalState : ObservableObject
{
    public bool IsEdit { get; init; }
    public string? RecordId { get; init; }
    public string Title => IsEdit ? "Edit DNS Record" : "Add DNS Record";

    [ObservableProperty] private string _type = "A";
    [ObservableProperty] private string _name = "@";
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private int _ttl = 1;
    [ObservableProperty] private int _priority = 10;
    [ObservableProperty] private bool _proxied = true;
    [ObservableProperty] private string _comment = string.Empty;
    [ObservableProperty] private bool _isBusy;

    public bool ShowPriority => Type is "MX" or "SRV";
    public bool ShowProxyToggle => DnsRecordUpsertRequest.IsProxiableType(Type);

    partial void OnTypeChanged(string value)
    {
        OnPropertyChanged(nameof(ShowPriority));
        OnPropertyChanged(nameof(ShowProxyToggle));
    }

    public static string[] RecordTypes =>
        ["A", "AAAA", "CNAME", "TXT", "MX", "NS", "SRV", "CAA", "PTR", "HTTPS", "SVCB"];

    public static TtlOption[] TtlOptions =>
    [
        new() { Value = 1, Label = "Auto" },
        new() { Value = 60, Label = "1 min (60s)" },
        new() { Value = 120, Label = "2 min (120s)" },
        new() { Value = 300, Label = "5 min (300s)" },
        new() { Value = 600, Label = "10 min (600s)" },
        new() { Value = 1800, Label = "30 min (1800s)" },
        new() { Value = 3600, Label = "1 hour (3600s)" },
        new() { Value = 7200, Label = "2 hours (7200s)" },
        new() { Value = 43200, Label = "12 hours (43200s)" },
        new() { Value = 86400, Label = "1 day (86400s)" }
    ];
}

public sealed partial class DnsImportModalState : ObservableObject
{
    [ObservableProperty] private string _format = "BIND"; // BIND or JSON
    [ObservableProperty] private string _rawContent = string.Empty;
    [ObservableProperty] private bool _proxied;
    [ObservableProperty] private bool _isBusy;

    public static string[] Formats => ["BIND", "JSON"];
}

public sealed partial class CreateTunnelModalState : ObservableObject
{
    [ObservableProperty] private AccountFilterOption? _selectedAccount;
    [ObservableProperty] private string _tunnelName = string.Empty;
    [ObservableProperty] private bool _isBusy;
}

public sealed partial class TunnelHostnameModalState : ObservableObject
{
    public bool IsEdit { get; init; }
    public int EditIndex { get; init; } = -1;
    public TunnelOriginRequestInfo? OriginalOriginRequest { get; init; }
    public string Title => IsEdit ? "Edit Public Hostname" : "Add Public Hostname";

    [ObservableProperty] private string _hostname = string.Empty;
    [ObservableProperty] private string _path = string.Empty;
    [ObservableProperty] private string _protocol = "http://";
    [ObservableProperty] private string _serviceTarget = "localhost:8080";
    [ObservableProperty] private bool _noTlsVerify;
    [ObservableProperty] private bool _autoSyncDnsCname = true;
    [ObservableProperty] private bool _isBusy;

    public static string[] Protocols => ["http://", "https://", "tcp://", "ssh://", "rdp://", "smb://", "unix:"];
}

public sealed partial class TunnelRouteModalState : ObservableObject
{
    [ObservableProperty] private string _networkCidr = string.Empty;
    [ObservableProperty] private string _comment = string.Empty;
    [ObservableProperty] private bool _isBusy;
}

public sealed partial class IpRuleModalState : ObservableObject
{
    [ObservableProperty] private string _mode = "block";
    [ObservableProperty] private string _target = "ip";
    [ObservableProperty] private string _value = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private bool _isBusy;

    public static string[] Modes => ["block", "managed_challenge", "whitelist", "js_challenge"];
    public static string[] Targets => ["ip", "ip6", "ip_range", "country", "asn"];
}

public sealed partial class RedirectRuleModalState : ObservableObject
{
    public bool IsEdit { get; init; }
    public string? RuleId { get; init; }
    public string Title => IsEdit ? "Edit Single Redirect Rule" : "Add Single Redirect Rule";

    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _expression = string.Empty;
    [ObservableProperty] private string _targetUrlType = "static";
    [ObservableProperty] private string _targetUrl = string.Empty;
    [ObservableProperty] private int _statusCode = 301;
    [ObservableProperty] private bool _preserveQueryString = true;
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private bool _isBusy;

    public static string[] TargetTypes => ["static", "dynamic"];
    public static int[] StatusCodes => [301, 302, 303, 307, 308];
}

public sealed partial class UpdateModalState : ObservableObject
{
    [ObservableProperty] private UpdateCheckResult _release = new();
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressStage = "Ready to download and verify SHA-256.";
    [ObservableProperty] private string? _stagedExePath;
    [ObservableProperty] private string? _errorMessage;

    public bool IsReadyToRestart => !string.IsNullOrWhiteSpace(StagedExePath);

    partial void OnStagedExePathChanged(string? value)
        => OnPropertyChanged(nameof(IsReadyToRestart));
}
