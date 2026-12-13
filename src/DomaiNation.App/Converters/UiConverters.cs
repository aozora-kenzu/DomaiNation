using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using DomaiNation.Core.Models;

namespace DomaiNation.App.Converters;

public static class UiConverters
{
    private static readonly ConcurrentDictionary<string, IBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    private static IBrush Solid(string hex)
        => BrushCache.GetOrAdd(hex, static h => new SolidColorBrush(Color.Parse(h)));

    private static readonly IBrush DefaultAccentBrush = Solid("#4c8bf5");

    public static readonly IValueConverter HexToBrush = new FuncValueConverter<string?, IBrush>(hex =>
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return DefaultAccentBrush;
        }

        var trimmed = hex.Trim();
        return BrushCache.GetOrAdd(trimmed, static h =>
            Color.TryParse(h, out var c) ? new SolidColorBrush(c) : DefaultAccentBrush);
    });

    public static readonly IValueConverter StatusForeground = new FuncValueConverter<object?, IBrush>(status =>
    {
        return (status?.ToString() ?? string.Empty).ToLowerInvariant() switch
        {
            "active" or "healthy" or "ok" or "success" or "whitelist" or "allow" or "true" => Solid("#3fb950"),
            "pending" or "initializing" or "degraded" or "warning" or "managed_challenge" or "js_challenge" or "challenge" => Solid("#e3b341"),
            "invalid" or "error" or "moved" or "deleted" or "down" or "block" or "under_attack" or "fail" or "false" => Solid("#ff7b72"),
            _ => Solid("#8b949e")
        };
    });

    public static readonly IValueConverter StatusBackground = new FuncValueConverter<object?, IBrush>(status =>
    {
        return (status?.ToString() ?? string.Empty).ToLowerInvariant() switch
        {
            "active" or "healthy" or "ok" or "success" or "whitelist" or "allow" or "true" => Solid("#243fb950"),
            "pending" or "initializing" or "degraded" or "warning" or "managed_challenge" or "js_challenge" or "challenge" => Solid("#26d29922"),
            "invalid" or "error" or "moved" or "deleted" or "down" or "block" or "under_attack" or "fail" or "false" => Solid("#24f85149"),
            _ => Solid("#248b949e")
        };
    });

    public static readonly IValueConverter StatusBorder = new FuncValueConverter<object?, IBrush>(status =>
    {
        return (status?.ToString() ?? string.Empty).ToLowerInvariant() switch
        {
            "active" or "healthy" or "ok" or "success" or "whitelist" or "allow" or "true" => Solid("#4d3fb950"),
            "pending" or "initializing" or "degraded" or "warning" or "managed_challenge" or "js_challenge" or "challenge" => Solid("#59d29922"),
            "invalid" or "error" or "moved" or "deleted" or "down" or "block" or "under_attack" or "fail" or "false" => Solid("#59f85149"),
            _ => Solid("#262c36")
        };
    });

    public static readonly IValueConverter LogLevelBrush = new FuncValueConverter<ActivityLogLevel, IBrush>(level => level switch
    {
        ActivityLogLevel.Ok => Solid("#3fb950"),
        ActivityLogLevel.Warn => Solid("#e3b341"),
        ActivityLogLevel.Error => Solid("#f85149"),
        ActivityLogLevel.Cmd => Solid("#bc8cff"),
        _ => Solid("#4c8bf5")
    });

    public static readonly IValueConverter ProxiedBackground = new FuncValueConverter<bool, IBrush>(p =>
        p ? Solid("#29f38020") : Solid("#1f8b949e"));

    public static readonly IValueConverter ProxiedForeground = new FuncValueConverter<bool, IBrush>(p =>
        p ? Solid("#f38020") : Solid("#8b949e"));

    public static readonly IValueConverter ProxiedBorder = new FuncValueConverter<bool, IBrush>(p =>
        p ? Solid("#66f38020") : Solid("#262c36"));

    public static readonly IValueConverter ProxiedLabel = new FuncValueConverter<bool, string>(p =>
        p ? "Proxied" : "DNS Only");

    public static readonly IValueConverter BoolToOkFail = new FuncValueConverter<bool, string>(ok =>
        ok ? "OK" : "FAIL");

    public static readonly IValueConverter RequiredToBrush = new FuncValueConverter<bool, IBrush>(req =>
        req ? Solid("#3fb950") : Solid("#8b949e"));

    public static readonly IValueConverter ToastBorderBrush = new FuncValueConverter<string?, IBrush>(kind =>
        (kind ?? "info").ToLowerInvariant() switch
        {
            "success" => Solid("#3fb950"),
            "error" => Solid("#f85149"),
            "warning" => Solid("#d29922"),
            _ => Solid("#4c8bf5")
        });

    public static readonly IValueConverter EqualsParam = new EqualsParamConverter();
    public static readonly IMultiValueConverter StringsEqual = new StringsEqualMultiConverter();
    public static readonly IValueConverter NotEmptyToBool = new FuncValueConverter<string?, bool>(s => !string.IsNullOrWhiteSpace(s));
    public static readonly IValueConverter EmptyToDash = new FuncValueConverter<string?, string>(s => string.IsNullOrWhiteSpace(s) ? "-" : s);
    public static readonly IValueConverter IntPositiveToBool = new FuncValueConverter<int, bool>(n => n > 0);
    public static readonly IValueConverter IntZeroToBool = new FuncValueConverter<int, bool>(n => n == 0);
    public static readonly IValueConverter BoolToWarningText = new FuncValueConverter<int, IBrush>(n => n > 0 ? Solid("#e3b341") : Solid("#e6edf3"));
    public static readonly IValueConverter BoolToDangerText = new FuncValueConverter<bool, IBrush>(b => b ? Solid("#f85149") : Solid("#e6edf3"));
}

public sealed class EqualsParamConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class StringsEqualMultiConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2) return false;
        if (values[0] is not string a || values[1] is not string b) return false;
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
