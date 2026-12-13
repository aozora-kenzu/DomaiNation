namespace DomaiNation.App.ViewModels;

public enum AppRoute
{
    Overview,
    Domains,
    ZeroTrust,
    DomainSummary,
    DomainDns,
    DomainSsl,
    DomainCaching,
    DomainSecurity,
    DomainRedirects,
    Accounts,
    ApiTokenGuide,
    Logs,
    Settings
}

public sealed class ToastMessage
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Message { get; init; } = string.Empty;
    public string Kind { get; init; } = "info"; // success, error, warning, info
}

public sealed class CommandPaletteItem
{
    public string Group { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Meta { get; init; } = string.Empty;
    public string BadgeColor { get; init; } = "#4c8bf5";
    public bool ShowBadgeDot { get; init; }
    public Action Execute { get; init; } = static () => { };
}

public sealed class InspectorField
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public bool CanCopy { get; init; }
}

public sealed class AccountFilterOption
{
    public string Id { get; init; } = "ALL";
    public string Label { get; init; } = "All Accounts";
    public string BadgeColor { get; init; } = "#4c8bf5";
    public override string ToString() => Label;
}

public sealed class TokenGuideStep
{
    public int Number { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
}

public sealed class TokenPermissionRow
{
    public string Scope { get; init; } = string.Empty;
    public string Permission { get; init; } = string.Empty;
    public string Access { get; init; } = string.Empty;
    public bool Required { get; init; }
    public string Purpose { get; init; } = string.Empty;
    public string RequirementLabel => Required ? "Required" : "Optional";
}

public sealed class TtlOption
{
    public int Value { get; init; }
    public string Label { get; init; } = string.Empty;
    public override string ToString() => Label;
}
